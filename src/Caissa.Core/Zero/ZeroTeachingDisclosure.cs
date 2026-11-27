using System;
using System.Collections.Generic;
using System.Linq;

namespace Caissa.Core.Zero;

/// <summary>One kind of information a teaching level may disclose.</summary>
public enum ZeroTeachingInformation
{
    /// <summary>A neutral observation of the current board.</summary>
    Observation,

    /// <summary>A question that does not narrow the candidate move.</summary>
    GuidingQuestion,

    /// <summary>A named piece, square, file or board region.</summary>
    NamedSquare,

    /// <summary>The name of a verified tactical motif.</summary>
    TacticName,

    /// <summary>A numeric engine evaluation or mate score.</summary>
    EvaluationNumber,

    /// <summary>An exact legal move.</summary>
    LegalMove,

    /// <summary>Two or more moves from a principal variation.</summary>
    PrincipalVariation,

    /// <summary>A complete verified solution.</summary>
    CompleteSolution,
}

/// <summary>
/// The deterministic information boundary for one teaching level. It is a
/// contract, not advice to the model: callers filter inputs and validate outputs
/// against the same instance.
/// </summary>
public sealed record ZeroTeachingContract(
    ZeroAssistanceLevel Level,
    IReadOnlyList<ZeroTeachingInformation> Allowed,
    IReadOnlyList<ZeroTeachingInformation> Denied,
    string PromptGuidance)
{
    /// <summary>True when the level permits this information category.</summary>
    public bool Allows(ZeroTeachingInformation information) =>
        Allowed.Contains(information);
}

/// <summary>
/// Expands <see cref="ZeroAssistanceLevel"/> into an explicit disclosure
/// contract and applies it to a model observation. The game owns the current
/// level; these methods never infer or escalate it.
/// </summary>
public static class ZeroTeachingDisclosure
{
    private static readonly ZeroTeachingInformation[] LevelZero =
    {
        ZeroTeachingInformation.Observation,
    };

    private static readonly ZeroTeachingInformation[] LevelOne =
    {
        ZeroTeachingInformation.Observation,
        ZeroTeachingInformation.GuidingQuestion,
    };

    private static readonly ZeroTeachingInformation[] LevelTwo =
    {
        ZeroTeachingInformation.Observation,
        ZeroTeachingInformation.GuidingQuestion,
        ZeroTeachingInformation.NamedSquare,
    };

    private static readonly ZeroTeachingInformation[] LevelThree =
    {
        ZeroTeachingInformation.Observation,
        ZeroTeachingInformation.GuidingQuestion,
        ZeroTeachingInformation.NamedSquare,
        ZeroTeachingInformation.TacticName,
        ZeroTeachingInformation.EvaluationNumber,
    };

    private static readonly ZeroTeachingInformation[] LevelFour =
    {
        ZeroTeachingInformation.Observation,
        ZeroTeachingInformation.GuidingQuestion,
        ZeroTeachingInformation.NamedSquare,
        ZeroTeachingInformation.TacticName,
        ZeroTeachingInformation.EvaluationNumber,
        ZeroTeachingInformation.LegalMove,
    };

    private static readonly ZeroTeachingInformation[] LevelFive =
        Enum.GetValues<ZeroTeachingInformation>();

    /// <summary>
    /// The explicit contract for a level. An unknown enum value receives the
    /// observation-only contract rather than silently widening access.
    /// </summary>
    public static ZeroTeachingContract Contract(ZeroAssistanceLevel level)
    {
        var allowed = level switch
        {
            ZeroAssistanceLevel.None => LevelZero,
            ZeroAssistanceLevel.GuidingQuestion => LevelOne,
            ZeroAssistanceLevel.DirectionalHint => LevelTwo,
            ZeroAssistanceLevel.TacticalExplanation => LevelThree,
            ZeroAssistanceLevel.RecommendedMove => LevelFour,
            ZeroAssistanceLevel.FullSolution => LevelFive,
            _ => LevelZero,
        };
        var denied = Enum.GetValues<ZeroTeachingInformation>()
            .Where(information => !allowed.Contains(information))
            .ToArray();
        return new ZeroTeachingContract(
            level,
            allowed,
            denied,
            ZeroTeachingPolicy.Guidance(level));
    }

