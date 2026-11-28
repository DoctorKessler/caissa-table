using Caissa.Core.Chess;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class MovePreviewTests
{
    [Fact]
    public void Either_side_can_be_previewed_without_changing_the_game()
    {
        var game = new GameSession();
        var before = game.Fen;
        Assert.Equal(new[] { 16, 18 }, game.PreviewTargetsFrom(1).OrderBy(x => x));
        Assert.Equal(new[] { 40, 42 }, game.PreviewTargetsFrom(57).OrderBy(x => x));
        Assert.Empty(game.PreviewTargetsFrom(20));
        Assert.Equal(before, game.Fen);
        Assert.True(game.WhiteToMove);
        Assert.Empty(game.UciMoves);
    }

    [Fact]
    public void Opponent_preview_respects_pins()
    {
        var game = new GameSession("4k3/4r3/8/8/8/8/8/K3R3 w - - 0 1");
        var targets = game.PreviewTargetsFrom(52);
        Assert.Contains(44, targets);
        Assert.DoesNotContain(51, targets);
        Assert.DoesNotContain(53, targets);
    }

    [Fact]
    public void Hypothetical_preview_never_offers_capture_of_the_king()
    {
        var game = new GameSession("4k3/8/8/8/8/8/4R3/4K3 b - - 0 1");
        Assert.DoesNotContain(60, game.PreviewTargetsFrom(12));
    }
}
