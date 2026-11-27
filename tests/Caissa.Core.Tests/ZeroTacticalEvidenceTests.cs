using Caissa.Core.Chess;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Engine confirmation and reply coverage are evidence with provenance. A bound,
/// a stale search or a truncated reply enumeration must never be presented as
/// proof of a winning tactic.
/// </summary>
public sealed class ZeroTacticalEvidenceTests
{
    private const string Settings = "engine=stockfish;nodes=20000;multipv=1;hash=32;threads=1";
    private static readonly ZeroEngineSearchSettings SearchSettings =
        new(Settings, 20_000);

    [Fact]
    public void Engine_confirmation_binds_request_generation_settings_and_exact_score()
    {
        var session = new GameSession();
        var confirmation = Build(
            new UciAnalysis(
                "e2e4", 16, 20_000, 24, null,
                new[] { "e2e4", "e7e5" }, "Stockfish 19"),
            session.Fen,
            session.LegalUciMoves.ToArray());

        Assert.NotNull(confirmation);
        Assert.Equal("req-7", confirmation!.RequestId);
        Assert.Equal(4, confirmation.Generation);
        Assert.Equal(Settings, confirmation.SettingsId);
        Assert.Equal(20_000, confirmation.NodesBudget);
        Assert.True(confirmation.ExactScore);
        Assert.True(confirmation.BestMoveLegal);
        Assert.True(confirmation.ConfirmsBestMove);
        Assert.Equal(ZeroTacticalEngineScoreKind.Centipawns, confirmation.ScoreKind);
        Assert.Equal(24, confirmation.ScoreCentipawns);
        Assert.Equal(UciScoreBound.None, confirmation.Bound);
    }

    [Fact]
    public void Uci_bound_is_parsed_and_never_treated_as_exact()
    {
        var analysis = UciEngine.ParseAnalysis(
            new[]
            {
                "info depth 14 score cp 35 lowerbound nodes 20000 pv e2e4",
                "bestmove e2e4",
            },
            "Stockfish 19");
        Assert.Equal(UciScoreBound.Lower, analysis.ScoreBound);

        var session = new GameSession();
        var confirmation = Build(
            analysis,
            session.Fen,
            session.LegalUciMoves.ToArray());

        Assert.NotNull(confirmation);
        Assert.False(confirmation!.ExactScore);
        Assert.False(confirmation.ConfirmsBestMove);
        Assert.Contains("score-is-a-bound-not-exact", confirmation.Limitations);
    }

    [Fact]
    public void Bounded_engine_score_is_not_exposed_as_an_exact_projection()
    {
        var analysis = new UciAnalysis(
            "e2e4", 12, 20_000, 30, null, Array.Empty<string>(),
            "Stockfish 19", UciScoreBound.Lower);

        Assert.Null(ZeroStockfishAssessment.Build(
            analysis,
            positionVersion: 0,
            whiteToMove: true,
            playerIsWhite: true,
            elapsedMs: 10));
    }

    [Fact]
    public void Mate_score_stays_mate_and_is_never_converted_to_centipawns()
    {
        const string fen = "7k/6pp/8/8/8/8/8/4R1K1 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var confirmation = Build(
            new UciAnalysis(
                "e1e8", 12, 20_000, null, 1,
                new[] { "e1e8" }, "Stockfish 19"),
            fen,
            legal);

