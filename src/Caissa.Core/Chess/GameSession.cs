using Chess;

namespace Caissa.Core.Chess;

/// <summary>A piece as the UI needs it: an upper-case letter and a colour flag.</summary>
public readonly record struct BoardPiece(char Symbol, bool IsWhite);

/// <summary>One referee-accepted move, with the facts a character or a report may cite.</summary>
public sealed record MoveOutcome(
    string Uci,
    string San,
    bool IsCapture,
    string? CapturedPiece,
    bool IsCheck,
    bool IsMate,
    bool IsPromotion,
    int Ply,
    bool IsEnPassant = false,
    bool IsCastle = false);

/// <summary>Why the game ended and how it scores for one side.</summary>
public sealed record GameResult(
    bool IsOver,
    string Termination,
    string ResultText,
    double? PlayerScore,
    bool? PlayerWon);

/// <summary>
/// The sole writer of match state for the game. Wraps the MIT Gera.Chess referee,
/// which was validated by perft in <c>tests/Caissa.Core.Tests</c>.
/// </summary>
/// <remarks>
/// Squares are integers 0..63 with 0 = a1, 1 = b1, ... 7 = h1, 8 = a2. This is the
/// only geometry the UI and engine bridge use, so neither leaks <c>Chess.Position</c>.
/// The class is not thread-safe: call it from the Godot main thread only.
/// </remarks>
public sealed class GameSession
{
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private readonly ChessBoard _board;
    private readonly List<string> _history = new();
    private readonly List<MoveOutcome> _outcomes = new();
    private bool _headersAdded;

    /// <summary>Start a game from the initial position, or from <paramref name="fen"/>.</summary>
    /// <exception cref="Chess.FenException">The FEN is not a legal position.</exception>
    public GameSession(string? fen = null)
    {
        _board = fen is null
            ? new ChessBoard { AutoEndgameRules = AutoEndgameRules.All }
            : ChessBoard.LoadFromFen(fen, AutoEndgameRules.All);
        InitialFen = fen ?? StartFen;
    }

    /// <summary>The base position UCI <c>position ... moves ...</c> commands start from.</summary>
    public string InitialFen { get; }

    public string Fen => _board.ToFen();
    public bool WhiteToMove => IsWhite(_board.Turn);
    public bool IsOver => _board.IsEndGame;

    /// <summary>Every accepted move in UCI form, in order. This is the engine history.</summary>
    public IReadOnlyList<string> UciMoves => _history;

    /// <summary>Every accepted move with its referee facts, in order.</summary>
    public IReadOnlyList<MoveOutcome> MoveHistory => _outcomes;

    /// <summary>Every legal UCI move in the current position.</summary>
    public IReadOnlyList<string> LegalUciMoves =>
        _board.Moves().Select(ToUci).ToArray();

    /// <summary>Every legal move in the current position in SAN, for evidence checks.</summary>
    public IReadOnlyList<string> LegalSanMoves =>
        _board.Moves().Select(move => move.San ?? ToUci(move)).ToArray();

    public int Ply => _history.Count;

    /// <summary>The piece on <paramref name="square"/>, or null when the square is empty.</summary>
    public BoardPiece? PieceAt(int square)
    {
        var piece = _board[ToPosition(square)];
        return piece is null ? null : new BoardPiece(piece.Type.AsChar, IsWhite(piece.Color));
    }

    /// <summary>Distinct destination squares for the piece on <paramref name="square"/>.</summary>
    public IReadOnlyList<int> LegalTargetsFrom(int square)
    {
        var from = ToPosition(square);
        var piece = _board[from];
        if (piece is null || !SameColor(piece.Color, _board.Turn))
        {
            return Array.Empty<int>();
        }

        return _board.Moves(from, generateSan: false)
            .Select(move => ToSquare(move.NewPosition))
            .Distinct()
            .ToArray();
    }

    /// <summary>
    /// Preview legal destinations for either side on the current board without
    /// changing the game. For the side not to move, this is a hypothetical turn:
    /// the existing en-passant opportunity is cleared because it would expire.
    /// Returns an empty list for an empty square. Invalid squares throw.
    /// </summary>
    public IReadOnlyList<int> PreviewTargetsFrom(int square)
    {
        var piece = PieceAt(square);
        if (piece is null) return Array.Empty<int>();
        if (piece.Value.IsWhite == WhiteToMove) return LegalTargetsFrom(square);
        var fields = Fen.Split(' ');
        fields[1] = piece.Value.IsWhite ? "w" : "b";
        fields[3] = "-";
        // The hypothetical position can leave the other king already in check.
        // The referee assumes a legal turn order and may otherwise include a
        // capture of that king, which chess never permits.
        return new GameSession(string.Join(' ', fields)).LegalTargetsFrom(square)
            .Where(target => char.ToUpperInvariant(PieceAt(target)?.Symbol ?? '\0') != 'K')
            .ToArray();
    }

