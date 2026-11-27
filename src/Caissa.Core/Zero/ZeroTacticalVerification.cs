using Caissa.Core.Chess;

namespace Caissa.Core.Zero;

/// <summary>
/// The strongest claim a tactical check actually established. Geometry alone is
/// never reported as a winning tactic, and an approximate exchange is never
/// reported as proof of tactical correctness.
/// </summary>
public enum ZeroTacticalClaim
{
    Invalid,
    Insufficient,
    Geometric,
    LegalThreat,
    FavorableExchange,
    NotEffective,
}

/// <summary>
/// Auditable result of one tactical verification. The record stores the board
/// identity, the evidence budget, the defensive-reply coverage and any bound
/// engine confirmation so neither a model nor an authored line can silently turn
/// a hypothesis into proof.
/// </summary>
public sealed record ZeroTacticalVerification(
    string VerificationId,
    string Fen,
    string SideToMove,
    string Pattern,
    ZeroTacticalClaim Claim,
    string Summary,
    IReadOnlyList<string> SupportingFacts,
    IReadOnlyList<string> Limitations,
    int? LocalNetPawns = null,
    int ReplyBudget = 0,
    bool Exhaustive = false,
    ZeroReplyCoverage? ReplyCoverage = null,
    ZeroTacticalEngineConfirmation? Engine = null,
    string? CandidateMove = null,
    string? SubjectSquare = null)
{
    public bool IsActionable =>
        Claim is ZeroTacticalClaim.LegalThreat or ZeroTacticalClaim.FavorableExchange;

    /// <summary>A legal tactical opportunity, not yet a material claim.</summary>
    public bool HasLegalTacticalOpportunity => Claim == ZeroTacticalClaim.LegalThreat;

    /// <summary>
    /// A favorable bounded exchange whose defensive replies were all enumerated
    /// within the budget. This is material evidence under the stated SEE and reply
    /// limitations; it is never a game-theoretic proof and never requires mate.
    /// </summary>
    public bool HasVerifiedMaterialGain =>
        Claim == ZeroTacticalClaim.FavorableExchange &&
        LocalNetPawns is > 0 &&
        ReplyCoverage is { Exhaustive: true };

    /// <summary>
    /// Only an exact engine search whose best move is this verification's
    /// candidate supports a claim. A score for a different move proves nothing.
    /// </summary>
    public bool HasEngineSupport =>
        CandidateMove is { } candidate &&
        Engine is { ConfirmsBestMove: true } engine &&
        string.Equals(engine.BestMove, candidate, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The exact engine search reports mate for the side that plays the candidate.
    /// A negative mate score means the candidate loses, so it never counts.
    /// </summary>
    public bool ReportsForcedMate =>
        Engine is
        {
            ConfirmsBestMove: true,
            ScoreKind: ZeroTacticalEngineScoreKind.Mate,
            MateIn: > 0,
        } &&
        HasEngineSupport;

    /// <summary>
    /// Attach a confirmation only when it belongs to this FEN and candidate move
    /// and, when supplied, the expected request and game generation. The search
    /// settings and score provenance stay on the confirmation record.
    /// </summary>
    public ZeroTacticalVerification WithEngine(
        ZeroTacticalEngineConfirmation? confirmation,
        int? expectedGeneration = null,
        string? expectedRequestId = null,
        ZeroEngineSearchSettings? expectedSettings = null) =>
        confirmation is not null &&
        string.Equals(Fen, confirmation.Fen, StringComparison.Ordinal) &&
        (CandidateMove is not { } candidate ||
            string.Equals(candidate, confirmation.BestMove, StringComparison.OrdinalIgnoreCase)) &&
        (expectedGeneration is not { } generation ||
            confirmation.Generation == generation) &&
        (expectedRequestId is not { } request ||
            string.Equals(request, confirmation.RequestId, StringComparison.Ordinal)) &&
        (expectedSettings is null || expectedSettings.Matches(confirmation))
            ? this with { Engine = confirmation }
            : this;
}

/// <summary>
/// Deterministic tactical verification over a FEN and the referee's legal-move
/// list. This is intentionally a local evidence gate, not a replacement for the
/// game's chess engine or a proof of strategic correctness.
///
/// <para>
/// Replies are enumerated through the referee up to a fixed budget. A truncated
/// enumeration is labelled as such, and a favorable local exchange is not the
/// same claim as "this tactic wins".
/// </para>
/// </summary>
public static class ZeroTacticalVerifier
{
    private const int MaxSeeDepth = 8;
    private const int ReplyBudgetLimit = 32;
    private static readonly int[] PieceValue = { 0, 1, 3, 3, 5, 9, 100 };

    /// <summary>Verify a claimed knight fork and enumerate its legal defences.</summary>
    public static ZeroTacticalVerification VerifyFork(
        string fen,
        string knightSquare,
        IReadOnlyCollection<string>? legalMoves)
    {
        var board = Board.TryParse(fen, out var error);
        if (board is null || !TrySquare(knightSquare, out var knight))
        {
            return Invalid(fen, "fork", error ?? $"invalid square '{knightSquare}'");
        }

        var piece = board.At(knight);
        if (piece is not ('n' or 'N') || board.IsWhite(piece.Value) != board.WhiteToMove)
        {
            return Invalid(fen, "fork", "the named knight is not the side to move");
        }

        var targets = KnightTargets(knight)
            .Select(square => (Square: square, Piece: board.At(square)))
            .Where(item => item.Piece is not null &&
                board.IsWhite(item.Piece.Value) != board.IsWhite(piece.Value) &&
                char.ToLowerInvariant(item.Piece.Value) != 'k')
            .ToArray();
        var legal = legalMoves ?? Array.Empty<string>();
        var legalTargets = targets
            .Where(target => legal.Contains(
                SquareName(knight) + SquareName(target.Square),
                StringComparer.OrdinalIgnoreCase))
            .ToArray();

        var facts = targets
            .Select(target =>
                $"{SquareName(target.Square)} holds {Describe(target.Piece!.Value)}")
            .ToArray();
        if (targets.Length < 2)
        {
            return new ZeroTacticalVerification(
                StableId(fen, "fork", knightSquare),
                fen,
                board.WhiteToMove ? "white" : "black",
                "knight-fork",
                ZeroTacticalClaim.Insufficient,
                "The knight does not attack two non-king targets in this position.",
                facts,
                new[] { "no-two-target-geometry" });
        }

        // Only the first legal capture is searched for defensive replies. The
        // other legal captures stay unanalysed, and both the summary and the
        // limitations say so.
        var firstCapture = legalTargets.Length == 0
            ? null
            : SquareName(knight) + SquareName(legalTargets[0].Square);
        var coverage = firstCapture is null
            ? null
            : EnumerateForkReplies(
                fen,
                firstCapture,
                legalTargets.Select(target => SquareName(target.Square)).ToArray(),
                ReplyBudgetLimit);

        var claim = legalTargets.Length >= 2
            ? ZeroTacticalClaim.LegalThreat
            : ZeroTacticalClaim.Geometric;
        var summary = legalTargets.Length >= 2 && firstCapture is { } analysed
            ? $"The knight has legal moves to {legalTargets.Length} attacked targets. " +
                DescribeForkCoverage(analysed, coverage) +
                " The material outcome is not proven."
            : "The knight attacks two targets geometrically, but not two legally " +
                "capturable targets; effectiveness is unverified.";
        var limitations = new List<string> { "bounded-local-check" };
        limitations.Add(coverage is { Exhaustive: true }
            ? "opponent-replies-enumerated-within-budget"
            : "opponent-replies-not-exhaustive");
        if (legalTargets.Length > 1)
        {
            limitations.Add("reply-coverage-first-legal-capture-only");
        }

        limitations.Add("material-outcome-not-proven");
        return new ZeroTacticalVerification(
            StableId(fen, "fork", knightSquare),
            fen,
            board.WhiteToMove ? "white" : "black",
            "knight-fork",
            claim,
            summary,
            facts
                .Concat(legalTargets.Select(target =>
                    $"legal knight move to {SquareName(target.Square)}"))
                .Concat(firstCapture is { } scoped && coverage is not null
                    ? new[] { $"reply coverage analysed only the first legal capture {scoped}" }
                    : Array.Empty<string>())
                .ToArray(),
            limitations,
            ReplyBudget: coverage?.Budget ?? 0,
            Exhaustive: coverage?.Exhaustive ?? false,
            ReplyCoverage: coverage,
            CandidateMove: firstCapture,
            SubjectSquare: SquareName(knight));
    }

    /// <summary>
    /// Verify a fork threat created by a piece that has just moved. The side to
    /// move must be the opponent. At least two valuable targets must be attacked;
    /// every legal opponent reply is enumerated, and the claim is LegalThreat only
    /// when no reply captures the forking piece and at least one target remains
    /// legally capturable afterwards. Material gain is still not proven.
    /// </summary>
    public static ZeroTacticalVerification VerifyForkThreat(
        string fen,
        string forkingSquare,
        IReadOnlyCollection<string>? legalMoves)
    {
        var board = Board.TryParse(fen, out var error);
        if (board is null || !TrySquare(forkingSquare, out var forking))
        {
            return Invalid(fen, "fork-threat", error ?? $"invalid square '{forkingSquare}'");
        }

        var piece = board.At(forking);
        if (piece is null || char.ToLowerInvariant(piece.Value) == 'k')
        {
            return Invalid(fen, "fork-threat", "the forking square does not hold a non-king piece");
        }

        var pieceWhite = board.IsWhite(piece.Value);
        if (board.WhiteToMove == pieceWhite)
        {
            return Invalid(fen, "fork-threat", "the forking piece is not the side that just moved");
        }

        var targets = Enumerable.Range(0, 64)
            .Where(square => board.At(square) is { } target &&
                board.IsWhite(target) != pieceWhite &&
                board.Attacks(forking, piece.Value, square) &&
                (char.ToLowerInvariant(target) == 'k' ||
                    PieceValue[PieceIndex(target)] >= 3))
            .ToArray();
        var facts = targets
            .Select(square => $"{SquareName(square)} holds {Describe(board.At(square)!.Value)}")
            .ToArray();
        if (targets.Length < 2)
        {
            return new ZeroTacticalVerification(
                StableId(fen, "fork-threat", forkingSquare),
                fen,
                board.WhiteToMove ? "white" : "black",
                "fork-threat",
                ZeroTacticalClaim.Insufficient,
                "The moved piece does not attack two valuable targets in this position.",
                facts,
                new[] { "no-two-target-geometry" });
        }

        var legal = legalMoves ?? Array.Empty<string>();
        if (legal.Count == 0)
        {
            return new ZeroTacticalVerification(
                StableId(fen, "fork-threat", forkingSquare),
                fen,
                board.WhiteToMove ? "white" : "black",
                "fork-threat",
                ZeroTacticalClaim.Geometric,
                "The piece attacks two valuable targets geometrically; no referee-legal " +
                    "reply list was supplied, so effectiveness is unverified.",
                facts,
                new[] { "no-legal-reply-list", "material-outcome-not-proven" });
        }

        var budget = ReplyBudgetLimit;
        var replies = legal.ToArray();
        var enumerated = Math.Min(replies.Length, budget);
        var targetCapturableAfterEveryReply = true;
        var forkingPieceCaptured = false;
        var minimumRemaining = int.MaxValue;
        for (var index = 0; index < enumerated; index++)
        {
            try
            {
                var session = new GameSession(fen);
                session.ApplyUci(replies[index]);
                if (replies[index].Length >= 4 &&
                    string.Equals(replies[index][2..4], forkingSquare, StringComparison.OrdinalIgnoreCase))
                {
                    forkingPieceCaptured = true;
                }

                var remaining = targets.Count(target => session.LegalUciMoves.Any(move =>
                    move.Length >= 4 &&
                    string.Equals(move[..2], forkingSquare, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(move[2..4], SquareName(target), StringComparison.OrdinalIgnoreCase)));
                minimumRemaining = Math.Min(minimumRemaining, remaining);
                if (remaining == 0) targetCapturableAfterEveryReply = false;
            }
            catch (Exception exception) when (
                exception is ArgumentException or InvalidOperationException)
            {
                targetCapturableAfterEveryReply = false;
                break;
            }
        }

        var exhaustive = replies.Length <= budget;
        var legalThreat = exhaustive &&
            !forkingPieceCaptured &&
            targetCapturableAfterEveryReply &&
            minimumRemaining > 0;
        var coverage = new ZeroReplyCoverage(
            replies.Length,
            enumerated,
            budget,
            exhaustive,
            "referee-legal-reply-enumeration-with-forking-piece-safety",
            exhaustive
                ? new[] { "local-reply-enumeration-only" }
                : new[] { $"reply-budget-{budget}", "defensive-replies-truncated" },
            TargetsCapturableAfterReply: minimumRemaining == int.MaxValue ? 0 : minimumRemaining);
        var summary = legalThreat
            ? $"The moved piece attacks {targets.Length} valuable targets. All " +
                $"{replies.Length} legal replies were enumerated; no reply captures the " +
                "forking piece, and at least one target remains legally capturable. " +
                "This is a legal fork threat, not proof of material gain."
            : $"The moved piece attacks {targets.Length} valuable targets geometrically, " +
                "but the fork is not established as effective: " +
                (forkingPieceCaptured
                    ? "a legal reply captures the forking piece."
                    : !exhaustive
                        ? "the defensive reply budget was truncated."
                        : "a legal reply removes every captured target.");
        return new ZeroTacticalVerification(
            StableId(fen, "fork-threat", forkingSquare),
            fen,
            board.WhiteToMove ? "white" : "black",
            "fork-threat",
            legalThreat ? ZeroTacticalClaim.LegalThreat : ZeroTacticalClaim.Geometric,
            summary,
            facts,
            new[]
            {
                "bounded-local-check",
                "fork-threat-not-material-proof",
                exhaustive
                    ? "opponent-replies-enumerated-within-budget"
                    : "opponent-replies-not-exhaustive",
            },
            ReplyBudget: budget,
            Exhaustive: exhaustive,
            ReplyCoverage: coverage);
    }

    /// <summary>
    /// Verify absolute-pin geometry against every legal move the referee allows
    /// the pinned piece. It never asserts that all opposing replies are illegal.
    /// </summary>
    public static ZeroTacticalVerification VerifyPin(
        string fen,
        string pinnedSquare,
        IReadOnlyCollection<string>? legalMoves)
    {
        var board = Board.TryParse(fen, out var error);
        if (board is null || !TrySquare(pinnedSquare, out var pinned))
        {
            return Invalid(fen, "pin", error ?? $"invalid square '{pinnedSquare}'");
        }

        var piece = board.At(pinned);
        if (piece is null || char.ToLowerInvariant(piece.Value) == 'k')
        {
            return Invalid(fen, "pin", "the named square does not hold a non-king piece");
        }

        var color = board.IsWhite(piece.Value);
        var king = board.FindKing(color);
        if (king is null)
        {
            return Invalid(fen, "pin", "the king is absent from the FEN");
        }

        var line = RayBetween(king.Value, pinned);
        if (line is null)
        {
            return new ZeroTacticalVerification(
                StableId(fen, "pin", pinnedSquare),
                fen,
                board.WhiteToMove ? "white" : "black",
                "pin",
                ZeroTacticalClaim.Insufficient,
                "The piece is not on a straight line with its king.",
                Array.Empty<string>(),
                new[] { "no-pin-geometry" });
        }

        var blockers = 0;
        foreach (var square in line)
        {
            if (square == pinned || square == king.Value) continue;
            if (board.At(square) is not null) blockers++;
        }

        var attacker = FirstPieceBeyond(king.Value, pinned, board);
        var isLineAttacker = attacker is { } beyond &&
            board.IsWhite(beyond.Piece) != color &&
            char.ToLowerInvariant(beyond.Piece) is 'r' or 'q' or 'b';
        var legal = legalMoves ?? Array.Empty<string>();
        var pinnedMoves = legal
            .Where(move => move.StartsWith(SquareName(pinned), StringComparison.OrdinalIgnoreCase))
            .ToArray();
        // An absent list is unknown evidence, not a complete empty reply set.
        var allStayOnLine = legalMoves is not null &&
            isLineAttacker &&
            blockers == 0 &&
            pinnedMoves.All(move => StaysOnLine(king.Value, pinned, move));
        var claim = allStayOnLine
            ? ZeroTacticalClaim.LegalThreat
            : ZeroTacticalClaim.Geometric;
        var coverage = new ZeroReplyCoverage(
            pinnedMoves.Length,
            pinnedMoves.Length,
            Math.Max(pinnedMoves.Length, 1),
            Exhaustive: true,
            "referee-legal-move-enumeration",
            new[] { "pinned-piece-only", "other-replies-not-enumerated" });
        return new ZeroTacticalVerification(
            StableId(fen, "pin", pinnedSquare),
            fen,
            board.WhiteToMove ? "white" : "black",
            "pin",
            claim,
            allStayOnLine
                ? "The piece is between its king and a line attacker and has no legal " +
                    "move off that line; the referee's complete legal list was checked."
                : "A piece blocks the line or the pinned piece can legally leave it, so " +
                    "absolute-pin geometry is not established.",
            new[] { $"king={SquareName(king.Value)}", $"pinned={SquareName(pinned)}" },
            new[]
            {
                "absolute-pin-requires-referee-legality",
                "other-replies-not-enumerated",
            },
            ReplyBudget: coverage.Budget,
            Exhaustive: true,
            ReplyCoverage: coverage,
            SubjectSquare: SquareName(pinned));
    }

    /// <summary>
    /// Verify a capture, count the legal recaptures and estimate the local
    /// material exchange with a bounded SEE approximation. The first capture must
    /// be in the referee's legal list.
    /// </summary>
    public static ZeroTacticalVerification VerifyCapture(
        string fen,
        string fromSquare,
        string toSquare,
        IReadOnlyCollection<string>? legalMoves,
        int depth = MaxSeeDepth)
    {
        var board = Board.TryParse(fen, out var error);
        if (board is null ||
            !TrySquare(fromSquare, out var from) ||
            !TrySquare(toSquare, out var to))
        {
            return Invalid(fen, "capture", error ?? "invalid capture squares");
        }

        var attacker = board.At(from);
        var target = board.At(to);
        if (attacker is null || target is null ||
            board.IsWhite(attacker.Value) == board.IsWhite(target.Value) ||
            board.IsWhite(attacker.Value) != board.WhiteToMove)
        {
            return Invalid(fen, "capture", "the capture is not a legal side-to-move capture");
        }

        var uci = SquareName(from) + SquareName(to);
        var legal = legalMoves ?? Array.Empty<string>();
        if (!legal.Any(move => move.StartsWith(uci, StringComparison.OrdinalIgnoreCase)))
        {
            return Invalid(fen, "capture", $"referee has no legal move {uci}");
        }

        var depthUsed = Math.Clamp(depth, 2, MaxSeeDepth);
        var net = See(board, to, depthUsed) - (int)(target.Value is 'k' or 'K' ? 100 : 0);
        var coverage = EnumerateAfter(fen, uci, SquareName(to), ReplyBudgetLimit);
        var approximate = new[]
        {
            $"bounded-see-depth-{depthUsed}",
            "no-xray-or-promotion-proof",
            "local-material-estimate-not-strategic-proof",
        };
        var claim = net > 0
            ? ZeroTacticalClaim.FavorableExchange
            : ZeroTacticalClaim.NotEffective;
        var summary = net > 0
            ? $"The bounded exchange on {SquareName(to)} is approximately +{net} pawns; " +
                "this is a local material estimate, not proof of a winning tactic. " +
                DescribeCoverage(coverage)
            : $"The bounded exchange on {SquareName(to)} is not favorable " +
                $"({net} pawns); no material win is claimed. " + DescribeCoverage(coverage);
        return new ZeroTacticalVerification(
            StableId(fen, "capture", uci),
            fen,
            board.WhiteToMove ? "white" : "black",
            "capture-exchange",
            claim,
            summary,
            new[] { $"referee-legal:{uci}", $"target={Describe(target.Value)}" },
            approximate,
            LocalNetPawns: net,
            ReplyBudget: coverage?.Budget ?? 0,
            Exhaustive: false,
            ReplyCoverage: coverage,
            CandidateMove: uci);
    }

    /// <summary>
    /// Enumerate the opponent's legal replies after a candidate move and count how
    /// many still leave one of the named targets legally capturable.
    /// </summary>
    private static ZeroReplyCoverage? EnumerateForkReplies(
        string fen,
        string capture,
        IReadOnlyList<string> targetSquares,
        int budget)
    {
        try
        {
            var session = new GameSession(fen);
            session.ApplyUci(capture);
            var replies = session.LegalUciMoves.ToArray();
            var enumerated = Math.Min(replies.Length, budget);
            var capturable = 0;
            for (var index = 0; index < enumerated; index++)
            {
                var line = new GameSession(fen);
                line.ApplyUci(capture);
                if (!line.LegalUciMoves.Contains(replies[index], StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                line.ApplyUci(replies[index]);
                if (line.LegalUciMoves.Any(move =>
                    move.Length >= 4 &&
                    targetSquares.Contains(move[2..4], StringComparer.OrdinalIgnoreCase)))
                {
                    capturable++;
                }
            }

            return new ZeroReplyCoverage(
                replies.Length,
                enumerated,
                budget,
                replies.Length <= budget,
                "referee-legal-reply-enumeration-with-follow-up-captures",
                CoverageLimitations(replies.Length, budget),
                TargetsCapturableAfterReply: capturable);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Enumerate the opponent's legal replies after a candidate move.</summary>
    private static ZeroReplyCoverage? EnumerateAfter(
        string fen,
        string moveUci,
        string targetSquare,
        int budget)
    {
        try
        {
            var session = new GameSession(fen);
            session.ApplyUci(moveUci);
            var replies = session.LegalUciMoves.ToArray();
            var enumerated = Math.Min(replies.Length, budget);
            var recaptures = replies
                .Take(enumerated)
                .Count(reply => reply.Length >= 4 &&
                    string.Equals(reply[2..4], targetSquare, StringComparison.OrdinalIgnoreCase));
            return new ZeroReplyCoverage(
                replies.Length,
                enumerated,
                budget,
                replies.Length <= budget,
                "referee-legal-reply-enumeration",
                CoverageLimitations(replies.Length, budget),
                RecaptureReplies: recaptures);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string[] CoverageLimitations(int legalReplies, int budget) =>
        legalReplies > budget
            ? new[] { $"reply-budget-{budget}", "defensive-replies-truncated" }
            : new[] { "local-reply-enumeration-only" };

    /// <summary>
    /// Fork reply coverage describes one candidate only: the first legal capture.
    /// Other legal captures were not searched and must not appear covered.
    /// </summary>
    private static string DescribeForkCoverage(string capture, ZeroReplyCoverage? coverage)
    {
        var scope = $"Reply coverage applies only to the first legal capture {capture};";
        if (coverage is null)
        {
            return $"{scope} no defensive reply was enumerated.";
        }

        if (!coverage.Exhaustive)
        {
            return $"{scope} only {coverage.EnumeratedReplies} of " +
                $"{coverage.LegalReplies} legal replies fitted the " +
                $"{coverage.Budget}-reply budget, so effectiveness is not established.";
        }

        return $"{scope} all {coverage.LegalReplies} legal replies were enumerated " +
            $"and {coverage.TargetsCapturableAfterReply ?? 0} leave a forked target " +
            "legally capturable.";
    }

    private static string DescribeCoverage(ZeroReplyCoverage? coverage)
    {
        if (coverage is null)
        {
            return "No defensive reply was enumerated.";
        }

        if (!coverage.Exhaustive)
        {
            return $"Only {coverage.EnumeratedReplies} of {coverage.LegalReplies} legal " +
                $"replies fitted the {coverage.Budget}-reply budget, so effectiveness is not established.";
        }

        if (coverage.TargetsCapturableAfterReply is { } capturable)
        {
            return $"All {coverage.LegalReplies} legal replies were enumerated; " +
                $"{capturable} leave a forked target legally capturable.";
        }

        return coverage.RecaptureReplies > 0
            ? $"All {coverage.LegalReplies} legal replies were enumerated; " +
                $"{coverage.RecaptureReplies} recapture on the arrival square."
            : $"All {coverage.LegalReplies} legal replies were enumerated; none recaptures on the arrival square.";
    }

    private static bool StaysOnLine(int king, int pinned, string move)
    {
        if (move.Length < 4 || !TrySquare(move[2..4], out var destination))
        {
            return false;
        }

        var pinnedFile = (pinned & 7) - (king & 7);
        var pinnedRank = (pinned >> 3) - (king >> 3);
        var moveFile = (destination & 7) - (king & 7);
        var moveRank = (destination >> 3) - (king >> 3);
        return pinnedFile * moveRank - pinnedRank * moveFile == 0;
    }

    private static (int Square, char Piece)? FirstPieceBeyond(
        int king,
        int pinned,
        Board board)
    {
        var dx = Math.Sign((pinned & 7) - (king & 7));
        var dy = Math.Sign((pinned >> 3) - (king >> 3));
        var file = (pinned & 7) + dx;
        var rank = (pinned >> 3) + dy;
        while (file is >= 0 and < 8 && rank is >= 0 and < 8)
        {
            var square = file + rank * 8;
            if (board.At(square) is { } piece) return (square, piece);
            file += dx;
            rank += dy;
        }

        return null;
    }

    /// <summary>
    /// Approximate SEE: choose the least valuable attacker each turn and recurse,
    /// stopping when no attacker remains. It deliberately does not claim x-ray,
    /// en passant or promotion coverage.
    /// </summary>
    private static int See(Board board, int target, int depth)
    {
        if (depth <= 0) return 0;
        var side = board.WhiteToMove;
        var attackers = board.AttackersTo(target, side)
            .OrderBy(square => board.At(square) is { } piece
                ? PieceValue[PieceIndex(piece)]
                : int.MaxValue)
            .ToArray();
        if (attackers.Length == 0 || board.At(attackers[0]) is not { } moving)
        {
            return 0;
        }

        var targetPiece = board.At(target);
        if (targetPiece is null) return 0;
        var gain = PieceValue[PieceIndex(targetPiece.Value)];
        var copy = board.Clone();
        copy.Set(target, moving);
        copy.Set(attackers[0], null);
        copy.WhiteToMove = !side;
        var reply = See(copy, target, depth - 1);
        return Math.Max(0, gain - reply);
    }

    private static int PieceIndex(char piece) => char.ToLowerInvariant(piece) switch
    {
        'p' => 1,
        'n' => 2,
        'b' => 3,
        'r' => 4,
        'q' => 5,
        'k' => 6,
        _ => 0,
    };

    private static IEnumerable<int> KnightTargets(int square)
    {
        var file = square & 7;
        var rank = square >> 3;
        var offsets = new[] { (1, 2), (2, 1), (-1, 2), (-2, 1), (1, -2), (2, -1), (-1, -2), (-2, -1) };
        foreach (var (dx, dy) in offsets)
        {
            var nextFile = file + dx;
            var nextRank = rank + dy;
            if (nextFile is >= 0 and < 8 && nextRank is >= 0 and < 8)
            {
                yield return nextFile + nextRank * 8;
            }
        }
    }

    private static IReadOnlyList<int>? RayBetween(int king, int piece)
    {
        var kingFile = king & 7;
        var kingRank = king >> 3;
        var pieceFile = piece & 7;
        var pieceRank = piece >> 3;
        var dx = Math.Sign(pieceFile - kingFile);
        var dy = Math.Sign(pieceRank - kingRank);
        if (!(dx == 0 || dy == 0) && Math.Abs(pieceFile - kingFile) != Math.Abs(pieceRank - kingRank))
        {
            return null;
        }

        var distance = Math.Max(Math.Abs(pieceFile - kingFile), Math.Abs(pieceRank - kingRank));
        if (distance == 0) return null;
        var squares = new List<int>();
        for (var step = 1; step <= distance; step++)
        {
            squares.Add(kingFile + dx * step + (kingRank + dy * step) * 8);
        }

        return squares;
    }

    private static ZeroTacticalVerification Invalid(string fen, string pattern, string summary) =>
        new(
            StableId(fen, pattern, summary),
            fen,
            "unknown",
            pattern,
            ZeroTacticalClaim.Invalid,
            summary,
            Array.Empty<string>(),
            new[] { "invalid-input" });

    private static string StableId(string fen, string pattern, string detail)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{fen}|{pattern}|{detail}"));
        return $"tactical-{Convert.ToHexString(hash)[..16].ToLowerInvariant()}";
    }

    private static bool TrySquare(string? name, out int square)
    {
        square = -1;
        if (name is not { Length: 2 } ||
            name[0] is < 'a' or > 'h' ||
            name[1] is < '1' or > '8')
        {
            return false;
        }

        square = name[0] - 'a' + (name[1] - '1') * 8;
        return true;
    }

    private static string SquareName(int square) =>
        $"{(char)('a' + (square & 7))}{(char)('1' + (square >> 3))}";

    private static string Describe(char piece)
    {
        var name = char.ToLowerInvariant(piece) switch
        {
            'p' => "pawn",
            'n' => "knight",
            'b' => "bishop",
            'r' => "rook",
            'q' => "queen",
            'k' => "king",
            _ => "piece",
        };
        return $"{(char.IsUpper(piece) ? "white" : "black")} {name}";
    }

    private sealed class Board
    {
        private readonly char[] _squares = new char[64];
        public bool WhiteToMove { get; set; }

        public static Board? TryParse(string fen, out string? error)
        {
            error = null;
            var parts = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                error = "FEN requires a board and side to move";
                return null;
            }

            var board = new Board();
            var ranks = parts[0].Split('/');
            if (ranks.Length != 8)
            {
                error = "FEN board must have eight ranks";
                return null;
            }

            for (var rank = 0; rank < 8; rank++)
            {
                var file = 0;
                foreach (var symbol in ranks[rank])
                {
                    if (char.IsDigit(symbol))
                    {
                        file += symbol - '0';
                        continue;
                    }

                    if (file >= 8 || "pnbrqkPNBRQK".IndexOf(symbol) < 0)
                    {
                        error = "FEN board contains an invalid piece or file";
                        return null;
                    }

                    board._squares[file + (7 - rank) * 8] = symbol;
                    file++;
                }

                if (file != 8)
                {
                    error = "FEN rank does not fill eight files";
                    return null;
                }
            }

            if (parts[1] is not ("w" or "b"))
            {
                error = "FEN side to move must be w or b";
                return null;
            }

            board.WhiteToMove = parts[1] == "w";
            return board;
        }

        public char? At(int square) =>
            square is >= 0 and < 64 && _squares[square] != '\0' ? _squares[square] : null;

        public void Set(int square, char? piece) =>
            _squares[square] = piece ?? '\0';

        public Board Clone()
        {
            var copy = new Board { WhiteToMove = WhiteToMove };
            Array.Copy(_squares, copy._squares, 64);
            return copy;
        }

        public bool IsWhite(char piece) => char.IsUpper(piece);

        public int? FindKing(bool white)
        {
            var wanted = white ? 'K' : 'k';
            for (var square = 0; square < 64; square++)
            {
                if (_squares[square] == wanted) return square;
            }

            return null;
        }

        public IEnumerable<int> AttackersTo(int target, bool white)
        {
            for (var square = 0; square < 64; square++)
            {
                var piece = _squares[square];
                if (piece == '\0' || IsWhite(piece) != white || square == target)
                {
                    continue;
                }

                if (Attacks(square, piece, target))
                {
                    yield return square;
                }
            }
        }

        public bool Attacks(int from, char piece, int target)
        {
            var dx = (target & 7) - (from & 7);
            var dy = (target >> 3) - (from >> 3);
            var adx = Math.Abs(dx);
            var ady = Math.Abs(dy);
            switch (char.ToLowerInvariant(piece))
            {
                case 'p':
                    return dx is -1 or 1 && dy == (IsWhite(piece) ? 1 : -1);
                case 'n':
                    return (adx == 1 && ady == 2) || (adx == 2 && ady == 1);
                case 'k':
                    return Math.Max(adx, ady) == 1;
                case 'b':
                    return adx == ady && adx > 0 && IsClear(from, target);
                case 'r':
                    return (dx == 0 || dy == 0) && Math.Max(adx, ady) > 0 && IsClear(from, target);
                case 'q':
                    return ((adx == ady && adx > 0) || ((dx == 0 || dy == 0) && Math.Max(adx, ady) > 0)) &&
                        IsClear(from, target);
                default:
                    return false;
            }
        }

        private bool IsClear(int from, int target)
        {
            var dx = Math.Sign((target & 7) - (from & 7));
            var dy = Math.Sign((target >> 3) - (from >> 3));
            var file = (from & 7) + dx;
            var rank = (from >> 3) + dy;
            while (file != (target & 7) || rank != (target >> 3))
            {
                if (_squares[file + rank * 8] != '\0') return false;
                file += dx;
                rank += dy;
            }

            return true;
        }
    }
}
