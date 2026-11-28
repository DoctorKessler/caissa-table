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
                    $"Stockfish estimates {cp / 100m:+0.00;-0.00;0.00} pawns from your side. This is a position estimate, not a count of captured pieces."),
            _ => null,
        };
    }

    /// <summary>
    /// Render a gentle clue or exact move from a completed, legal engine candidate
    /// for the session's exact position. Returns null for stale or unusable analysis.
    /// Does not modify the supplied session; invalid inputs raise argument errors.
    /// </summary>
    public static string? Hint(ZeroAnalysisFacts? analysis, Caissa.Core.Chess.GameSession session, bool specificMove)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (analysis is not { Status: ZeroAnalysisStatus.Completed } ||
            analysis.PositionVersion != session.Ply || !string.Equals(analysis.Fen, session.Fen, StringComparison.Ordinal) ||
            analysis.Candidates.Count == 0 || analysis.Candidates[0].PvUci.Count == 0 || session.IsOver) return null;
        var uci = analysis.Candidates[0].PvUci[0];
        if (uci.Length < 4 || !session.LegalUciMoves.Contains(uci, StringComparer.OrdinalIgnoreCase)) return null;
        var from = (uci[1] - '1') * 8 + uci[0] - 'a';
        if (from is < 0 or >= 64 || session.PieceAt(from) is not { } piece) return null;
        var name = char.ToUpperInvariant(piece.Symbol) switch
        {
            'P' => "pawn", 'N' => "knight", 'B' => "bishop", 'R' => "rook", 'Q' => "queen", 'K' => "king", _ => null,
        };
        if (name is null) return null;
        if (!specificMove) return $"Consider your {name} on {uci[..2]}. Would you like the specific move?";
        var move = new Caissa.Core.Chess.GameSession(session.Fen).ApplyUci(uci);
        return $"Consider {move.San}: {Caissa.Core.Chess.PlainLanguageMove.Describe(move.San)}.";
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
                    $"The knight on {verified.SubjectSquare} has legal captures on two targets: two enemy pieces. That does not guarantee winning either one.",
                (ZeroObservationKind.KnightForkGeometry, "knight-fork", ZeroTacticalClaim.Geometric) =>
                    $"The knight on {verified.SubjectSquare} attacks two targets: two enemy pieces. That alone does not prove either can be won.",
                (ZeroObservationKind.AbsolutePinGeometry, "pin", ZeroTacticalClaim.LegalThreat)
                    when verified.ReplyCoverage is { Exhaustive: true } =>
                    $"The piece on {verified.SubjectSquare} is pinned to its king. It cannot move off that line because the king would be exposed to check.",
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
