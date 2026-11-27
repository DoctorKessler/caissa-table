using System.Diagnostics;
using Caissa.Core.Zero;
using Xunit;
using Xunit.Abstractions;

namespace Caissa.Core.Tests;

public sealed class ZeroObservationTests
{
    private const string Session = "game-test-observation";
    private readonly ITestOutputHelper _output;

    public ZeroObservationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Observation_engine_measurement()
    {
        const int iterations = 2_000;
        var beforeBytes = GC.GetTotalMemory(forceFullCollection: true);
        var clock = Stopwatch.StartNew();
        IReadOnlyList<ZeroObservation>? last = null;
        for (var index = 0; index < iterations; index++)
        {
            last = Observe("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1", ChessSide.White);
        }

        clock.Stop();
        var afterBytes = GC.GetTotalMemory(forceFullCollection: false);
        _output.WriteLine(
            $"phase5-observation-benchmark iterations={iterations} " +
            $"elapsed_ms={clock.Elapsed.TotalMilliseconds:0.###} " +
            $"managed_delta_bytes={afterBytes - beforeBytes} " +
            $"observations_last={last?.Count ?? 0}");
        Assert.NotNull(last);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Development_counts_pieces_off_their_home_squares()
    {
        var observations = Observe(
            "rnbqkbnr/pppppppp/8/8/4N3/8/PPPPPPPP/RNBQKB1R w KQkq - 0 1",
            ChessSide.White);
        var development = observations.Single(item =>
            item.Kind == ZeroObservationKind.PieceDevelopment);

        Assert.Contains("1 minor piece", development.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Knight_fork_is_geometric_and_not_counted_as_a_tactic()
    {
        var observations = Observe(
            "4k3/8/2r3r1/4N3/8/8/8/4K3 w - - 0 1",
            ChessSide.White);

        var fork = Assert.Single(observations,
            item => item.Kind == ZeroObservationKind.KnightForkGeometry);
        Assert.Equal(ZeroObservationStatus.Geometric, fork.Status);
        Assert.Null(fork.OpportunityOutcome);
        Assert.Contains("not proof", string.Join(" ", fork.Limitations), StringComparison.OrdinalIgnoreCase);

        var assessment = ZeroAssessmentBuilder.Build(Session, 1, observations);
        Assert.Equal(0, assessment.OpportunityCount);
        Assert.False(assessment.SufficientEvidence);
        Assert.Equal("tactical recognition", assessment.Skills
            .Single(skill => skill.Dimension == ZeroSkillDimension.TacticalRecognition)
            .Summary.Split(':')[0]);
    }

    [Fact]
    public void Attacked_piece_without_a_supplied_legal_capture_is_not_hanging()
    {
        // The black queen attacks the rook on a1, but the fixture deliberately
        // supplies no legal capture. Geometry alone may not call the rook hanging.
        var observations = Observe(
            "4k3/8/8/8/8/8/1q6/R3K3 b - - 0 1",
            ChessSide.White);

        Assert.DoesNotContain(observations, item =>
            item.Kind == ZeroObservationKind.CapturablePieces);
        var attacked = observations.Single(item =>
            item.Kind == ZeroObservationKind.AttackedPieces);
        Assert.Contains("not a claim", attacked.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(observations, item =>
            item.Kind == ZeroObservationKind.CapturablePieces);
    }

    [Fact]
    public void Absolute_pin_is_reported_as_geometry_only()
    {
        var observations = Observe(
            "4r1k1/8/8/8/8/8/4N3/4K3 w - - 0 1",
            ChessSide.White);

        var pin = Assert.Single(observations,
            item => item.Kind == ZeroObservationKind.AbsolutePinGeometry);
        Assert.Equal(ZeroObservationStatus.Geometric, pin.Status);
        Assert.Null(pin.OpportunityOutcome);
        Assert.Contains("relative pins", string.Join(" ", pin.Limitations), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Material_change_and_pawn_structure_are_geometry_facts()
    {
        var observations = ZeroObservationEngine.Observe(new ZeroObservationInput(
            Session,
            4,
            4,
            "4k3/8/8/8/8/8/P1P4K/q7 w - - 0 4",
            ChessSide.White,
            PreviousFen: "4k3/8/8/8/8/8/P1P4K/R6q w - - 0 3",
            LastMoveUci: "h1a1",
            MoveSan: "Qxa1",
            LegalMoves: Array.Empty<string>(),
            Actor: ZeroObservationActor.Player));

        Assert.Contains(observations, item =>
            item.Kind == ZeroObservationKind.MaterialChange);
        Assert.Contains(observations, item =>
            item.Kind == ZeroObservationKind.IsolatedPawns);
        Assert.Contains(observations, item =>
            item.Kind == ZeroObservationKind.PassedPawns);
        Assert.Contains(observations, item =>
            item.Kind == ZeroObservationKind.OpenFiles ||
            item.Kind == ZeroObservationKind.SemiOpenFiles);
    }

    [Fact]
    public void Opponent_legal_capture_is_an_immediate_threat()
    {
        var observations = Observe(
            "4k3/8/8/8/8/8/4q3/R3R2K b - - 0 1",
            ChessSide.White,
            legalMoves: new[] { "e2e1" });

        Assert.Contains(observations, item =>
            item.Kind == ZeroObservationKind.ImmediateThreat);
    }

    [Fact]
    public void Unsupported_dimension_is_insufficient_not_zero()
    {
        var assessment = ZeroAssessmentBuilder.Build(
            Session,
            1,
            Array.Empty<ZeroObservation>());
        var calculation = assessment.Skills.Single(item =>
            item.Dimension == ZeroSkillDimension.CalculationQuality);

        Assert.False(calculation.HasSufficientEvidence);
        Assert.Contains("insufficient", calculation.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Legal_capture_is_verified_but_a_queen_capture_is_not_called_winning()
    {
        var observations = Observe(
            "4k3/8/8/8/8/8/4q3/R3R2K b - - 0 1",
            ChessSide.White,
            legalMoves: new[] { "e2e1" });

        var capture = Assert.Single(observations,
            item => item.Kind == ZeroObservationKind.CapturablePieces);
        Assert.Equal(ZeroObservationActor.Opponent, capture.Actor);
        Assert.DoesNotContain("winning", capture.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Discovered_attack_requires_a_verified_vacated_line()
    {
        var observations = ZeroObservationEngine.Observe(new ZeroObservationInput(
            Session,
            2,
            2,
            "7k/8/8/8/2Pq4/8/1B6/4K3 w - - 0 2",
            ChessSide.White,
            PreviousFen: "7k/8/8/8/3q4/2P5/1B6/4K3 w - - 0 1",
            LastMoveUci: "c3c4",
            MoveSan: "c4",
            LegalMoves: Array.Empty<string>(),
            Actor: ZeroObservationActor.Player));

        var discovered = Assert.Single(observations, item =>
            item.Kind == ZeroObservationKind.DiscoveredAttackGeometry);
        Assert.Equal(ZeroObservationStatus.Geometric, discovered.Status);
        Assert.Contains("opened a line", discovered.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Observations_are_scoped_to_the_exact_session_and_revision()
    {
        var observation = Observe(
            "4k3/8/8/8/8/8/8/4K3 w - - 0 1",
            ChessSide.White,
            revision: 7).First();

        Assert.True(observation.IsCurrentFor(Session, 7));
        Assert.False(observation.IsCurrentFor(Session, 8));
        Assert.False(observation.IsCurrentFor("game-other", 7));
    }

    [Fact]
    public void Assessment_deduplicates_the_same_underlying_opportunity()
    {
        var first = Opportunity("obs_1", "move_quality_1", 1, 4, false);
        var duplicate = Opportunity("obs_2", "move_quality_1", 2, 5, false);

        var assessment = ZeroAssessmentBuilder.Build(Session, 5, new[] { first, duplicate });

        Assert.Equal(1, assessment.OpportunityCount);
        Assert.Equal(1, assessment.Skills
            .Single(skill => skill.Dimension == ZeroSkillDimension.TacticalRecognition)
            .Opportunities);
    }

    [Fact]
    public void Assessment_keeps_assisted_and_independent_counts_separate()
    {
        var independent = Opportunity("obs_1", "move_quality_1", 1, 4, false);
        var assisted = Opportunity("obs_2", "move_quality_2", 2, 5, true);

        var assessment = ZeroAssessmentBuilder.Build(
            Session,
            5,
            new[] { independent, assisted });

        Assert.Equal(2, assessment.OpportunityCount);
        Assert.Equal(1, assessment.AssistedOpportunities);
        Assert.Equal(1, assessment.IndependentOpportunities);
        Assert.Contains("assisted", assessment.ToSummaryText(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(assessment.StrategicObservations!, item =>
            item.Kind == "assistance_mix");
    }

    [Fact]
    public void Recovery_is_described_as_observable_outcomes_not_resilience()
    {
        var failed = Opportunity(
            "obs_1",
            "move_quality_1",
            1,
            4,
            false,
            ZeroOpportunityOutcome.Unsuccessful);
        var recovered = Opportunity(
            "obs_2",
            "move_quality_2",
            2,
            5,
            false,
            ZeroOpportunityOutcome.Successful);

        var assessment = ZeroAssessmentBuilder.Build(Session, 5, new[] { failed, recovered });
        var recovery = Assert.Single(assessment.StrategicObservations!, item =>
            item.Kind == "recovery_after_error");
        Assert.Contains("not resilience", string.Join(" ", recovery.Limitations));
    }

    [Fact]
    public void Empty_assessment_reports_insufficient_evidence_without_a_score()
    {
        var assessment = ZeroAssessmentBuilder.Build(
            Session,
            0,
            Array.Empty<ZeroObservation>());

        Assert.False(assessment.SufficientEvidence);
        Assert.Equal(0, assessment.OpportunityCount);
        Assert.Contains("No skill score has been invented", assessment.ToSummaryText());
        Assert.DoesNotContain("0%", assessment.ToSummaryText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Teaching_policy_never_escalates_a_level()
    {
        Assert.False(ZeroTeachingPolicy.AllowsRecommendedMove(ZeroAssistanceLevel.None));
        Assert.False(ZeroTeachingPolicy.AllowsTacticalExplanation(ZeroAssistanceLevel.DirectionalHint));
        Assert.True(ZeroTeachingPolicy.AllowsRecommendedMove(ZeroAssistanceLevel.RecommendedMove));
        Assert.True(ZeroTeachingPolicy.AllowsFullSolution(ZeroAssistanceLevel.FullSolution));
        Assert.True(ZeroTeachingPolicy.CountsAsIndependent(ZeroAssistanceLevel.None));
        Assert.False(ZeroTeachingPolicy.CountsAsIndependent(ZeroAssistanceLevel.DirectionalHint));
    }

    [Fact]
    public void Strict_teaching_defers_until_the_decision_is_committed()
    {
        Assert.True(ZeroTeachingPolicy.DefersUntilDecision(
            ZeroAssistanceLevel.None,
            strictAssessmentOrCompetitive: true));
        Assert.True(ZeroTeachingPolicy.DefersUntilDecision(
            ZeroAssistanceLevel.DirectionalHint,
            strictAssessmentOrCompetitive: true));
        Assert.False(ZeroTeachingPolicy.DefersUntilDecision(
            ZeroAssistanceLevel.TacticalExplanation,
            strictAssessmentOrCompetitive: true));
        Assert.False(ZeroTeachingPolicy.DefersUntilDecision(
            ZeroAssistanceLevel.None,
            strictAssessmentOrCompetitive: false));
    }

    [Fact]
    public void Teaching_intervention_needs_a_fact_and_respects_both_cooldowns()
    {
        Assert.False(ZeroTeachingPolicy.ShouldIntervene(
            ZeroAssistanceLevel.GuidingQuestion, false, 100, 100));
        Assert.False(ZeroTeachingPolicy.ShouldIntervene(
            ZeroAssistanceLevel.GuidingQuestion, true, 2, 100));
        Assert.False(ZeroTeachingPolicy.ShouldIntervene(
            ZeroAssistanceLevel.GuidingQuestion, true, 100, 2));
        Assert.True(ZeroTeachingPolicy.ShouldIntervene(
            ZeroAssistanceLevel.GuidingQuestion, true, 3, 6));
    }

    private static ZeroObservation Opportunity(
        string id,
        string underlying,
        int revision,
        int ply,
        bool assisted,
        ZeroOpportunityOutcome outcome = ZeroOpportunityOutcome.Successful) =>
        new(
            id,
            ZeroObservationKind.MoveQuality,
            Session,
            revision,
            "e2e4",
            ZeroObservationActor.Player,
            ChessSide.White,
            new[] { "position_evaluation" },
            "test fixture",
            null,
            ZeroObservationStatus.Verified,
            new[] { ZeroSkillDimension.TacticalRecognition },
            Array.Empty<string>(),
            "A test opportunity.",
            Array.Empty<string>(),
            underlying,
            outcome,
            assisted,
            "e4",
            ply);

    private static IReadOnlyList<ZeroObservation> Observe(
        string fen,
        ChessSide playerSide,
        int revision = 1,
        IReadOnlyList<string>? legalMoves = null) =>
        ZeroObservationEngine.Observe(new ZeroObservationInput(
            Session,
            revision,
            revision,
            fen,
            playerSide,
            LegalMoves: legalMoves,
            Actor: ZeroObservationActor.Player));
}
