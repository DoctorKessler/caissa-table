using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroHintTests
{
    [Theory]
    [InlineData("can i have a hint?", ZeroHintRequestKind.Guided)]
    [InlineData("any hints for me?", ZeroHintRequestKind.Guided)]
    [InlineData("any tips for me?", ZeroHintRequestKind.Guided)]
    [InlineData("what should I look at?", ZeroHintRequestKind.Guided)]
    [InlineData("what should I look at", ZeroHintRequestKind.Guided)]
    [InlineData("what's the best move?", ZeroHintRequestKind.SpecificMove)]
    [InlineData("show me the specific move", ZeroHintRequestKind.SpecificMove)]
    [InlineData("which move?", ZeroHintRequestKind.SpecificMove)]
    [InlineData("what is a hint?", ZeroHintRequestKind.None)]
    [InlineData("I liked your hint", ZeroHintRequestKind.None)]
    [InlineData("give me a hint about Coty's past", ZeroHintRequestKind.None)]
    [InlineData("how does a knight move?", ZeroHintRequestKind.None)]
    public void Routes_only_requests_for_board_assistance(string question, ZeroHintRequestKind expected) =>
        Assert.Equal(expected, ZeroHintRequest.Classify(question));

    [Theory]
    [InlineData("yes", true)]
    [InlineData("yes please!", true)]
    [InlineData("go ahead", true)]
    [InlineData("yes I like punk", false)]
    [InlineData("no", false)]
    public void Recognizes_short_opt_in_without_reclassifying_other_chat(string text, bool expected) =>
        Assert.Equal(expected, ZeroHintRequest.IsAffirmative(text));

    [Fact]
    public void Hints_require_the_current_position_and_a_legal_engine_candidate()
    {
        var session = new GameSession();
        var score = new ZeroScore(ScoreKind.Cp, 20, ChessSide.White, 20, null);
        var candidate = new ZeroAnalysisCandidate(1, score, new[] { "e2e4" }, Array.Empty<string>());
        var analysis = new ZeroAnalysisFacts("Stockfish", null, 0, 20, 10, 2000, score,
            new[] { candidate }, "normal", Array.Empty<string>(), Fen: session.Fen);
        var gentle = ZeroPositionSpeech.Hint(analysis, session, specificMove: false);
        Assert.Contains("pawn on e2", gentle);
        Assert.DoesNotContain("e4", gentle);
        var specific = ZeroPositionSpeech.Hint(analysis, session, specificMove: true);
        Assert.Contains("e4", specific);
        Assert.Contains("pawn", specific);
        Assert.Null(ZeroPositionSpeech.Hint(analysis with { Fen = "other" }, session, false));
        Assert.Null(ZeroPositionSpeech.Hint(analysis with { PositionVersion = 1 }, session, false));
        Assert.Null(ZeroPositionSpeech.Hint(analysis with { Status = ZeroAnalysisStatus.Interrupted }, session, false));
        Assert.Null(ZeroPositionSpeech.Hint(analysis with { Candidates = new[] { candidate with { PvUci = new[] { "e2e5" } } } }, session, false));
        Assert.Equal(0, session.Ply);
    }
}
