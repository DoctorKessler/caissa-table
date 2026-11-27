using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroMoveQualityTests
{
    [Fact]
    public void Comparable_centipawn_loss_uses_the_documented_thresholds()
    {
        var quality = ZeroMoveQualityClassifier.Classify(
            Analysis(1, 100),
            Analysis(2, 90),
            "e2e4");

        Assert.True(quality.Comparable);
        Assert.Equal(ZeroMoveQualityLabel.Excellent, quality.Label);
        Assert.Equal(10, quality.CpLoss);

        var inaccuracy = ZeroMoveQualityClassifier.Classify(
            Analysis(1, 100),
            Analysis(2, 40),
            "e2e4");
        Assert.Equal(ZeroMoveQualityLabel.Inaccuracy, inaccuracy.Label);
        Assert.Equal(60, inaccuracy.CpLoss);
    }

    [Fact]
    public void Mate_scores_stay_separate_from_centipawns()
    {
        var mate = ZeroMoveQualityClassifier.Classify(
            MateAnalysis(1, 2),
            MateAnalysis(2, 1),
            "e2e4");
        Assert.True(mate.Comparable);
        Assert.Equal(ZeroMoveQualityLabel.Excellent, mate.Label);
        Assert.Null(mate.CpLoss);

        var mixed = ZeroMoveQualityClassifier.Classify(
            Analysis(1, 100),
            MateAnalysis(2, 1),
            "e2e4");
        Assert.False(mixed.Comparable);
        Assert.Equal(ZeroOpportunityOutcome.Insufficient, mixed.Outcome);
        Assert.Equal(ZeroMoveQualityLabel.Unclear, mixed.Label);
    }

    [Fact]
    public void Stale_or_interrupted_analysis_is_not_compared()
    {
        var stale = ZeroMoveQualityClassifier.Classify(
            Analysis(5, 100),
            Analysis(5, 20),
            "e2e4");
        Assert.False(stale.Comparable);

        var interrupted = ZeroMoveQualityClassifier.Classify(
            Analysis(1, 100),
            Analysis(2, 50) with { Status = ZeroAnalysisStatus.Interrupted },
            "e2e4");
        Assert.False(interrupted.Comparable);
        Assert.Contains("interrupted", interrupted.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_acceptable_alternative_is_not_an_independent_best_move()
    {
        var quality = ZeroMoveQualityClassifier.Classify(
            Analysis(1, 100),
            Analysis(2, 80),
            "e2e4",
            bestUci: "d2d4");

        Assert.True(quality.Comparable);
        Assert.Equal(ZeroMoveQualityLabel.Good, quality.Label);
        Assert.Equal(ZeroOpportunityOutcome.SuccessfulAlternative, quality.Outcome);
    }

    [Fact]
    public void Missing_analysis_becomes_insufficient_evidence_not_a_score()
    {
        var quality = ZeroMoveQualityClassifier.Classify(
            null,
            Analysis(2, 20),
            "e2e4");

        Assert.False(quality.Comparable);
        Assert.Equal(ZeroOpportunityOutcome.Insufficient, quality.Outcome);
        Assert.Contains("required", quality.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Quality_observation_carries_analysis_provenance_and_explicit_limitations()
    {
        var after = Analysis(2, 90);
        var quality = ZeroMoveQualityClassifier.Classify(
            Analysis(1, 100),
            after,
            "e2e4",
            "e2e4");
        var input = new ZeroObservationInput(
            "game-test-quality",
            2,
            2,
            "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
            ChessSide.White,
            LastMoveUci: "e2e4",
            MoveSan: "e4",
            LegalMoves: Array.Empty<string>(),
            Actor: ZeroObservationActor.Player,
            Assisted: true,
            AssistanceLevel: ZeroAssistanceLevel.RecommendedMove);
        var observation = ZeroMoveQualityClassifier.ToObservation(
            quality,
            input,
            "e2e4",
            "e4",
            ChessSide.White,
            after: after);

        Assert.Equal(ZeroObservationKind.MoveQuality, observation.Kind);
        Assert.Equal(ZeroObservationStatus.Verified, observation.Status);
        Assert.NotNull(observation.Analysis);
        Assert.Equal(20, observation.Analysis!.Depth);
        Assert.Contains("not mathematical proof", string.Join(" ", observation.Limitations));
        Assert.Contains("move_quality.excellent", observation.EligibleReactionKeys);
        Assert.True(observation.Assisted);
        Assert.Equal(ZeroAssistanceLevel.RecommendedMove, observation.AssistanceLevel);

        var assessment = ZeroAssessmentBuilder.Build(
            input.SessionId,
            input.BoardRevision,
            new[] { observation });
        Assert.Equal(0, assessment.Skills.Single(item =>
            item.Dimension == ZeroSkillDimension.TacticalRecognition).Opportunities);
        Assert.Equal(1, assessment.Skills.Single(item =>
            item.Dimension == ZeroSkillDimension.AdvantagePreservation).Opportunities);
    }

    private static ZeroAnalysisFacts Analysis(int version, int cp, int depth = 20) =>
        new(
            "Stockfish",
            "Stockfish test",
            version,
            10,
            depth,
            1_000,
            new ZeroScore(ScoreKind.Cp, cp, ChessSide.White, cp, null),
            Array.Empty<ZeroAnalysisCandidate>(),
            "normal",
            Array.Empty<string>(),
            ZeroAnalysisStatus.Completed);

    private static ZeroAnalysisFacts MateAnalysis(int version, int mateIn) =>
        new(
            "Stockfish",
            "Stockfish test",
            version,
            10,
            20,
            1_000,
            new ZeroScore(ScoreKind.Mate, mateIn, ChessSide.White, null, mateIn),
            Array.Empty<ZeroAnalysisCandidate>(),
            "normal",
            Array.Empty<string>(),
            ZeroAnalysisStatus.Completed);
}
