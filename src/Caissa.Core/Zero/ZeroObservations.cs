using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Caissa.Core.Chess;

namespace Caissa.Core.Zero;

/// <summary>
/// The stable kinds of deterministic chess observations. Geometric kinds are
/// intentionally separate from move-quality/effectiveness kinds.
/// </summary>
public enum ZeroObservationKind
{
    MaterialBalance,
    MaterialChange,
    PieceDevelopment,
    CentralControl,
    KingSafety,
    Castling,
    AttackedPieces,
    DefendedPieces,
    CapturablePieces,
    OpenFiles,
    SemiOpenFiles,
    IsolatedPawns,
    PassedPawns,
    KnightForkGeometry,
    AbsolutePinGeometry,
    DiscoveredAttackGeometry,
    ImmediateThreat,
    MoveQuality,
    Unsupported,
}

/// <summary>
/// What the detector actually established. <see cref="Geometric"/> means only
/// board geometry was checked; it is not a tactical success claim.
/// </summary>
public enum ZeroObservationStatus
{
    Verified,
    Geometric,
    Insufficient,
    Unsupported,
}

/// <summary>The side whose action or situation the observation describes.</summary>
public enum ZeroObservationActor
{
    Player,
    Opponent,
    Position,
}

/// <summary>
/// Skills that can be supported by observations. Dimensions without a reliable
/// detector remain <see cref="Unsupported"/> in assessment.
/// </summary>
public enum ZeroSkillDimension
{
    OpeningFundamentals,
    TacticalRecognition,
    ImmediateThreatAwareness,
    KingSafety,
    DefensiveDecisionMaking,
    AdvantagePreservation,
    PositionalUnderstanding,
    PieceCoordination,
    AdvantageConversion,
    EndgameTechnique,
    CalculationQuality,
    Adaptability,
}

/// <summary>How a verified opportunity was handled. Assisted is stored separately.</summary>
public enum ZeroOpportunityOutcome
{
    Successful,
    SuccessfulAlternative,
    Missed,
    Unsuccessful,
    Ambiguous,
    Insufficient,
}

/// <summary>
/// Engine provenance copied into an observation. Raw PVs and UCI internals are
/// deliberately absent.
/// </summary>
public sealed record ZeroObservationAnalysis(
    string Engine,
    int Depth,
    long Nodes,
    string Confidence,
    long PositionVersion,
    string Status,
    string? Fen = null);

/// <summary>
/// One deterministic, scoped chess observation. Current observations carry the
/// session and board revision that produced them; callers must reject a stale
/// observation before presenting it as a current opportunity.
/// </summary>
public sealed record ZeroObservation(
    string ObservationId,
    ZeroObservationKind Kind,
    string SessionId,
    int BoardRevision,
    string? MoveUci,
    ZeroObservationActor Actor,
    ChessSide Side,
    IReadOnlyList<string> SupportingFacts,
    string DetectionMethod,
    ZeroObservationAnalysis? Analysis,
    ZeroObservationStatus Status,
    IReadOnlyList<ZeroSkillDimension> SkillCategories,
    IReadOnlyList<string> EligibleReactionKeys,
    string Summary,
    IReadOnlyList<string> Limitations,
    string? UnderlyingKey = null,
    ZeroOpportunityOutcome? OpportunityOutcome = null,
    bool Assisted = false,
    string? MoveSan = null,
    int Ply = 0,
    ZeroAssistanceLevel AssistanceLevel = ZeroAssistanceLevel.None,
    string? MistakeCategory = null,
    ZeroTacticalVerification? Tactical = null)
{
    /// <summary>True only for the exact session and board revision given.</summary>
    public bool IsCurrentFor(string sessionId, int boardRevision) =>
        string.Equals(SessionId, sessionId, StringComparison.Ordinal) &&
        BoardRevision == boardRevision;
}