        Assert.NotNull(confirmation);
        Assert.Equal(ZeroTacticalEngineScoreKind.Mate, confirmation!.ScoreKind);
        Assert.Equal(1, confirmation.MateIn);
        Assert.Null(confirmation.ScoreCentipawns);
        Assert.True(confirmation.ExactScore);
        Assert.True(confirmation.ConfirmsBestMove);
    }

    [Fact]
    public void Stale_fen_or_illegal_best_move_does_not_confirm()
    {
        var session = new GameSession();
        var legal = session.LegalUciMoves.ToArray();
        Assert.Null(ZeroTacticalEngineConfirmation.Build(
            new UciAnalysis("e2e4", 12, 20_000, 10, null, Array.Empty<string>(), "Stockfish"),
            "req-1",
            1,
            session.Fen,
            expectedFen: "8/8/8/8/8/8/8/8 w - - 0 1",
            legal,
            SearchSettings));

        var illegal = ZeroTacticalEngineConfirmation.Build(
            new UciAnalysis("a1a8", 12, 20_000, 10, null, Array.Empty<string>(), "Stockfish"),
            "req-2",
            1,
            session.Fen,
            expectedFen: session.Fen,
            legal,
            SearchSettings);
        Assert.NotNull(illegal);
        Assert.False(illegal!.BestMoveLegal);
        Assert.False(illegal.ConfirmsBestMove);
        Assert.Contains("bestmove-not-in-referee-legal-list", illegal.Limitations);
    }

    [Fact]
    public void Engine_confirmation_attaches_only_to_its_own_fen()
    {
        var session = new GameSession();
        var legal = session.LegalUciMoves.ToArray();
        var verification = ZeroTacticalVerifier.VerifyCapture(
            session.Fen, "e2", "e4", legal);
        var confirmation = Build(
            new UciAnalysis("e2e4", 16, 20_000, 24, null, Array.Empty<string>(), "Stockfish"),
            session.Fen,
            legal);

        var attached = verification.WithEngine(confirmation);
        Assert.NotNull(attached.Engine);

        var otherFen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var otherLegal = new GameSession(otherFen).LegalUciMoves.ToArray();
        var other = Build(
            new UciAnalysis("d1e2", 16, 20_000, 24, null, Array.Empty<string>(), "Stockfish"),
            otherFen,
            otherLegal);
        Assert.Null(verification.WithEngine(other).Engine);
    }

    [Fact]
    public void Fork_records_every_legal_reply_within_the_budget()
    {
        const string fen = "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";
        var result = ZeroTacticalVerifier.VerifyFork(
            fen, "f3", new GameSession(fen).LegalUciMoves.ToArray());

        Assert.NotNull(result.ReplyCoverage);
        Assert.Equal(
            result.ReplyCoverage!.LegalReplies,
            result.ReplyCoverage.EnumeratedReplies);
        Assert.Equal(result.ReplyCoverage.Exhaustive, result.Exhaustive);
        Assert.Contains(
            "referee-legal-reply-enumeration",
            result.ReplyCoverage.Method,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Fork_reply_coverage_is_scoped_to_the_first_legal_capture()
    {
        const string fen = "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";
        var result = ZeroTacticalVerifier.VerifyFork(
            fen, "f3", new GameSession(fen).LegalUciMoves.ToArray());

        var firstTarget = result.SupportingFacts
            .Where(fact => fact.StartsWith("legal knight move to ", StringComparison.Ordinal))
            .Select(fact => fact[^2..])
            .First();
        var capture = $"f3{firstTarget}";
        Assert.Contains(
            $"Reply coverage applies only to the first legal capture {capture};",
            result.Summary,
            StringComparison.Ordinal);
        Assert.Contains("reply-coverage-first-legal-capture-only", result.Limitations);
        Assert.Contains(
            $"reply coverage analysed only the first legal capture {capture}",
            result.SupportingFacts);
    }

    [Fact]
    public void Pin_records_the_pinned_pieces_complete_legal_reply_set()
    {
        const string fen = "4k3/8/8/8/8/4r3/4B3/4K3 w - - 0 1";
        var result = ZeroTacticalVerifier.VerifyPin(
            fen, "e2", new GameSession(fen).LegalUciMoves.ToArray());

        Assert.Equal(ZeroTacticalClaim.LegalThreat, result.Claim);
        Assert.NotNull(result.ReplyCoverage);
        Assert.Equal(0, result.ReplyCoverage!.LegalReplies);
        Assert.True(result.ReplyCoverage.Exhaustive);
        Assert.True(result.Exhaustive);
        Assert.False(result.HasVerifiedMaterialGain);
    }

    [Fact]
    public void Pin_without_a_referee_list_stays_geometric()
    {
        const string fen = "4k3/8/8/8/8/4r3/4B3/4K3 w - - 0 1";
        var result = ZeroTacticalVerifier.VerifyPin(fen, "e2", legalMoves: null);

        Assert.Equal(ZeroTacticalClaim.Geometric, result.Claim);
        Assert.False(result.IsActionable);
        Assert.Contains(
            "absolute-pin-requires-referee-legality",
            result.Limitations);
    }

    [Fact]
    public void Capture_counts_legal_replies_and_recaptures_without_claiming_a_win()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var result = ZeroTacticalVerifier.VerifyCapture(
            fen, "d1", "e2", new GameSession(fen).LegalUciMoves.ToArray());

        Assert.NotNull(result.ReplyCoverage);
        Assert.Equal(
            result.ReplyCoverage!.LegalReplies,
            result.ReplyCoverage.EnumeratedReplies);
        // The bounded exchange is material evidence, but it is not a forced mate.
        Assert.True(result.HasVerifiedMaterialGain);
        Assert.False(result.ReportsForcedMate);
        Assert.Contains("bounded-see-depth-8", result.Limitations);
    }

    [Fact]
    public void Material_gain_is_reported_without_requiring_checkmate()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var verification = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "e2", legal);
        var confirmation = Build(
            new UciAnalysis("d1e2", 16, 20_000, 150, null, Array.Empty<string>(), "Stockfish"),
            fen,
            legal);

        var verified = verification.WithEngine(confirmation);

        Assert.True(verified.HasVerifiedMaterialGain);
        Assert.True(verified.HasEngineSupport);
        Assert.False(verified.ReportsForcedMate);
        Assert.Equal("d1e2", verified.CandidateMove);
    }

    [Fact]
    public void Exact_engine_mate_turns_material_gain_into_a_verified_win()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var verification = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "e2", legal);
        var confirmation = Build(
            new UciAnalysis("d1e2", 16, 20_000, null, 2, Array.Empty<string>(), "Stockfish"),
            fen,
            legal);

        var verified = verification.WithEngine(confirmation);

        Assert.True(verified.HasVerifiedMaterialGain);
        Assert.True(verified.ReportsForcedMate);
        Assert.True(verified.HasVerifiedMaterialGain && verified.ReportsForcedMate);
    }

    [Fact]
    public void A_mate_score_against_the_candidate_never_verifies_a_win()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var verification = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "e2", legal);
        var confirmation = Build(
            new UciAnalysis("d1e2", 16, 20_000, null, -2, Array.Empty<string>(), "Stockfish"),
            fen,
            legal);

        var verified = verification.WithEngine(confirmation);

        Assert.True(verified.HasEngineSupport);
        Assert.False(verified.ReportsForcedMate);
        Assert.False(verified.HasVerifiedMaterialGain && verified.ReportsForcedMate);
    }

    [Fact]
    public void Engine_confirmation_for_another_candidate_does_not_attach()
    {
        const string fen = "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var fork = ZeroTacticalVerifier.VerifyFork(fen, "f3", legal);
        var confirmation = Build(
            new UciAnalysis("b1c3", 16, 20_000, 24, null, Array.Empty<string>(), "Stockfish"),
            fen,
            legal);

        var attached = fork.WithEngine(confirmation);

        Assert.NotNull(fork.CandidateMove);
        Assert.Null(attached.Engine);
        Assert.False(attached.HasEngineSupport);
    }

    [Fact]
    public void Confirmation_from_another_generation_is_rejected()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var verification = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "e2", legal);
        var confirmation = Build(
            new UciAnalysis("d1e2", 16, 20_000, 150, null, Array.Empty<string>(), "Stockfish"),
            fen,
            legal);

        Assert.Null(verification.WithEngine(confirmation, expectedGeneration: 5).Engine);
        Assert.NotNull(verification.WithEngine(confirmation, expectedGeneration: 4).Engine);
    }

    [Fact]
    public void Confirmation_must_match_the_expected_search_settings()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var verification = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "e2", legal);
        var confirmation = Build(
            new UciAnalysis("d1e2", 16, 20_000, 150, null, Array.Empty<string>(), "Stockfish"),
            fen,
            legal);

        Assert.NotNull(verification.WithEngine(
            confirmation,
            expectedSettings: SearchSettings).Engine);

        var fewerNodes = SearchSettings with { NodesBudget = 10_000 };
        Assert.Null(verification.WithEngine(
            confirmation,
            expectedSettings: fewerNodes).Engine);
        Assert.Contains("nodes:20000", fewerNodes.Mismatches(confirmation!));
    }

    [Fact]
    public void Tactical_limitations_flow_into_the_observation()
    {
        const string fen = "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";
        var observations = ZeroObservationEngine.Observe(new ZeroObservationInput(
            "game-1",
            1,
            1,
            fen,
            ChessSide.White,
            LegalMoves: new GameSession(fen).LegalUciMoves.ToArray()));

        var fork = Assert.Single(observations.Where(item =>
            item.Kind == ZeroObservationKind.KnightForkGeometry));
        Assert.Contains("reply-coverage-first-legal-capture-only", fork.Limitations);
        Assert.Contains("material-outcome-not-proven", fork.Limitations);
    }

    private static ZeroTacticalEngineConfirmation? Build(
        UciAnalysis analysis,
        string fen,
        IReadOnlyCollection<string> legalMoves) =>
        ZeroTacticalEngineConfirmation.Build(
            analysis,
            "req-7",
            4,
            fen,
            expectedFen: fen,
            legalMoves,
            SearchSettings);
}
