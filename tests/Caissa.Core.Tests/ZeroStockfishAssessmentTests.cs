using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroStockfishAssessmentTests
{
    [Theory]
    [InlineData(true, true, 24, 24)]   // White to move, player is White.
    [InlineData(true, false, 24, -24)] // White to move, player is Black.
    [InlineData(false, true, 18, -18)] // Black to move, player is White.
    [InlineData(false, false, 18, 18)] // Black to move, player is Black.
    public void Centipawn_score_is_normalized_to_the_player(
        bool whiteToMove,
        bool playerIsWhite,
        int stockfishCentipawns,
        int expectedPlayerCentipawns)
    {
        var analysis = new UciAnalysis(
            whiteToMove ? "e2e4" : "e7e5",
            18,
            120_000,
            stockfishCentipawns,
            null,
            whiteToMove ? new[] { "e2e4", "e7e5" } : new[] { "e7e5", "g1f3" },
            "Stockfish 19");

        var result = ZeroStockfishAssessment.Build(
            analysis,
            positionVersion: 12,
            whiteToMove,
            playerIsWhite,
            elapsedMs: 55);

        Assert.NotNull(result);
        var score = result!.Score;
        Assert.NotNull(score);
        Assert.Equal(ScoreKind.Cp, score.Kind);
        Assert.Equal(stockfishCentipawns, score.Value);
        Assert.Equal(
            whiteToMove ? ChessSide.White : ChessSide.Black,
            score.Perspective);
        Assert.Equal(expectedPlayerCentipawns, score.PlayerCentipawns);
        Assert.Null(score.MateInForPlayer);
        Assert.Equal(12, result.PositionVersion);
        Assert.Equal(55, result.ElapsedMs);

        var candidate = Assert.Single(result.Candidates);
        Assert.Same(score, candidate.Score);
        Assert.Equal(analysis.PrincipalVariation, candidate.PvUci);
    }

    [Theory]
    [InlineData(true, true, 3, 3)]     // White to move and player is White.
    [InlineData(true, false, 3, -3)]   // White to move, player is Black.
    [InlineData(false, false, -2, -2)] // Black to move and player is Black.
    [InlineData(false, true, -2, 2)]   // Black to move, player is White.
    public void Mate_score_keeps_mate_distance_and_normalizes_the_sign(
        bool whiteToMove,
        bool playerIsWhite,
        int stockfishMateIn,
        int expectedMateForPlayer)
    {
        var analysis = new UciAnalysis(
            whiteToMove ? "d1h5" : "d8h4",
            12,
            40_000,
            null,
            stockfishMateIn,
            whiteToMove ? new[] { "d1h5", "g8f6" } : new[] { "d8h4", "g1f3" },
            "Stockfish 19");

        var result = ZeroStockfishAssessment.Build(
            analysis,
            positionVersion: 7,
            whiteToMove,
            playerIsWhite,
            elapsedMs: 25);

        Assert.NotNull(result);
        var score = result!.Score;
        Assert.NotNull(score);
        Assert.Equal(ScoreKind.Mate, score.Kind);
        Assert.Equal(stockfishMateIn, score.Value);
        Assert.Equal(
            whiteToMove ? ChessSide.White : ChessSide.Black,
            score.Perspective);
        Assert.Null(score.PlayerCentipawns);
        Assert.Equal(expectedMateForPlayer, score.MateInForPlayer);

        var candidate = Assert.Single(result.Candidates);
        Assert.Same(score, candidate.Score);
        Assert.Equal(analysis.PrincipalVariation, candidate.PvUci);
    }
}