/// <summary>
/// The bounded input to the observation engine. FEN and legal moves come from
/// the referee; callers do not pass engine internals.
/// </summary>
public sealed record ZeroObservationInput(
    string SessionId,
    int BoardRevision,
    int Ply,
    string Fen,
    ChessSide PlayerSide,
    string? PreviousFen = null,
    string? LastMoveUci = null,
    string? MoveSan = null,
    IReadOnlyList<string>? LegalMoves = null,
    ZeroObservationActor Actor = ZeroObservationActor.Position,
    bool Assisted = false,
    bool? PlayerInCheck = null,
    ZeroAssistanceLevel AssistanceLevel = ZeroAssistanceLevel.None);

/// <summary>
/// Deterministic board observations over authoritative FEN/legal-move input.
/// It never calls an engine, reads the clock, or mutates the game.
/// </summary>
public static class ZeroObservationEngine
{
    private static readonly (int Dx, int Dy)[] KnightOffsets =
    {
        (1, 2), (2, 1), (2, -1), (1, -2),
        (-1, -2), (-2, -1), (-2, 1), (-1, 2),
    };

    private static readonly (int Dx, int Dy)[] KingOffsets =
    {
        (1, 0), (1, 1), (0, 1), (-1, 1),
        (-1, 0), (-1, -1), (0, -1), (1, -1),
    };

    private static readonly (int Dx, int Dy)[] SliderDirections =
    {
        (1, 0), (1, 1), (0, 1), (-1, 1),
        (-1, 0), (-1, -1), (0, -1), (1, -1),
    };

