using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroPositionSpeechTests
{
    private const string ForkFen =
        "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";

    [Fact]
    public void Evaluation_requires_a_completed_score_for_the_exact_position()
    {
        var analysis = new ZeroAnalysisFacts(
            "Stockfish", null, 4, 50, 12, 20000,
            new ZeroScore(ScoreKind.Cp, 125, ChessSide.White, 125, null),
            Array.Empty<ZeroAnalysisCandidate>(), "normal", Array.Empty<string>(),
            Fen: ForkFen);

        Assert.Equal("Stockfish estimates +1.25 pawns from your side. This is a position estimate, not a count of captured pieces.",
            ZeroPositionSpeech.Evaluation(analysis, ForkFen, 4));
        Assert.Null(ZeroPositionSpeech.Evaluation(analysis, ForkFen, 5));
        Assert.Null(ZeroPositionSpeech.Evaluation(analysis with { Fen = null }, ForkFen, 4));
        Assert.Null(ZeroPositionSpeech.Evaluation(
            analysis with { Status = ZeroAnalysisStatus.Interrupted }, ForkFen, 4));
        Assert.Null(ZeroPositionSpeech.Evaluation(analysis with { Score = null }, ForkFen, 4));
        Assert.Equal("Stockfish estimates mate in 3 for your opponent.",
            ZeroPositionSpeech.Evaluation(analysis with
            {
                Score = new ZeroScore(ScoreKind.Mate, -3, ChessSide.White, null, -3),
            }, ForkFen, 4));
    }

    [Fact]
    public void Fork_uses_referee_evidence_and_downgrades_when_only_geometry_is_available()
    {
        var input = new ZeroObservationInput("game-a", 4, 4, ForkFen, ChessSide.White);
        var legal = new GameSession(ForkFen).LegalUciMoves.ToArray();
        var geometric = ZeroObservationEngine.Observe(input);
        var verified = ZeroObservationEngine.Observe(input with { LegalMoves = legal });

        Assert.Contains("attacks two targets", ZeroPositionSpeech.Tactics(geometric, "game-a", ForkFen, 4));
        Assert.Contains("has legal captures", ZeroPositionSpeech.Tactics(verified, "game-a", ForkFen, 4));
        Assert.Null(ZeroPositionSpeech.Tactics(verified, "game-b", ForkFen, 4));
        Assert.Null(ZeroPositionSpeech.Tactics(verified, "game-a", ForkFen, 5));
        Assert.Null(ZeroPositionSpeech.Tactics(verified, "game-a", "different FEN", 4));
    }

    [Fact]
    public void Absolute_pin_requires_the_referees_legal_move_check()
    {
        const string fen = "4k3/8/8/8/8/4r3/4B3/4K3 w - - 0 1";
        var legal = new GameSession(fen).LegalUciMoves.ToArray();
        var observations = ZeroObservationEngine.Observe(
            new ZeroObservationInput("game-a", 4, 4, fen, ChessSide.White, LegalMoves: legal));

        Assert.Contains("piece on e2 is pinned", ZeroPositionSpeech.Tactics(observations, "game-a", fen, 4));
    }
}