    /// <summary>
    /// Play a move from one square to another for the side to move. Promotions default
    /// to a queen; pass <paramref name="promotion"/> ('q','r','b','n') to choose another.
    /// Returns null when the referee has no such legal move.
    /// </summary>
    public MoveOutcome? TryMove(int fromSquare, int toSquare, char? promotion = null)
    {
        var from = ToPosition(fromSquare);
        var to = ToPosition(toSquare);
        Move? chosen = null;

        foreach (var move in _board.Moves(from))
        {
            if (!move.NewPosition.Equals(to))
            {
                continue;
            }

            if (move.IsPromotion)
            {
                var wanted = char.ToLowerInvariant(promotion ?? 'q');
                if (char.ToLowerInvariant(move.Promotion?.Type.AsChar ?? 'q') != wanted)
                {
                    continue;
                }
            }

            chosen = move;
            break;
        }

        return chosen is null ? null : Apply(chosen);
    }

    /// <summary>
    /// Apply a UCI move such as <c>e2e4</c> or <c>e7e8q</c>. Throws when the move is
    /// illegal, which is what protects the game from a misbehaving engine.
    /// </summary>
    /// <exception cref="ArgumentException">The string is not a UCI move.</exception>
    /// <exception cref="InvalidOperationException">The move is not legal in this position.</exception>
    public MoveOutcome ApplyUci(string uci)
    {
        if (uci.Length is < 4 or > 5)
        {
            throw new ArgumentException($"'{uci}' is not a UCI move", nameof(uci));
        }

        var from = ParseSquare(uci[..2]);
        var to = ParseSquare(uci[2..4]);
        var promotion = uci.Length == 5 ? uci[4] : (char?)null;
        return TryMove(from, to, promotion)
            ?? throw new InvalidOperationException($"engine move '{uci}' is not legal in {Fen}");
    }

    /// <summary>True when the given side's king is currently attacked.</summary>
    public bool InCheck(bool white) => white ? _board.WhiteKingChecked : _board.BlackKingChecked;

    /// <summary>
    /// Material from <paramref name="white"/>'s point of view, in pawns (P=1, N/B=3,
    /// R=5, Q=9). Positive means that side is ahead. Kings are ignored.
    /// </summary>
    public int MaterialBalance(bool white)
    {
        var score = 0;
        for (var square = 0; square < 64; square++)
        {
            var piece = PieceAt(square);
            if (piece is null)
            {
                continue;
            }

            var value = piece.Value.Symbol switch
            {
                'P' => 1,
                'N' => 3,
                'B' => 3,
                'R' => 5,
                'Q' => 9,
                _ => 0,
            };
            score += piece.Value.IsWhite == white ? value : -value;
        }

        return score;
    }

    /// <summary>Resign on behalf of <paramref name="white"/> or black.</summary>
    public void Resign(bool white) => _board.Resign(white ? PieceColor.White : PieceColor.Black);

    /// <summary>Agree a draw.</summary>
    public void DeclareDraw() => _board.Draw();

    /// <summary>
    /// The current result. <paramref name="playerIsWhite"/> decides the score and the
    /// won/lost flag; it never changes the truth of the position.
    /// </summary>
    public GameResult Result(bool playerIsWhite)
    {
        if (!_board.IsEndGame)
        {
            return new GameResult(false, "unfinished", "*", null, null);
        }

        var end = _board.EndGame;
        if (end is null)
        {
            return new GameResult(true, "unknown", "*", null, null);
        }

        var termination = end.EndgameType switch
        {
            EndgameType.Checkmate => "checkmate",
            EndgameType.Resigned => "resignation",
            EndgameType.Timeout => "timeout",
            EndgameType.Stalemate => "stalemate",
            EndgameType.InsufficientMaterial => "insufficient-material",
            EndgameType.FiftyMoveRule => "fifty-move",
            EndgameType.Repetition => "threefold-repetition",
            EndgameType.DrawDeclared => "agreement",
            _ => "unknown",
        };

        var draw = end.EndgameType is EndgameType.Stalemate
            or EndgameType.InsufficientMaterial
            or EndgameType.FiftyMoveRule
            or EndgameType.Repetition
            or EndgameType.DrawDeclared;

        if (draw)
        {
            return new GameResult(true, termination, "1/2-1/2", 0.5, null);
        }

        // A non-draw end always names a winner; default to Black only if the
        // referee ever reports an unnamed side, rather than throwing at the table.
        var whiteWon = end.WonSide is { } winner && IsWhite(winner);
        var won = whiteWon == playerIsWhite;
        return new GameResult(
            true,
            termination,
            whiteWon ? "1-0" : "0-1",
            won ? 1.0 : 0.0,
            won);
    }

