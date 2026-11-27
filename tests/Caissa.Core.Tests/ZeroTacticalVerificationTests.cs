using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Tactical claims are hypotheses until geometry, referee legality and a local
/// exchange check all agree. These tests keep that distinction explicit.
/// </summary>
public sealed class ZeroTacticalVerificationTests
{
    private static string[] Legal(string fen) => new GameSession(fen).LegalUciMoves.ToArray();

    [Fact]
    public void Fork_reports_legal_targets_without_claiming_material_win()
    {
        const string fen = "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";
        var result = ZeroTacticalVerifier.VerifyFork(fen, "f3", Legal(fen));

        Assert.Contains(
            result.Claim,
            new[] { ZeroTacticalClaim.Geometric, ZeroTacticalClaim.LegalThreat });
        Assert.Contains(result.SupportingFacts, fact => fact.Contains("e5", StringComparison.Ordinal));
        Assert.Contains(result.SupportingFacts, fact => fact.Contains("g5", StringComparison.Ordinal));
        Assert.False(result.HasVerifiedMaterialGain);
        Assert.Contains("material-outcome-not-proven", result.Limitations);
    }

    [Fact]
    public void Fork_without_legal_captures_is_only_geometric()
    {
        const string fen = "rnbqkb1r/pppppppp/8/4n1n1/8/5N2/PPPPPPPP/RNBQKB1R w KQkq - 0 1";
        var result = ZeroTacticalVerifier.VerifyFork(fen, "f3", Array.Empty<string>());

        Assert.Equal(ZeroTacticalClaim.Geometric, result.Claim);
        Assert.Contains("not two legally", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.False(result.IsActionable);
    }

    [Fact]
    public void Pin_is_not_reported_as_all_replies_illegal()
    {
        const string fen = "4k3/8/8/8/8/4r3/4B3/4K3 w - - 0 1";
        var result = ZeroTacticalVerifier.VerifyPin(fen, "e2", Legal(fen));

        Assert.True(result.Claim is
            ZeroTacticalClaim.Geometric or ZeroTacticalClaim.LegalThreat);
        Assert.Contains(
            result.Limitations,
            item => item == "absolute-pin-requires-referee-legality");
        Assert.False(result.HasVerifiedMaterialGain);
    }

    [Fact]
    public void Capture_uses_referee_legality_and_a_bounded_exchange()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var result = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "e2", Legal(fen));

        Assert.Equal(ZeroTacticalClaim.FavorableExchange, result.Claim);
        Assert.NotNull(result.LocalNetPawns);
        Assert.True(result.LocalNetPawns > 0);
        Assert.False(result.Exhaustive);
        Assert.Contains("bounded-see-depth-8", result.Limitations);
    }

    [Fact]
    public void Illegal_capture_returns_invalid_without_a_claim()
    {
        const string fen = "4k3/8/8/8/8/8/4p3/3QK3 w - - 0 1";
        var result = ZeroTacticalVerifier.VerifyCapture(fen, "d1", "d8", Legal(fen));

        Assert.Equal(ZeroTacticalClaim.Invalid, result.Claim);
        Assert.False(result.IsActionable);
        Assert.Empty(result.SupportingFacts);
    }

    [Fact]
    public void Invalid_fen_is_explicitly_insufficient()
    {
        var result = ZeroTacticalVerifier.VerifyFork("not a fen", "f3", Array.Empty<string>());
        Assert.Equal(ZeroTacticalClaim.Invalid, result.Claim);
        Assert.Contains("invalid-input", result.Limitations);
    }
}
