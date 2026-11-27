using Caissa.Core.Chess;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class RefereeTests
{
    [Fact]
    public void Start_position_perft_three_matches_the_known_count()
    {
        var game = new GameSession();
        Assert.Equal(20, game.Perft(1));
        Assert.Equal(400, game.Perft(2));
        Assert.Equal(8_902, game.Perft(3));
    }

    [Fact]
    public void Kiwipete_perft_two_matches_the_known_count()
    {
        const string kiwipete =
            "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1";
        var game = new GameSession(kiwipete);
        Assert.Equal(2_039, game.Perft(2));
    }

    [Fact]
    public void Fools_mate_is_checkmate_for_black()
    {
        var game = new GameSession();
        game.TryMove(Square("f2"), Square("f3"));
        game.TryMove(Square("e7"), Square("e5"));
        game.TryMove(Square("g2"), Square("g4"));
        var mate = game.TryMove(Square("d8"), Square("h4"));

        Assert.NotNull(mate);
        Assert.True(mate!.IsMate);
        Assert.True(game.IsOver);

        var result = game.Result(playerIsWhite: true);
        Assert.Equal("checkmate", result.Termination);
        Assert.Equal("0-1", result.ResultText);
        Assert.Equal(0.0, result.PlayerScore);
        Assert.False(result.PlayerWon);
    }

    [Fact]
    public void Promotion_requires_an_explicit_piece_and_is_recorded_as_uci()
    {
        var game = new GameSession("8/P7/8/8/8/8/8/k6K w - - 0 1");
        var promotion = game.TryMove(Square("a7"), Square("a8"), 'q');

        Assert.NotNull(promotion);
        Assert.True(promotion!.IsPromotion);
        Assert.Equal("a7a8q", promotion.Uci);
        Assert.Contains("Q", promotion.San);
        Assert.Equal("a7a8q", game.UciMoves[^1]);
    }

    [Fact]
    public void Illegal_move_returns_null_and_does_not_change_the_position()
    {
        var game = new GameSession();
        var before = game.Fen;

        Assert.Null(game.TryMove(Square("e2"), Square("e5")));
        Assert.Equal(before, game.Fen);
        Assert.Empty(game.UciMoves);
    }

    [Fact]
    public void En_passant_is_derived_from_the_authoritative_pre_move_rights()
    {
        var game = new GameSession("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 2");
        var outcome = game.ApplyUci("e5d6");

        Assert.True(outcome.IsCapture);
        Assert.True(outcome.IsEnPassant);
        Assert.Equal("d6", outcome.Uci[2..]);
        Assert.Null(game.PieceAt(Square("d5")));
        Assert.NotNull(game.PieceAt(Square("d6")));
    }

    [Fact]
    public void Move_history_and_legal_moves_track_the_referee()
    {
        var game = new GameSession();

        Assert.Equal(20, game.LegalUciMoves.Count);
        var move = game.TryMove(Square("e2"), Square("e4"));

        Assert.NotNull(move);
        Assert.Single(game.MoveHistory);
        Assert.Same(move, game.MoveHistory[0]);
        Assert.Equal(1, move!.Ply);
        Assert.Equal(game.UciMoves.Count, game.MoveHistory.Count);
        Assert.Contains("e7e5", game.LegalUciMoves);
        Assert.Equal(GameSession.StartFen, game.InitialFen);
    }

    [Fact]
    public void Repetition_is_detected_by_the_referee()
    {
        var game = new GameSession();
        for (var i = 0; i < 2; i++)
        {
            game.TryMove(Square("g1"), Square("f3"));
            game.TryMove(Square("g8"), Square("f6"));
            game.TryMove(Square("f3"), Square("g1"));
            game.TryMove(Square("f6"), Square("g8"));
        }

        Assert.True(game.IsOver);
        Assert.Equal("threefold-repetition", game.Result(true).Termination);
    }

    private static int Square(string name) => name[0] - 'a' + ((name[1] - '1') * 8);
}
