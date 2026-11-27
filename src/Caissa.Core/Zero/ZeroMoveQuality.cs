using System;
using System.Collections.Generic;
using System.Linq;

namespace Caissa.Core.Zero;

/// <summary>Configurable, documented move-quality thresholds in centipawns.</summary>
public sealed record ZeroMoveQualityThresholds(
    int ExcellentCpLoss = 10,
    int GoodCpLoss = 40,
    int InaccuracyCpLoss = 100,
    int MistakeCpLoss = 300,
    int ParticularlyPoorCpLoss = 600)
{
    /// <summary>Validate the ordering required for unambiguous classification.</summary>
    public void EnsureValid()
    {
        if (ExcellentCpLoss < 0 ||
            GoodCpLoss < ExcellentCpLoss ||
            InaccuracyCpLoss < GoodCpLoss ||
            MistakeCpLoss < InaccuracyCpLoss ||
            ParticularlyPoorCpLoss < MistakeCpLoss)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ZeroMoveQualityThresholds),
                "thresholds must be non-negative and monotonically increasing");
        }
    }
}

/// <summary>The bounded quality labels this phase can support.</summary>
public enum ZeroMoveQualityLabel
{
    Excellent,
    Good,
    Inaccuracy,
    Mistake,
    Blunder,
    ParticularlyPoor,
    Unclear,
}

/// <summary>One comparable-move classification and its limitations.</summary>
public sealed record ZeroMoveQualityResult(
    ZeroMoveQualityLabel Label,
    ZeroOpportunityOutcome Outcome,
    int? CpLoss,
    string Reason,
    IReadOnlyList<string> Limitations,
    IReadOnlyList<string> EligibleReactionKeys,
    bool Comparable);

/// <summary>
/// Compares two bounded Stockfish snapshots of the same player's perspective.
/// It refuses to compare mixed mate/cp scores, stale versions, interrupted
/// searches or different engines, and it never turns centipawns into a rating.
/// </summary>
public static class ZeroMoveQualityClassifier
{
    public const int MinimumComparableDepth = 8;
    public static readonly ZeroMoveQualityThresholds DefaultThresholds = new();

