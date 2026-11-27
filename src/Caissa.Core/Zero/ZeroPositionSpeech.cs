namespace Caissa.Core.Zero;

/// <summary>Renders bounded chess claims from current engine and referee evidence.</summary>
public static class ZeroPositionSpeech
{
    /// <summary>
    /// Render a completed engine score for the exact FEN and revision from the
    /// player's perspective. Returns null when fresh, usable evidence is absent.
    /// </summary>
    public static string? Evaluation(ZeroAnalysisFacts? analysis, string fen, int revision)
    {
        if (analysis is not { Status: ZeroAnalysisStatus.Completed, Score: { } score } ||
            analysis.PositionVersion != revision ||
            !string.Equals(analysis.Fen, fen, StringComparison.Ordinal))
        {
            return null;
        }

        return score switch
        {
            { Kind: ScoreKind.Mate, MateInForPlayer: > 0 and var mate } =>
                $"Stockfish estimates mate in {mate} for you.",
            { Kind: ScoreKind.Mate, MateInForPlayer: < 0 and var mate } =>
                $"Stockfish estimates mate in {-(long)mate} for your opponent.",
            { Kind: ScoreKind.Cp, PlayerCentipawns: { } cp } =>
                FormattableString.Invariant(
                    $"Stockfish estimates {cp / 100m:+0.00;-0.00;0.00} pawns from your side."),
            _ => null,
        };
    }

    /// <summary>
    /// Render the first supported, current tactical observation. Returns null
    /// when there is no matching verification. Geometry gives no material promise.
    /// </summary>
    public static string? Tactics(
        IEnumerable<ZeroObservation> observations, string sessionId, string fen, int revision)
    {
        foreach (var observation in observations)
        {
            if (!observation.IsCurrentFor(sessionId, revision) ||
                observation.Status is not (ZeroObservationStatus.Geometric or ZeroObservationStatus.Verified) ||
                observation.Tactical is not { SubjectSquare: [>= 'a' and <= 'h', >= '1' and <= '8'] } verified ||
                !string.Equals(verified.Fen, fen, StringComparison.Ordinal))
            {
                continue;
            }

            var speech = (observation.Kind, verified.Pattern, verified.Claim) switch
            {
                (ZeroObservationKind.KnightForkGeometry, "knight-fork", ZeroTacticalClaim.LegalThreat) =>
                    $"The knight on {verified.SubjectSquare} has legal captures on two targets. That does not establish a material gain.",
                (ZeroObservationKind.KnightForkGeometry, "knight-fork", ZeroTacticalClaim.Geometric) =>
                    $"The knight on {verified.SubjectSquare} attacks two targets. Those attacks alone do not establish a winning fork.",
                (ZeroObservationKind.AbsolutePinGeometry, "pin", ZeroTacticalClaim.LegalThreat)
                    when verified.ReplyCoverage is { Exhaustive: true } =>
                    $"The piece on {verified.SubjectSquare} is pinned to its king. It has no legal move off that line.",
                _ => null,
            };
            if (speech is not null)
            {
                return speech;
            }
        }

        return null;
    }
}
