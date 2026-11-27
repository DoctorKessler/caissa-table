using Caissa.Core.Chess;

namespace Caissa.Core.Zero;

/// <summary>
/// One authoritative concept observation produced from a committed move. It is
/// evidence for a possible opportunity, not an opportunity and not a lesson.
/// </summary>
public sealed record ZeroConceptObservation(
    string ObservationId,
    string ConceptId,
    ZeroConceptObservationKind Kind,
    string GameId,
    string SessionId,
    int Ply,
    int BoardRevision,
    string Fen,
    string MoveUci,
    bool PlayerMove,
    string Summary,
    IReadOnlyList<string> EvidenceIds,
    ZeroTacticalVerification? Tactical = null);

/// <summary>
/// Deterministic concept detectors. They use the referee's accepted move and
/// legal-move lists; no detector infers the player's intention, awards mastery
/// or starts dialogue.
/// </summary>
public static class ZeroConceptObservationEngine
{
    /// <summary>
    /// A castling move is authoritative only when the referee reported the king
    /// moving two squares from its home square. Placement alone is not enough.
    /// </summary>
    public static ZeroConceptObservation? DetectCastling(
        string gameId,
        string sessionId,
        int ply,
        int boardRevision,
        string fen,
        MoveOutcome move,
        bool playerMove = true)
    {
        if (!move.IsCastle) return null;
        var evidence = $"castling:{sessionId}:{ply}:{move.Uci}";
        return new ZeroConceptObservation(
            $"concept-observation:castling:{sessionId}:{ply}:{move.Uci}",
            ZeroConceptCatalog.CastlingId,
            ZeroConceptObservationKind.CastlingPerformed,
            gameId,
            sessionId,
            ply,
            boardRevision,
            fen,
            move.Uci,
            PlayerMove: playerMove,
            $"The referee accepted castling {move.San}.",
            new[] { evidence });
    }

    /// <summary>
    /// A capture is hanging-piece evidence only when the bounded exchange on the
    /// pre-move position was favorable and every legal reply fitted the budget.
    /// An illegal capture or an unfavorable/truncated exchange returns null.
    /// </summary>
    public static ZeroConceptObservation? DetectHangingCapture(
        string gameId,
        string sessionId,
        int ply,
        int boardRevision,
        string preMoveFen,
        string postMoveFen,
        MoveOutcome move,
        IReadOnlyCollection<string> preMoveLegalMoves)
    {
        if (!move.IsCapture || move.Uci.Length < 4) return null;
        var verification = ZeroTacticalVerifier.VerifyCapture(
            preMoveFen,
            move.Uci[..2],
            move.Uci[2..4],
            preMoveLegalMoves);
        if (!verification.HasVerifiedMaterialGain) return null;
        var evidence = verification.VerificationId;
        return new ZeroConceptObservation(
            $"concept-observation:hanging:{sessionId}:{ply}:{move.Uci}",
            ZeroConceptCatalog.HangingPieceId,
            ZeroConceptObservationKind.HangingCapture,
            gameId,
            sessionId,
            ply,
            boardRevision,
            postMoveFen,
            move.Uci,
            PlayerMove: true,
            verification.Summary,
            new[] { evidence },
            verification);
    }

    /// <summary>
    /// A fork is reported only when the just-moved piece attacks two valuable
    /// targets and the complete bounded reply check did not neutralize it. Every
    /// fork remains a threat, not a proven material win.
    /// </summary>
    public static ZeroConceptObservation? DetectFork(
        string gameId,
        string sessionId,
        int ply,
        int boardRevision,
        string postMoveFen,
        MoveOutcome move,
        IReadOnlyCollection<string> legalReplies)
    {
        if (move.Uci.Length < 4) return null;
        var verification = ZeroTacticalVerifier.VerifyForkThreat(
            postMoveFen,
            move.Uci[2..4],
            legalReplies);
        if (verification.Claim != ZeroTacticalClaim.LegalThreat) return null;
        var evidence = verification.VerificationId;
        return new ZeroConceptObservation(
            $"concept-observation:fork:{sessionId}:{ply}:{move.Uci}",
            ZeroConceptCatalog.ForkId,
            ZeroConceptObservationKind.ForkCreated,
            gameId,
            sessionId,
            ply,
            boardRevision,
            postMoveFen,
            move.Uci,
            PlayerMove: true,
            verification.Summary,
            new[] { evidence },
            verification);
    }
}