    public static ZeroMoveQualityResult Classify(
        ZeroAnalysisFacts? before,
        ZeroAnalysisFacts? after,
        string playedUci,
        string? bestUci = null,
        ZeroMoveQualityThresholds? thresholds = null)
    {
        thresholds ??= DefaultThresholds;
        thresholds.EnsureValid();
        var limitations = new List<string>
        {
            "A bounded engine search is evidence, not mathematical proof.",
            "Centipawn loss is a position estimate; it is not a universal skill or rating measurement.",
        };

        if (before is null || after is null)
        {
            return Unclear("Both before and after analyses are required.", limitations);
        }

        if (!string.Equals(before.Status, ZeroAnalysisStatus.Completed, StringComparison.Ordinal) ||
            !string.Equals(after.Status, ZeroAnalysisStatus.Completed, StringComparison.Ordinal))
        {
            return Unclear("Analysis was interrupted or unavailable; no quality claim is made.", limitations);
        }

        if (after.PositionVersion != before.PositionVersion + 1)
        {
            return Unclear(
                "The analyses do not describe adjacent board versions; stale analysis is not compared.",
                limitations);
        }

        if (!string.Equals(before.Engine, after.Engine, StringComparison.OrdinalIgnoreCase))
        {
            return Unclear("The two searches used different engines.", limitations);
        }

        if (before.Depth < MinimumComparableDepth || after.Depth < MinimumComparableDepth ||
            before.Nodes <= 0 || after.Nodes <= 0)
        {
            return Unclear("The searches are too shallow or empty to compare.", limitations);
        }

        if (string.IsNullOrWhiteSpace(playedUci))
        {
            return Unclear("The played move is missing.", limitations);
        }

        var beforeScore = before.Score;
        var afterScore = after.Score;
        if (beforeScore is null || afterScore is null)
        {
            return Unclear("One search has no usable score.", limitations);
        }

        if (beforeScore.Kind == ScoreKind.Mate || afterScore.Kind == ScoreKind.Mate)
        {
            if (beforeScore.Kind != ScoreKind.Mate || afterScore.Kind != ScoreKind.Mate)
            {
                return Unclear(
                    "Mate and centipawn scores are not converted into one another.",
                    limitations);
            }

            var beforeMate = beforeScore.MateInForPlayer ?? 0;
            var afterMate = afterScore.MateInForPlayer ?? 0;
            if (beforeMate > 0 && afterMate > 0)
            {
                var label = afterMate <= beforeMate
                    ? ZeroMoveQualityLabel.Excellent
                    : ZeroMoveQualityLabel.Good;
                return Classified(
                    label,
                    null,
                    $"Mate score for the player changed from {beforeMate} to {afterMate} moves.",
                    limitations,
                    playedUci,
                    bestUci,
                    thresholds);
            }

            if (beforeMate > 0 && afterMate <= 0)
            {
                return Classified(
                    ZeroMoveQualityLabel.Blunder,
                    null,
                    $"A mate for the player changed into {(afterMate == 0 ? "a non-mate" : "a mate against the player")}.",
                    limitations,
                    playedUci,
                    bestUci,
                    thresholds);
            }

            if (beforeMate < 0 && afterMate > 0)
            {
                return Classified(
                    ZeroMoveQualityLabel.Good,
                    null,
                    $"A mate against the player changed into a mate for the player.",
                    limitations,
                    playedUci,
                    bestUci,
                    thresholds);
            }

            return Unclear(
                "Both mate distances are unfavourable or unchanged in a way this classifier does not score.",
                limitations);
        }

        var beforeCp = beforeScore.PlayerCentipawns;
        var afterCp = afterScore.PlayerCentipawns;
        if (beforeCp is null || afterCp is null)
        {
            return Unclear("A centipawn score is missing from the player perspective.", limitations);
        }

        var loss = Math.Max(0, beforeCp.Value - afterCp.Value);
        var quality = loss <= thresholds.ExcellentCpLoss
            ? ZeroMoveQualityLabel.Excellent
            : loss <= thresholds.GoodCpLoss
                ? ZeroMoveQualityLabel.Good
                : loss <= thresholds.InaccuracyCpLoss
                    ? ZeroMoveQualityLabel.Inaccuracy
                    : loss <= thresholds.MistakeCpLoss
                        ? ZeroMoveQualityLabel.Mistake
                        : loss <= thresholds.ParticularlyPoorCpLoss
                            ? ZeroMoveQualityLabel.Blunder
                            : ZeroMoveQualityLabel.ParticularlyPoor;
        return Classified(
            quality,
            loss,
            $"The player's centipawn estimate changed by {loss} cp over the move.",
            limitations,
            playedUci,
            bestUci,
            thresholds);
    }

    /// <summary>
    /// Convert a classification into the observation contract. Unclear results
    /// are retained as insufficient evidence rather than silently dropped.
    /// </summary>
    public static ZeroObservation ToObservation(
        ZeroMoveQualityResult quality,
        ZeroObservationInput input,
        string playedUci,
        string? playedSan,
        ChessSide playerSide,
        IReadOnlyList<string>? supportingFacts = null,
        ZeroAnalysisFacts? after = null)
    {
        ArgumentNullException.ThrowIfNull(quality);
        ArgumentNullException.ThrowIfNull(input);
        var outcome = quality.Comparable
            ? quality.Outcome
            : ZeroOpportunityOutcome.Insufficient;
        var analysis = after is null
            ? null
            : new ZeroObservationAnalysis(
                after.Engine,
                after.Depth,
                after.Nodes,
                after.Confidence,
                after.PositionVersion,
                after.Status,
                after.Fen);
        var reactions = quality.EligibleReactionKeys.Count > 0
            ? quality.EligibleReactionKeys
            : new[] { "analysis.insufficient" };
        return new ZeroObservation(
            "obs_move_quality_" + input.BoardRevision,
            ZeroObservationKind.MoveQuality,
            input.SessionId,
            input.BoardRevision,
            playedUci,
            ZeroObservationActor.Player,
            playerSide,
            supportingFacts ?? new[] { "position_evaluation", "move_quality" },
            "comparable bounded Stockfish searches before and after the player move",
            analysis,
            quality.Comparable ? ZeroObservationStatus.Verified : ZeroObservationStatus.Insufficient,
            new[]
            {
                // A general move-quality comparison is evidence about preserving
                // an advantage, not proof that a tactical opportunity existed.
                ZeroSkillDimension.AdvantagePreservation,
            },
            reactions,
            $"Move quality: {Category(quality.Label)}. {quality.Reason}",
            quality.Limitations,
            "move_quality_" + input.BoardRevision,
            outcome,
            input.Assisted,
            playedSan,
            input.Ply,
            input.AssistanceLevel,
            quality.Label == ZeroMoveQualityLabel.Unclear
                ? null
                : Category(quality.Label));
    }