    /// <summary>
    /// True when a scoped evidence fact may be supplied at this level. Evaluation
    /// numbers and tactical contact facts are filtered with the same boundary as
    /// the structured observation.
    /// </summary>
    public static bool AllowsEvidence(
        ZeroEvidenceFact fact,
        ZeroAssistanceLevel level)
    {
        ArgumentNullException.ThrowIfNull(fact);
        if (!ZeroTeachingPolicy.AllowsEvaluationNumber(level) &&
            string.Equals(fact.FactId, "position_evaluation", StringComparison.Ordinal))
        {
            return false;
        }

        if (!ZeroTeachingPolicy.AllowsTacticName(level) &&
            (fact.FactId?.Contains("knightfork", StringComparison.OrdinalIgnoreCase) == true ||
                fact.FactId?.Contains("absolutepin", StringComparison.OrdinalIgnoreCase) == true ||
                fact.FactId?.Contains("discoveredattack", StringComparison.OrdinalIgnoreCase) == true ||
                fact.FactId?.Contains("immediatethreat", StringComparison.OrdinalIgnoreCase) == true ||
                fact.FactId?.Contains("capturablepieces", StringComparison.OrdinalIgnoreCase) == true))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// True when the observation kind may be supplied to the model at this
    /// level. Tactical contact geometry is withheld until tactical explanation;
    /// ordinary board observations remain available.
    /// </summary>
    public static bool IsObservationVisible(
        ZeroObservationKind kind,
        ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.TacticalExplanation ||
        kind is not (
            ZeroObservationKind.CapturablePieces or
            ZeroObservationKind.KnightForkGeometry or
            ZeroObservationKind.AbsolutePinGeometry or
            ZeroObservationKind.DiscoveredAttackGeometry or
            ZeroObservationKind.ImmediateThreat);

    /// <summary>
    /// Return a model-safe copy of the snapshot. Below tactical explanation the
    /// engine analysis and tactical contact observations are removed entirely.
    /// At tactical explanation the score remains but candidates and PVs are
    /// removed. At recommended move only the first recommendation and its first
    /// move survive. Full solution is the only level that keeps the whole line.
    /// </summary>
    public static ObservationSnapshot Filter(
        ObservationSnapshot snapshot,
        ZeroAssistanceLevel level)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var analysis = FilterAnalysis(snapshot.Analysis, level);
        var board = snapshot.Board is null
            ? null
            : snapshot.Board with
            {
                LegalUciMoves = level >= ZeroAssistanceLevel.FullSolution
                    ? snapshot.Board.LegalUciMoves
                    : level >= ZeroAssistanceLevel.RecommendedMove
                        ? LegalMovesFor(snapshot.Analysis, level)
                        : null,
            };
        var observations = snapshot.VerifiedObservations?
            .Where(observation => IsObservationVisible(observation.Kind, level))
            .Select(observation => Sanitize(observation, level))
            .ToArray();
        var context = snapshot.CommentaryContext is null
            ? null
            : snapshot.CommentaryContext with { AssistanceLevel = level };

        return snapshot with
        {
            Board = board!,
            Analysis = analysis,
            VerifiedObservations = observations,
            CommentaryContext = context!,
        };
    }

    /// <summary>
    /// The exact moves the level permits the model to name. Below recommended
    /// move this is empty; recommended move permits only the first engine move;
    /// full solution permits every legal move.
    /// </summary>
    public static IReadOnlyList<string> LegalMovesFor(
        ZeroAnalysisFacts? analysis,
        ZeroAssistanceLevel level)
    {
        if (level < ZeroAssistanceLevel.RecommendedMove ||
            analysis?.Candidates is not { Count: > 0 } candidates ||
            candidates[0].PvUci.Count == 0)
        {
            return Array.Empty<string>();
        }

        return new[] { candidates[0].PvUci[0] };
    }

    /// <summary>
    /// Remove square names, parent keys and tactical records from ordinary
    /// observations below the directional level. Hiding only tactical kinds is
    /// not sufficient because a neutral looking summary can name a square.
    /// </summary>
    private static ZeroObservation Sanitize(
        ZeroObservation observation,
        ZeroAssistanceLevel level)
    {
        if (level >= ZeroAssistanceLevel.DirectionalHint)
        {
            return observation with
            {
                Tactical = level >= ZeroAssistanceLevel.TacticalExplanation
                    ? observation.Tactical
                    : null,
            };
        }

        return observation with
        {
            Summary = GenericSummary(observation.Kind),
            UnderlyingKey = null,
            Tactical = null,
            SupportingFacts = observation.SupportingFacts
                .Where(fact => !fact.Contains('=') && !fact.Any(char.IsDigit))
                .ToArray(),
        };
    }

    private static string GenericSummary(ZeroObservationKind kind) => kind switch
    {
        ZeroObservationKind.MaterialBalance => "Material balance is recorded.",
        ZeroObservationKind.MaterialChange => "Material changed on the last move.",
        ZeroObservationKind.PieceDevelopment => "Piece development is recorded.",
        ZeroObservationKind.CentralControl => "Central control is recorded.",
        ZeroObservationKind.KingSafety => "King safety is recorded.",
        ZeroObservationKind.Castling => "Castling state is recorded.",
        ZeroObservationKind.AttackedPieces => "Piece contact is recorded.",
        ZeroObservationKind.DefendedPieces => "Piece defence is recorded.",
        ZeroObservationKind.CapturablePieces => "A legal capture is available.",
        ZeroObservationKind.OpenFiles => "Pawn structure is recorded.",
        ZeroObservationKind.SemiOpenFiles => "Pawn structure is recorded.",
        ZeroObservationKind.IsolatedPawns => "Pawn structure is recorded.",
        ZeroObservationKind.PassedPawns => "Pawn structure is recorded.",
        ZeroObservationKind.MoveQuality => "Move quality is recorded.",
        _ => "A board observation is recorded.",
    };

    private static ZeroAnalysisFacts? FilterAnalysis(
        ZeroAnalysisFacts? analysis,
        ZeroAssistanceLevel level)
    {
        if (analysis is null || level < ZeroAssistanceLevel.TacticalExplanation)
        {
            return null;
        }

        if (level == ZeroAssistanceLevel.TacticalExplanation)
        {
            return analysis with { Candidates = Array.Empty<ZeroAnalysisCandidate>() };
        }

        if (level == ZeroAssistanceLevel.RecommendedMove)
        {
            var first = analysis.Candidates.FirstOrDefault();
            return analysis with
            {
                Candidates = first is null
                    ? Array.Empty<ZeroAnalysisCandidate>()
                    : new[]
                    {
                        first with
                        {
                            PvUci = first.PvUci.Take(1).ToArray(),
                            PvSan = first.PvSan.Take(1).ToArray(),
                        },
                    },
            };
        }

        return analysis;
    }
}

/// <summary>A deterministic authored teaching line and the facts it used.</summary>
public sealed record ZeroTeachingGuidance(
    ZeroAssistanceLevel Level,
    string Speech,
    IReadOnlyList<string> EvidenceIds,
    IReadOnlyList<string> Limitations,
    bool FromModel = false);

/// <summary>
/// Model-free teaching guidance for strict assessment or competitive contexts.
/// It selects only a fact the level permits and never names a move above the
/// recommended-move contract. It is deliberately small: it is a safe fallback,
/// not a second explanation engine.
/// </summary>
public static class ZeroTeachingAuthoring
{
    /// <summary>
    /// Compose one deterministic line. Missing evidence produces an explicit
    /// insufficient-information line rather than a guessed tactic or move.
    /// </summary>
    public static ZeroTeachingGuidance Compose(
        ZeroAssistanceLevel level,
        string? hint,
        string? evaluation,
        IEnumerable<ZeroObservation>? observations,
        ZeroAnalysisFacts? analysis = null)
    {
        var current = observations?
            .Where(observation => ZeroTeachingDisclosure.IsObservationVisible(
                observation.Kind,
                level))
            .ToArray() ?? Array.Empty<ZeroObservation>();
        var evidence = current
            .Select(observation => observation.ObservationId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return level switch
        {
            ZeroAssistanceLevel.None => new ZeroTeachingGuidance(
                level,
                "I can describe the board, but the current tactical solution is withheld at this level.",
                evidence,
                new[] { "No move, tactic or solution may be disclosed." }),
            ZeroAssistanceLevel.GuidingQuestion => new ZeroTeachingGuidance(
                level,
                "Look at the checks, captures and threats. What would you examine first?",
                evidence,
                new[] { "No exact square, tactic or move is supplied." }),
            ZeroAssistanceLevel.DirectionalHint => new ZeroTeachingGuidance(
                level,
                DirectionalText(current),
                evidence,
                new[] { "A named area is not a recommended move." }),
            ZeroAssistanceLevel.TacticalExplanation => new ZeroTeachingGuidance(
                level,
                TacticalText(current, evaluation),
                evidence,
                new[] { "Only verified geometry or a bounded engine estimate is described; no PV or solution is supplied." }),
            ZeroAssistanceLevel.RecommendedMove => new ZeroTeachingGuidance(
                level,
                string.IsNullOrWhiteSpace(hint)
                    ? "I do not have a fresh verified recommendation for this position."
                    : "The supplied recommendation is: " + hint,
                evidence,
                new[] { "The recommendation is bounded by the current engine search." }),
            ZeroAssistanceLevel.FullSolution => new ZeroTeachingGuidance(
                level,
                FullSolutionText(hint, evaluation, analysis),
                evidence,
                analysis is null
                    ? new[] { "No fresh principal variation was supplied." }
                    : new[] { "The line is a bounded engine line, not a forced proof." }),
            _ => new ZeroTeachingGuidance(
                ZeroAssistanceLevel.None,
                "Unknown teaching level; I will disclose nothing beyond the board.",
                evidence,
                new[] { "Unknown levels fail closed." }),
        };
    }

    private static string DirectionalText(IReadOnlyList<ZeroObservation> observations)
    {
        var observation = observations.FirstOrDefault(item =>
            item.Kind is ZeroObservationKind.AttackedPieces or
                ZeroObservationKind.DefendedPieces or
                ZeroObservationKind.KingSafety);
        return observation is null
            ? "Focus on the activity around your king and the pieces under pressure."
            : "Look at this observed area: " + observation.Summary;
    }

    private static string TacticalText(
        IReadOnlyList<ZeroObservation> observations,
        string? evaluation)
    {
        var observation = observations.FirstOrDefault(item =>
            item.Kind is ZeroObservationKind.KnightForkGeometry or
                ZeroObservationKind.AbsolutePinGeometry or
                ZeroObservationKind.DiscoveredAttackGeometry or
                ZeroObservationKind.ImmediateThreat);
        if (observation is not null)
        {
            return "This is the verified contact geometry: " + observation.Summary +
                " Treat it as a pattern, not an automatic win.";
        }

        return string.IsNullOrWhiteSpace(evaluation)
            ? "I do not have a verified tactical explanation for this position."
            : "I can discuss the bounded evaluation, but not a tactical solution: " + evaluation;
    }

    private static string FullSolutionText(
        string? hint,
        string? evaluation,
        ZeroAnalysisFacts? analysis)
    {
        var pv = analysis?.Candidates.FirstOrDefault()?.PvSan;
        if (pv is { Count: > 0 })
        {
            return "The supplied line begins: " + string.Join(" ", pv) + ".";
        }

        if (!string.IsNullOrWhiteSpace(hint))
        {
            return "The supplied solution begins with: " + hint;
        }

        return string.IsNullOrWhiteSpace(evaluation)
            ? "I do not have a verified solution for this position."
            : "I have an evaluation but no verified solution: " + evaluation;
    }
}