    /// <summary>
    /// Observe the supplied position. The result is stable for the same input and
    /// is ordered by observation id.
    /// </summary>
    /// <exception cref="ArgumentException">The FEN, session or revision is invalid.</exception>
    public static IReadOnlyList<ZeroObservation> Observe(ZeroObservationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input.SessionId))
        {
            throw new ArgumentException("session id is required", nameof(input));
        }

        if (input.BoardRevision < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(input), "board revision must be >= 0");
        }

        var board = BoardState.Parse(input.Fen);
        var observations = new List<ZeroObservation>();
        var playerWhite = input.PlayerSide == ChessSide.White;
        var playerSide = input.PlayerSide;

        AddMaterial(observations, input, board, playerWhite, playerSide);
        AddDevelopment(observations, input, board, playerWhite, playerSide);
        AddCentralControl(observations, input, board, playerWhite, playerSide);
        AddKingSafety(observations, input, board, playerWhite, playerSide);
        AddPieceContacts(observations, input, board, playerWhite, playerSide);
        AddPawnStructure(observations, input, board, playerWhite, playerSide);
        AddKnightForks(observations, input, board, playerWhite, playerSide);
        AddAbsolutePins(observations, input, board, playerWhite, playerSide);
        AddDiscoveredAttacks(observations, input, board, playerWhite, playerSide);
        AddImmediateThreats(observations, input, board, playerWhite, playerSide);

        return observations
            .OrderBy(observation => observation.ObservationId, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddMaterial(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var balance = board.MaterialBalance(playerWhite);
        var statement = balance == 0
            ? "Material is even."
            : $"The player is {(balance > 0 ? "ahead" : "behind")} by {Math.Abs(balance)} pawn(s).";
        results.Add(Observation(
            input,
            ZeroObservationKind.MaterialBalance,
            ZeroObservationActor.Position,
            playerSide,
            new[] { "position_material" },
            "material count from the current FEN",
            $"{statement} Values: P=1, N/B=3, R=5, Q=9; kings excluded.",
            new[] { ZeroSkillDimension.AdvantagePreservation },
            Array.Empty<string>(),
            "obs_material_balance_" + input.BoardRevision.ToString(CultureInfo.InvariantCulture)));

        if (string.IsNullOrWhiteSpace(input.PreviousFen))
        {
            return;
        }

        BoardState previous;
        try
        {
            previous = BoardState.Parse(input.PreviousFen);
        }
        catch (ArgumentException)
        {
            return;
        }

        var change = balance - previous.MaterialBalance(playerWhite);
        if (change == 0)
        {
            return;
        }

        results.Add(Observation(
            input,
            ZeroObservationKind.MaterialChange,
            input.Actor,
            playerSide,
            new[] { "position_material" },
            "material difference before and after the last accepted move",
            change > 0
                ? $"The player gained {change} pawn(s) of material on the last move."
                : $"The player lost {Math.Abs(change)} pawn(s) of material on the last move.",
            new[] { ZeroSkillDimension.AdvantagePreservation },
            new[] { change > 0 ? "move_quality.good" : "move_quality.inaccuracy" },
            $"obs_material_change_{input.BoardRevision}",
            underlyingKey: $"material_change_{input.BoardRevision}"));
    }

    private static void AddDevelopment(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var home = playerWhite
            ? new[] { 1, 6, 2, 5 }
            : new[] { 57, 62, 58, 61 };
        var homePieces = home.Count(square =>
            board.At(square) is 'N' or 'B' &&
            board.IsWhiteAt(square) == playerWhite);
        var developed = 4 - homePieces;
        if (developed == 0 && input.Ply > 8)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.PieceDevelopment,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_ply" },
                "home-square occupancy for knights and bishops",
                "The player has not developed a knight or bishop from its home square.",
                new[] { ZeroSkillDimension.OpeningFundamentals },
                Array.Empty<string>(),
                "obs_piece_development_" + input.BoardRevision));
            return;
        }

        if (developed > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.PieceDevelopment,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_ply" },
                "home-square occupancy for knights and bishops",
                $"{developed} minor piece(s) are off their home squares.",
                new[] { ZeroSkillDimension.OpeningFundamentals },
                Array.Empty<string>(),
                "obs_piece_development_" + input.BoardRevision));
        }
    }

    private static void AddCentralControl(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var center = new[] { 27, 28, 35, 36 };
        var controlled = center.Count(square =>
            board.Attackers(square, playerWhite).Count > 0 ||
            board.At(square) is not null && board.IsWhiteAt(square) == playerWhite);
        if (controlled == 0)
        {
            return;
        }

        results.Add(Observation(
            input,
            ZeroObservationKind.CentralControl,
            ZeroObservationActor.Position,
            playerSide,
            new[] { "position_ply", "position_legal_move_count" },
            "player attacks and occupancy on d4/e4/d5/e5",
            $"The player controls or occupies {controlled}/4 central squares.",
            new[] { ZeroSkillDimension.PositionalUnderstanding, ZeroSkillDimension.OpeningFundamentals },
            Array.Empty<string>(),
            "obs_central_control_" + input.BoardRevision));
    }

    private static void AddKingSafety(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var king = board.KingSquare(playerWhite);
        if (king < 0)
        {
            return;
        }

        var castled = board.HasCastled(playerWhite);
        // The referee's check flag is authoritative; the pseudo-legal map is only
        // a fallback for callers that do not have GameSession available.
        var inCheck = input.PlayerInCheck ??
            board.Attackers(king, !playerWhite).Count > 0;
        var summary = castled
            ? "The player's king has castled."
            : "The player's king has not castled.";
        if (inCheck)
        {
            summary += " It is currently in check.";
        }

        if (castled)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.Castling,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_check" },
                "king and rook home-square geometry",
                summary,
                new[] { ZeroSkillDimension.KingSafety },
                Array.Empty<string>(),
                "obs_castling_" + input.BoardRevision));
        }

        results.Add(Observation(
            input,
            ZeroObservationKind.KingSafety,
            ZeroObservationActor.Position,
            playerSide,
            new[] { "position_check" },
            "king attack map and castling geometry",
            summary,
            new[] { ZeroSkillDimension.KingSafety },
            Array.Empty<string>(),
            "obs_king_safety_" + input.BoardRevision));
    }

    private static void AddPieceContacts(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var attacked = new List<string>();
        var defended = new List<string>();
        foreach (var square in board.Pieces(playerWhite))
        {
            if (board.Attackers(square, !playerWhite).Count > 0)
            {
                attacked.Add(SquareName(square));
            }

            if (board.Attackers(square, playerWhite).Count > 0)
            {
                defended.Add(SquareName(square));
            }
        }

        if (attacked.Count > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.AttackedPieces,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_check", "position_material" },
                "opponent pseudo-legal attack map",
                $"{attacked.Count} player piece(s) are attacked: {string.Join(", ", attacked)}. " +
                "This is geometry, not a claim that any piece is hanging.",
                new[] { ZeroSkillDimension.ImmediateThreatAwareness, ZeroSkillDimension.DefensiveDecisionMaking },
                Array.Empty<string>(),
                "obs_attacked_pieces_" + input.BoardRevision));
        }

        if (defended.Count > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.DefendedPieces,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_legal_move_count" },
                "player pseudo-legal defence map",
                $"{defended.Count} player piece(s) are defended.",
                new[] { ZeroSkillDimension.DefensiveDecisionMaking },
                Array.Empty<string>(),
                "obs_defended_pieces_" + input.BoardRevision));
        }

        var captures = board.LegalCaptures(input.LegalMoves);
        if (captures.Count > 0)
        {
            var captureSide = board.WhiteToMove
                ? ChessSide.White
                : ChessSide.Black;
            var actor = captureSide == playerSide
                ? ZeroObservationActor.Player
                : ZeroObservationActor.Opponent;
            var firstCapture = captures[0];
            var tactical = ZeroTacticalVerifier.VerifyCapture(
                input.Fen,
                firstCapture.Uci[..2],
                firstCapture.Uci[2..4],
                input.LegalMoves);
            results.Add(Observation(
                input,
                ZeroObservationKind.CapturablePieces,
                actor,
                captureSide,
                new[] { "position_legal_move_count" },
                "legal UCI moves supplied by the referee, filtered to captures",
                $"{captures.Count} legal capture(s) are available to the side to move: " +
                string.Join(", ", captures.Select(capture => capture.San)),
                new[] { ZeroSkillDimension.TacticalRecognition, ZeroSkillDimension.ImmediateThreatAwareness },
                Array.Empty<string>(),
                "obs_capturable_pieces_" + input.BoardRevision,
                tactical: tactical.Claim == ZeroTacticalClaim.Invalid ? null : tactical));
        }
    }

    private static void AddPawnStructure(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var files = Enumerable.Range(0, 8).ToArray();
        var ownPawnFiles = files.Where(file => board.HasPawn(file, playerWhite)).ToHashSet();
        var enemyPawnFiles = files.Where(file => board.HasPawn(file, !playerWhite)).ToHashSet();
        var open = files.Where(file => !ownPawnFiles.Contains(file) && !enemyPawnFiles.Contains(file)).ToArray();
        var semi = files
            .Where(file => !ownPawnFiles.Contains(file) && enemyPawnFiles.Contains(file))
            .ToArray();
        if (open.Length > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.OpenFiles,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_ply" },
                "pawn occupancy by file",
                $"Open file(s): {string.Join(", ", open.Select(FileName))}.",
                new[] { ZeroSkillDimension.PositionalUnderstanding },
                Array.Empty<string>(),
                "obs_open_files_" + input.BoardRevision));
        }

        if (semi.Length > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.SemiOpenFiles,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_ply" },
                "own-pawn absence and enemy-pawn presence by file",
                $"Semi-open file(s) for the player: {string.Join(", ", semi.Select(FileName))}.",
                new[] { ZeroSkillDimension.PositionalUnderstanding },
                Array.Empty<string>(),
                "obs_semi_open_files_" + input.BoardRevision));
        }

        var isolated = board.Pawns(playerWhite)
            .Where(pawn => !HasFriendlyPawnOnAdjacentFile(board, pawn, playerWhite))
            .Select(pawn => SquareName(pawn.Square))
            .ToArray();
        if (isolated.Length > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.IsolatedPawns,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_ply" },
                "same-colour pawns on adjacent files",
                $"Isolated pawn(s): {string.Join(", ", isolated)}.",
                new[] { ZeroSkillDimension.PositionalUnderstanding },
                Array.Empty<string>(),
                "obs_isolated_pawns_" + input.BoardRevision));
        }

        var passed = board.Pawns(playerWhite)
            .Where(pawn => IsPassed(board, pawn, playerWhite))
            .Select(pawn => SquareName(pawn.Square))
            .ToArray();
        if (passed.Length > 0)
        {
            results.Add(Observation(
                input,
                ZeroObservationKind.PassedPawns,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_ply" },
                "enemy pawn occupancy on the pawn's file and adjacent files",
                $"Passed pawn(s): {string.Join(", ", passed)}.",
                new[] { ZeroSkillDimension.EndgameTechnique, ZeroSkillDimension.AdvantageConversion },
                Array.Empty<string>(),
                "obs_passed_pawns_" + input.BoardRevision));
        }
    }

    private static void AddKnightForks(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        foreach (var knight in board.Pieces(playerWhite).Where(square => board.At(square) == 'N'))
        {
            var targets = board.Attacks(knight, playerWhite)
                .Where(square => board.At(square) is { } piece &&
                    board.IsWhiteAt(square) != playerWhite &&
                    (piece == 'K' || PieceValue(piece) >= 3))
                .ToArray();
            if (targets.Length < 2)
            {
                continue;
            }

            var names = string.Join(", ", targets.Select(SquareName));
            var tactical = ZeroTacticalVerifier.VerifyFork(
                input.Fen,
                SquareName(knight),
                input.LegalMoves);
            results.Add(Observation(
                input,
                ZeroObservationKind.KnightForkGeometry,
                ZeroObservationActor.Position,
                playerSide,
                new[] { "position_legal_move_count" },
                "knight attack rays from the current FEN",
                $"Knight on {SquareName(knight)} geometrically attacks two or more valuable pieces: {names}.",
                new[] { ZeroSkillDimension.TacticalRecognition },
                Array.Empty<string>(),
                $"obs_knight_fork_{input.BoardRevision}_{SquareName(knight)}",
                underlyingKey: $"knight_fork_{SquareName(knight)}_{names}",
                limitations: new[]
                {
                    "Geometry only: this is not proof of a successful tactical fork or a winning capture.",
                },
                status: ZeroObservationStatus.Geometric,
                tactical: tactical.Claim == ZeroTacticalClaim.Invalid ? null : tactical));
        }
    }

    private static void AddAbsolutePins(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        var king = board.KingSquare(playerWhite);
        if (king < 0)
        {
            return;
        }

        foreach (var direction in SliderDirections)
        {
            var square = king;
            int? blocker = null;
            while (true)
            {
                square = Offset(square, direction.Dx, direction.Dy);
                if (square < 0)
                {
                    break;
                }

                if (board.At(square) is not { } piece)
                {
                    continue;
                }

                if (board.IsWhiteAt(square) == playerWhite)
                {
                    if (blocker is not null)
                    {
                        break;
                    }

                    blocker = square;
                    continue;
                }

                if (blocker is { } pinned &&
                    IsSliderForDiagonal(piece, direction.Dx != 0 && direction.Dy != 0))
                {
                    var tactical = ZeroTacticalVerifier.VerifyPin(
                        input.Fen,
                        SquareName(pinned),
                        input.LegalMoves);
                    results.Add(Observation(
                        input,
                        ZeroObservationKind.AbsolutePinGeometry,
                        ZeroObservationActor.Position,
                        playerSide,
                        new[] { "position_check" },
                        "king-to-slider ray with exactly one friendly blocker",
                        $"{SquareName(pinned)} is on an absolute line to the king from {SquareName(square)}.",
                        new[] { ZeroSkillDimension.TacticalRecognition, ZeroSkillDimension.DefensiveDecisionMaking },
                        Array.Empty<string>(),
                        $"obs_absolute_pin_{input.BoardRevision}_{SquareName(pinned)}",
                        underlyingKey: $"absolute_pin_{SquareName(pinned)}_{SquareName(square)}",
                        limitations: new[]
                        {
                            "Geometry only: relative pins and tactical consequences are not classified.",
                        },
                        status: ZeroObservationStatus.Geometric,
                        tactical: tactical.Claim == ZeroTacticalClaim.Invalid ? null : tactical));
                }

                break;
            }
        }
    }

    private static void AddDiscoveredAttacks(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        if (string.IsNullOrWhiteSpace(input.PreviousFen) ||
            string.IsNullOrWhiteSpace(input.LastMoveUci) ||
            input.LastMoveUci.Length < 4)
        {
            return;
        }

        BoardState previous;
        try
        {
            previous = BoardState.Parse(input.PreviousFen);
        }
        catch (ArgumentException)
        {
            return;
        }

        var movedFrom = ParseSquare(input.LastMoveUci[..2]);
        if (movedFrom < 0)
        {
            return;
        }

        foreach (var slider in board.Pieces(playerWhite).Where(square =>
            board.At(square) is 'B' or 'R' or 'Q' &&
            previous.At(square) == board.At(square)))
        {
            foreach (var target in board.Attacks(slider, playerWhite)
                .Where(square => board.At(square) is { } piece &&
                    board.IsWhiteAt(square) != playerWhite &&
                    piece != 'K'))
            {
                if (previous.At(target) is null ||
                    previous.IsWhiteAt(target) == playerWhite ||
                    previous.Attacks(slider, playerWhite).Contains(target) ||
                    !IsBetween(slider, target, movedFrom))
                {
                    continue;
                }

                results.Add(Observation(
                    input,
                    ZeroObservationKind.DiscoveredAttackGeometry,
                    ZeroObservationActor.Position,
                    playerSide,
                    new[] { "position_check" },
                    "vacated-square ray geometry before and after the last move",
                    $"The move from {SquareName(movedFrom)} opened a line from " +
                    $"{SquareName(slider)} to {SquareName(target)}.",
                    new[] { ZeroSkillDimension.TacticalRecognition },
                    Array.Empty<string>(),
                    $"obs_discovered_attack_{input.BoardRevision}_{SquareName(slider)}",
                    underlyingKey: $"discovered_{SquareName(slider)}_{SquareName(target)}",
                    limitations: new[]
                    {
                        "Geometry only: no capture, pin or tactical outcome is asserted.",
                    },
                    status: ZeroObservationStatus.Geometric));
            }
        }
    }

    private static bool IsBetween(int from, int to, int square)
    {
        var fromFile = from % 8;
        var fromRank = from / 8;
        var toFile = to % 8;
        var toRank = to / 8;
        var file = square % 8;
        var rank = square / 8;
        var dx = Math.Sign(toFile - fromFile);
        var dy = Math.Sign(toRank - fromRank);
        if (dx == 0 && dy == 0)
        {
            return false;
        }

        if (dx != 0 && dy != 0 && Math.Abs(toFile - fromFile) != Math.Abs(toRank - fromRank))
        {
            return false;
        }

        if (dx == 0 && file != fromFile)
        {
            return false;
        }

        if (dy == 0 && rank != fromRank)
        {
            return false;
        }

        if (dx != 0 && dy != 0 &&
            Math.Abs(file - fromFile) != Math.Abs(rank - fromRank))
        {
            return false;
        }

        return (file - fromFile) * dx + (rank - fromRank) * dy > 0 &&
            (toFile - file) * dx + (toRank - rank) * dy > 0;
    }

    private static int ParseSquare(string name)
    {
        if (name.Length != 2 ||
            name[0] is < 'a' or > 'h' ||
            name[1] is < '1' or > '8')
        {
            return -1;
        }

        return name[0] - 'a' + (name[1] - '1') * 8;
    }

    private static void AddImmediateThreats(
        List<ZeroObservation> results,
        ZeroObservationInput input,
        BoardState board,
        bool playerWhite,
        ChessSide playerSide)
    {
        if (board.WhiteToMove == playerWhite)
        {
            return;
        }

        var captures = board.LegalCaptures(input.LegalMoves);
        if (captures.Count == 0)
        {
            return;
        }

        var firstCapture = captures[0];
        var tactical = ZeroTacticalVerifier.VerifyCapture(
            input.Fen,
            firstCapture.Uci[..2],
            firstCapture.Uci[2..4],
            input.LegalMoves);
        results.Add(Observation(
            input,
            ZeroObservationKind.ImmediateThreat,
            ZeroObservationActor.Opponent,
            playerSide,
            new[] { "position_legal_move_count", "position_check" },
            "legal opponent captures supplied by the referee",
            $"The opponent has {captures.Count} legal capture(s) available.",
            new[] { ZeroSkillDimension.ImmediateThreatAwareness, ZeroSkillDimension.DefensiveDecisionMaking },
            Array.Empty<string>(),
            "obs_immediate_threats_" + input.BoardRevision,
            limitations: new[]
            {
                "A legal capture is a verified threat, not proof that it is favorable or winning.",
            },
            tactical: tactical.Claim == ZeroTacticalClaim.Invalid ? null : tactical));
    }

    private static ZeroObservation Observation(
        ZeroObservationInput input,
        ZeroObservationKind kind,
        ZeroObservationActor actor,
        ChessSide side,
        IReadOnlyList<string> facts,
        string method,
        string summary,
        IReadOnlyList<ZeroSkillDimension> skills,
        IReadOnlyList<string> reactions,
        string id,
        string? underlyingKey = null,
        IReadOnlyList<string>? limitations = null,
        ZeroOpportunityOutcome? outcome = null,
        ZeroObservationStatus status = ZeroObservationStatus.Verified,
        ZeroTacticalVerification? tactical = null)
    {
        return new ZeroObservation(
            id,
            kind,
            input.SessionId,
            input.BoardRevision,
            input.LastMoveUci,
            actor,
            side,
            facts,
            method,
            null,
            status,
            skills,
            reactions,
            summary,
            limitations is null
                ? tactical?.Limitations ?? Array.Empty<string>()
                : tactical is null
                    ? limitations
                    : limitations
                        .Concat(tactical.Limitations)
                        .Distinct(StringComparer.Ordinal)
                        .ToArray(),
            underlyingKey,
            outcome,
            input.Assisted,
            input.MoveSan,
            input.Ply,
            input.AssistanceLevel,
            Tactical: tactical);
    }

    private static bool HasFriendlyPawnOnAdjacentFile(
        BoardState board,
        PieceOnSquare pawn,
        bool white)
    {
        var file = pawn.Square % 8;
        return board.Pawns(white).Any(other =>
        {
            var otherFile = other.Square % 8;
            return Math.Abs(otherFile - file) == 1;
        });
    }

    private static bool IsPassed(BoardState board, PieceOnSquare pawn, bool white)
    {
        var file = pawn.Square % 8;
        var rank = pawn.Square / 8;
        foreach (var enemy in board.Pawns(!white))
        {
            var enemyFile = enemy.Square % 8;
            var enemyRank = enemy.Square / 8;
            if (Math.Abs(enemyFile - file) > 1)
            {
                continue;
            }

            if (white ? enemyRank > rank : enemyRank < rank)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSliderForDiagonal(char type, bool diagonal) =>
        type == 'Q' || (diagonal ? type == 'B' : type == 'R');

    private static int Offset(int square, int dx, int dy)
    {
        var file = square % 8 + dx;
        var rank = square / 8 + dy;
        return file is < 0 or > 7 || rank is < 0 or > 7
            ? -1
            : rank * 8 + file;
    }

    private static int PieceValue(char type) => type switch
    {
        'P' => 1,
        'N' => 3,
        'B' => 3,
        'R' => 5,
        'Q' => 9,
        _ => 0,
    };

    private static string SquareName(int square) =>
        $"{(char)('a' + square % 8)}{square / 8 + 1}";

    private static string FileName(int file) => ((char)('a' + file)).ToString();

    private readonly record struct PieceOnSquare(int Square, char Type, bool White);

    private sealed class BoardState
    {
        private readonly char?[] _pieces = new char?[64];
        private readonly bool[] _white = new bool[64];

        private BoardState()
        {
        }

        public bool WhiteToMove { get; private set; }

        public static BoardState Parse(string fen)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fen);
            var fields = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || fields[1] is not ("w" or "b"))
            {
                throw new ArgumentException("fen must contain a board and side to move", nameof(fen));
            }

            var board = new BoardState { WhiteToMove = fields[1] == "w" };
            for (var rank = 7; rank >= 0; rank--)
            {
                var file = 0;
                foreach (var symbol in fields[0].Split('/').ElementAtOrDefault(7 - rank) ?? string.Empty)
                {
                    if (symbol is >= '1' and <= '8')
                    {
                        file += symbol - '0';
                        continue;
                    }

                    if (file > 7)
                    {
                        break;
                    }

                    board._pieces[rank * 8 + file] = char.ToUpperInvariant(symbol);
                    board._white[rank * 8 + file] = char.IsUpper(symbol);
                    file++;
                }
            }

            return board;
        }

        public char? At(int square) => square is >= 0 and < 64 ? _pieces[square] : null;

        public bool IsWhiteAt(int square) => _white[square];

        public int KingSquare(bool white) => Pieces(white).FirstOrDefault(square => At(square) == 'K', -1);

        public bool HasCastled(bool white)
        {
            var king = KingSquare(white);
            return white
                ? king is 6 or 2
                : king is 62 or 58;
        }

        public IEnumerable<int> Pieces(bool white) =>
            Enumerable.Range(0, 64).Where(square =>
                _pieces[square] is not null && _white[square] == white);

        public IEnumerable<PieceOnSquare> Pawns(bool white) =>
            Pieces(white).Where(square => At(square) == 'P')
                .Select(square => new PieceOnSquare(square, 'P', white));

        public bool HasPawn(int file, bool white) =>
            Pawns(white).Any(pawn => pawn.Square % 8 == file);

        public IReadOnlyList<int> Attackers(int square, bool byWhite)
        {
            var result = new List<int>();
            foreach (var from in Pieces(byWhite))
            {
                if (Attacks(from, byWhite).Contains(square))
                {
                    result.Add(from);
                }
            }

            return result;
        }

        public IReadOnlyList<int> Attacks(int from, bool byWhite)
        {
            var type = At(from);
            if (type is null)
            {
                return Array.Empty<int>();
            }

            var result = new List<int>();
            if (type == 'P')
            {
                var dy = byWhite ? 1 : -1;
                AddIfOnBoard(result, from, -1, dy);
                AddIfOnBoard(result, from, 1, dy);
            }
            else if (type == 'N')
            {
                foreach (var (dx, dy) in KnightOffsets)
                {
                    AddIfOnBoard(result, from, dx, dy);
                }
            }
            else if (type == 'K')
            {
                foreach (var (dx, dy) in KingOffsets)
                {
                    AddIfOnBoard(result, from, dx, dy);
                }
            }
            else
            {
                foreach (var (dx, dy) in SliderDirections)
                {
                    if (dx != 0 && dy != 0 && type is not ('B' or 'Q'))
                    {
                        continue;
                    }

                    if (dx == 0 || dy == 0)
                    {
                        if (type is not ('R' or 'Q'))
                        {
                            continue;
                        }
                    }

                    var square = from;
                    while (true)
                    {
                        square = Offset(square, dx, dy);
                        if (square < 0)
                        {
                            break;
                        }

                        result.Add(square);
                        if (At(square) is not null)
                        {
                            break;
                        }
                    }
                }
            }

            return result;
        }

        public IReadOnlyList<(string San, string Uci)> LegalCaptures(
            IReadOnlyList<string>? legalMoves)
        {
            if (legalMoves is null)
            {
                return Array.Empty<(string, string)>();
            }

            var captures = new List<(string, string)>();
            foreach (var uci in legalMoves)
            {
                if (uci.Length < 4)
                {
                    continue;
                }

                var from = ParseSquare(uci[..2]);
                var to = ParseSquare(uci[2..4]);
                if (from < 0 || to < 0 || At(from) is null || At(to) is not { } target)
                {
                    continue;
                }

                if (target is 'K' || _white[from] == _white[to])
                {
                    continue;
                }

                captures.Add(($"{uci[..2]}x{uci[2..4]}", uci));
            }

            return captures;
        }

        public int MaterialBalance(bool white)
        {
            var total = 0;
            foreach (var square in Pieces(true))
            {
                total += PieceValue(At(square)!.Value);
            }

            foreach (var square in Pieces(false))
            {
                total -= PieceValue(At(square)!.Value);
            }

            return white ? total : -total;
        }

        private static int ParseSquare(string name)
        {
            if (name.Length != 2 ||
                name[0] is < 'a' or > 'h' ||
                name[1] is < '1' or > '8')
            {
                return -1;
            }

            return name[0] - 'a' + (name[1] - '1') * 8;
        }

        private static void AddIfOnBoard(List<int> result, int from, int dx, int dy)
        {
            var target = Offset(from, dx, dy);
            if (target >= 0)
            {
                result.Add(target);
            }
        }
    }
}