    private static ZeroMoveQualityResult Classified(
        ZeroMoveQualityLabel label,
        int? cpLoss,
        string reason,
        List<string> limitations,
        string playedUci,
        string? bestUci,
        ZeroMoveQualityThresholds thresholds)
    {
        var reactions = new List<string>();
        switch (label)
        {
            case ZeroMoveQualityLabel.Excellent:
                reactions.Add("move_quality.excellent");
                break;
            case ZeroMoveQualityLabel.Good:
                reactions.Add("move_quality.good");
                break;
            case ZeroMoveQualityLabel.Inaccuracy:
                reactions.Add("move_quality.inaccuracy");
                break;
            case ZeroMoveQualityLabel.Mistake:
                reactions.Add("move_quality.inaccuracy");
                break;
            case ZeroMoveQualityLabel.Blunder:
                reactions.Add("move_quality.blunder");
                break;
            case ZeroMoveQualityLabel.ParticularlyPoor:
                reactions.Add("move_quality.blunder");
                reactions.Add("move_quality.particularly_poor");
                break;
        }

        if (!string.IsNullOrWhiteSpace(bestUci) &&
            string.Equals(playedUci, bestUci, StringComparison.OrdinalIgnoreCase))
        {
            limitations.Add("The played move matched the engine's first choice at this budget.");
        }

        var alternative = !string.IsNullOrWhiteSpace(bestUci) &&
            !string.Equals(playedUci, bestUci, StringComparison.OrdinalIgnoreCase);
        return new ZeroMoveQualityResult(
            label,
            label is ZeroMoveQualityLabel.Excellent or ZeroMoveQualityLabel.Good
                ? alternative
                    ? ZeroOpportunityOutcome.SuccessfulAlternative
                    : ZeroOpportunityOutcome.Successful
                : ZeroOpportunityOutcome.Unsuccessful,
            cpLoss,
            reason + $" Thresholds: excellent<={thresholds.ExcellentCpLoss}, " +
            $"good<={thresholds.GoodCpLoss}, inaccuracy<={thresholds.InaccuracyCpLoss}, " +
            $"mistake<={thresholds.MistakeCpLoss}, particularly-poor<={thresholds.ParticularlyPoorCpLoss}.",
            limitations,
            reactions,
            true);
    }

    private static string Category(ZeroMoveQualityLabel label) => label switch
    {
        ZeroMoveQualityLabel.Excellent => "excellent",
        ZeroMoveQualityLabel.Good => "good",
        ZeroMoveQualityLabel.Inaccuracy => "inaccuracy",
        ZeroMoveQualityLabel.Mistake => "mistake",
        ZeroMoveQualityLabel.Blunder => "blunder",
        ZeroMoveQualityLabel.ParticularlyPoor => "particularly_poor",
        _ => "unclear",
    };

    private static ZeroMoveQualityResult Unclear(
        string reason,
        List<string> limitations) =>
        new(
            ZeroMoveQualityLabel.Unclear,
            ZeroOpportunityOutcome.Insufficient,
            null,
            reason,
            limitations,
            Array.Empty<string>(),
            false);
}