    /// <summary>
    /// A PGN of the played moves with stable headers. Call after the last move; the
    /// resulting bytes are what the rating ledger hashes, so do not reformat it later.
    /// </summary>
    public string ToPgn(string white, string black)
    {
        if (!_headersAdded)
        {
            _board.RemoveHeader("Result");
            _board.AddHeader("Event", "A Piece Between Worlds");
            _board.AddHeader("Site", "local");
            _board.AddHeader("Date", DateTime.UtcNow.ToString("yyyy.MM.dd"));
            _board.AddHeader("Round", "-");
            _board.AddHeader("White", white);
            _board.AddHeader("Black", black);
            _board.AddHeader("Result", Result(true).ResultText);
            _headersAdded = true;
        }

        return _board.ToPgn();
    }

    /// <summary>
    /// Count leaf nodes to <paramref name="depth"/> from the current position. Used by
    /// the perft tests that validate the referee; not used during play.
    /// </summary>
    public long Perft(int depth)
    {
        if (depth == 0)
        {
            return 1;
        }

        long nodes = 0;
        foreach (var move in _board.Moves())
        {
            _board.Move(move);
            nodes += Perft(depth - 1);
            _board.Cancel();
        }

        return nodes;
    }

    private MoveOutcome Apply(Move move)
    {
        var uci = ToUci(move);
        var enPassantTarget = EnPassantTarget(Fen);
        var moving = _board[move.OriginalPosition];
        var isCastle = moving is { } piece &&
            char.ToLowerInvariant(piece.Type.AsChar) == 'k' &&
            Math.Abs(move.OriginalPosition.X - move.NewPosition.X) == 2;
        if (!_board.IsValidMove(move) || !_board.Move(move))
        {
            throw new InvalidOperationException($"referee rejected {uci} in {Fen}");
        }

        var isEnPassant = move.CapturedPiece is not null &&
            uci.Length >= 4 &&
            uci[0] != uci[2] &&
            string.Equals(uci[2..4], enPassantTarget, StringComparison.Ordinal);
        var outcome = new MoveOutcome(
            uci,
            move.San ?? uci,
            move.CapturedPiece is not null,
            move.CapturedPiece?.Type.Name,
            move.IsCheck,
            move.IsMate,
            move.IsPromotion,
            _history.Count + 1,
            isEnPassant,
            isCastle);
        _history.Add(uci);
        _outcomes.Add(outcome);
        return outcome;
    }

    private static string? EnPassantTarget(string fen)
    {
        var parts = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4 && parts[3] != "-" ? parts[3] : null;
    }

    private static string ToUci(Move move)
    {
        var text = move.OriginalPosition.ToString() + move.NewPosition.ToString();
        return move.IsPromotion && move.Promotion is not null
            ? text + char.ToLowerInvariant(move.Promotion.Type.AsChar)
            : text;
    }

    private static int ParseSquare(string name)
    {
        if (name.Length != 2 || name[0] is < 'a' or > 'h' || name[1] is < '1' or > '8')
        {
            throw new ArgumentException($"'{name}' is not a square name like e4", nameof(name));
        }

        return name[0] - 'a' + ((name[1] - '1') * 8);
    }

    private static Position ToPosition(int square)
    {
        if (square is < 0 or > 63)
        {
            throw new ArgumentOutOfRangeException(nameof(square), square, "square must be 0..63");
        }

        return new Position((short)(square % 8), (short)(square / 8));
    }

    private static int ToSquare(Position position) => position.X + (position.Y * 8);

    private static bool IsWhite(PieceColor color) => color.Name == "White";

    private static bool SameColor(PieceColor left, PieceColor right) => left.Name == right.Name;
}
