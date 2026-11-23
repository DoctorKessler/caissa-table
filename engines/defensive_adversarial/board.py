"""A compact, standard-library-only chess board.

No python-chess, no third-party tables: the contest reads only its own bytes.
Squares are 0..63 with 0 = a1 and 63 = h8. Pieces are 1..6 for white and
9..14 for black, so ``piece & 7`` is the type and ``piece >> 3`` the colour.

The board is validated against python-chess in the lab (perft and legal-move
set differential tests); it does not import it.
"""

from __future__ import annotations

import random

WHITE = 0
BLACK = 1
EMPTY = 0
PAWN, KNIGHT, BISHOP, ROOK, QUEEN, KING = 1, 2, 3, 4, 5, 6

START_FEN = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1"

_PIECE_OF = {"p": PAWN, "n": KNIGHT, "b": BISHOP, "r": ROOK, "q": QUEEN, "k": KING}
_CHAR_OF = {PAWN: "p", KNIGHT: "n", BISHOP: "b", ROOK: "r", QUEEN: "q", KING: "k"}

# Move flags
NORMAL, DOUBLE, EP, CASTLE, PROMO = 0, 1, 2, 3, 4

FILES = [i & 7 for i in range(64)]
RANKS = [i >> 3 for i in range(64)]
SQUARE_NAMES = [f + str(r + 1) for r in range(8) for f in "abcdefgh"]
SQUARE_INDEX = {name: i for i, name in enumerate(SQUARE_NAMES)}


def piece(kind: int, colour: int) -> int:
    return kind | (colour << 3)


def kind_of(pc: int) -> int:
    return pc & 7


def colour_of(pc: int) -> int:
    return pc >> 3


def make_move(src: int, dst: int, promotion: int = 0, flag: int = NORMAL) -> int:
    return src | (dst << 6) | (promotion << 12) | (flag << 16)


def move_src(m: int) -> int:
    return m & 63


def move_dst(m: int) -> int:
    return (m >> 6) & 63


def move_promotion(m: int) -> int:
    return (m >> 12) & 15


def move_flag(m: int) -> int:
    return (m >> 16) & 15


def move_uci(m: int) -> str:
    text = SQUARE_NAMES[move_src(m)] + SQUARE_NAMES[move_dst(m)]
    promotion = move_promotion(m)
    if promotion:
        text += _CHAR_OF[promotion]
    return text


# --------------------------------------------------------------------- tables
def _build_knight_targets() -> list[list[int]]:
    out = []
    for sq in range(64):
        targets = []
        f, r = FILES[sq], RANKS[sq]
        for df, dr in ((1, 2), (2, 1), (2, -1), (1, -2), (-1, -2), (-2, -1), (-2, 1), (-1, 2)):
            nf, nr = f + df, r + dr
            if 0 <= nf < 8 and 0 <= nr < 8:
                targets.append(nr * 8 + nf)
        out.append(targets)
    return out


def _build_king_targets() -> list[list[int]]:
    out = []
    for sq in range(64):
        targets = []
        f, r = FILES[sq], RANKS[sq]
        for df in (-1, 0, 1):
            for dr in (-1, 0, 1):
                if df == 0 and dr == 0:
                    continue
                nf, nr = f + df, r + dr
                if 0 <= nf < 8 and 0 <= nr < 8:
                    targets.append(nr * 8 + nf)
        out.append(targets)
    return out


def _build_rays(directions: tuple[tuple[int, int], ...]) -> list[list[list[int]]]:
    out = []
    for sq in range(64):
        rays = []
        f, r = FILES[sq], RANKS[sq]
        for df, dr in directions:
            ray = []
            nf, nr = f + df, r + dr
            while 0 <= nf < 8 and 0 <= nr < 8:
                ray.append(nr * 8 + nf)
                nf += df
                nr += dr
            if ray:
                rays.append(ray)
        out.append(rays)
    return out


KNIGHT_TARGETS = _build_knight_targets()
KING_TARGETS = _build_king_targets()
ROOK_RAYS = _build_rays(((1, 0), (-1, 0), (0, 1), (0, -1)))
BISHOP_RAYS = _build_rays(((1, 1), (1, -1), (-1, 1), (-1, -1)))

#: Castling rights lost when a square is the origin or destination of a move.
CASTLE_LOSS = [0] * 64
CASTLE_LOSS[4] = 3  # white king
CASTLE_LOSS[60] = 12  # black king
CASTLE_LOSS[0] = 2  # a1 rook -> white queenside
CASTLE_LOSS[7] = 1  # h1 rook -> white kingside
CASTLE_LOSS[56] = 8  # a8 rook -> black queenside
CASTLE_LOSS[63] = 4  # h8 rook -> black kingside

WK, WQ, BK, BQ = 1, 2, 4, 8

# --------------------------------------------------------------------- zobrist
# Random.Random with a fixed seed is stable across CPython releases and does
# not depend on PYTHONHASHSEED, so a replay in a fresh process matches.
_RNG = random.Random(0x7A11C0DE)
ZPIECE = [[_RNG.getrandbits(64) for _ in range(64)] for _ in range(16)]
ZSIDE = _RNG.getrandbits(64)
ZCASTLE = [_RNG.getrandbits(64) for _ in range(16)]
ZEP = [_RNG.getrandbits(64) for _ in range(8)]


class Board:
    """Mutable position with an undo stack and an incremental Zobrist hash."""

    __slots__ = ("sq", "turn", "castling", "ep", "halfmove", "fullmove", "hash", "hist", "stack")

    def __init__(self, fen: str = START_FEN) -> None:
        self.sq = [EMPTY] * 64
        self.turn = WHITE
        self.castling = 0
        self.ep = -1
        self.halfmove = 0
        self.fullmove = 1
        self.stack: list[tuple[int, int, int, int, int, int, int]] = []
        fields = fen.split()
        if len(fields) < 4:
            raise ValueError(f"bad FEN: {fen!r}")
        rows = fields[0].split("/")
        if len(rows) != 8:
            raise ValueError(f"bad FEN board: {fields[0]!r}")
        for row_index, row in enumerate(rows):
            rank = 7 - row_index
            file = 0
            for ch in row:
                if ch.isdigit():
                    file += int(ch)
                elif ch.lower() in _PIECE_OF:
                    colour = WHITE if ch.isupper() else BLACK
                    self.sq[rank * 8 + file] = piece(_PIECE_OF[ch.lower()], colour)
                    file += 1
                else:
                    raise ValueError(f"bad FEN piece {ch!r}")
            if file != 8:
                raise ValueError(f"bad FEN rank {row!r}")
        self.turn = WHITE if fields[1] == "w" else BLACK
        self.castling = 0
        if "K" in fields[2]:
            self.castling |= WK
        if "Q" in fields[2]:
            self.castling |= WQ
        if "k" in fields[2]:
            self.castling |= BK
        if "q" in fields[2]:
            self.castling |= BQ
        self.ep = SQUARE_INDEX[fields[3]] if fields[3] != "-" else -1
        self.halfmove = int(fields[4]) if len(fields) > 4 else 0
        self.fullmove = int(fields[5]) if len(fields) > 5 else 1
        self.hash = self._recompute()
        self.hist = [self.hash]

    # ------------------------------------------------------------------ basics
    def _recompute(self) -> int:
        h = 0
        for sq, pc in enumerate(self.sq):
            if pc:
                h ^= ZPIECE[pc][sq]
        h ^= ZCASTLE[self.castling]
        if self.ep >= 0:
            h ^= ZEP[FILES[self.ep]]
        if self.turn == BLACK:
            h ^= ZSIDE
        return h

    def copy(self) -> "Board":
        out = Board.__new__(Board)
        out.sq = list(self.sq)
        out.turn = self.turn
        out.castling = self.castling
        out.ep = self.ep
        out.halfmove = self.halfmove
        out.fullmove = self.fullmove
        out.hash = self.hash
        out.hist = list(self.hist)
        out.stack = list(self.stack)
        return out

    def king_square(self, colour: int) -> int:
        target = piece(KING, colour)
        for sq in range(64):
            if self.sq[sq] == target:
                return sq
        return -1

    def legal_en_passant(self) -> bool:
        """Is there an en-passant capture that is actually legal right now?

        FEN writes '-' when there is none, exactly as python-chess and the
        kit's env do (``const ep = this.legalEnPassant() ? ... : "-"``).
        """
        if self.ep < 0:
            return False
        side = self.turn
        ep = self.ep
        file = FILES[ep]
        rank = RANKS[ep] + (-1 if side == WHITE else 1)
        if not 0 <= rank < 8:
            return False
        for df in (-1, 1):
            nf = file + df
            if not 0 <= nf < 8:
                continue
            src = rank * 8 + nf
            if self.sq[src] != piece(PAWN, side):
                continue
            self.make(make_move(src, ep, 0, EP))
            legal = not self.in_check(side)
            self.undo()
            if legal:
                return True
        return False

    def fen(self) -> str:
        rows = []
        for rank in range(7, -1, -1):
            row = ""
            empty = 0
            for file in range(8):
                pc = self.sq[rank * 8 + file]
                if pc == EMPTY:
                    empty += 1
                    continue
                if empty:
                    row += str(empty)
                    empty = 0
                ch = _CHAR_OF[kind_of(pc)]
                row += ch.upper() if colour_of(pc) == WHITE else ch
            if empty:
                row += str(empty)
            rows.append(row)
        rights = ""
        if self.castling & WK:
            rights += "K"
        if self.castling & WQ:
            rights += "Q"
        if self.castling & BK:
            rights += "k"
        if self.castling & BQ:
            rights += "q"
        ep = SQUARE_NAMES[self.ep] if self.legal_en_passant() else "-"
        return f"{'/'.join(rows)} {'w' if self.turn == WHITE else 'b'} {rights or '-'} {ep} {self.halfmove} {self.fullmove}"

    def piece_at(self, name: str) -> int:
        return self.sq[SQUARE_INDEX[name]]

    # ------------------------------------------------------------------ attack
    def is_attacked(self, square: int, by_colour: int) -> bool:
        """Is ``square`` attacked by any piece of ``by_colour``?"""
        board = self.sq
        file = FILES[square]
        # Pawns
        if by_colour == WHITE:
            if file > 0:
                s = square - 9
                if s >= 0 and board[s] == piece(PAWN, WHITE):
                    return True
            if file < 7:
                s = square - 7
                if s >= 0 and board[s] == piece(PAWN, WHITE):
                    return True
        else:
            if file > 0:
                s = square + 7
                if s < 64 and board[s] == piece(PAWN, BLACK):
                    return True
            if file < 7:
                s = square + 9
                if s < 64 and board[s] == piece(PAWN, BLACK):
                    return True
        # Knights
        knight = piece(KNIGHT, by_colour)
        for s in KNIGHT_TARGETS[square]:
            if board[s] == knight:
                return True
        # King
        king = piece(KING, by_colour)
        for s in KING_TARGETS[square]:
            if board[s] == king:
                return True
        # Sliders
        rook = piece(ROOK, by_colour)
        queen = piece(QUEEN, by_colour)
        bishop = piece(BISHOP, by_colour)
        for ray in ROOK_RAYS[square]:
            for s in ray:
                pc = board[s]
                if pc:
                    if pc == rook or pc == queen:
                        return True
                    break
        for ray in BISHOP_RAYS[square]:
            for s in ray:
                pc = board[s]
                if pc:
                    if pc == bishop or pc == queen:
                        return True
                    break
        return False

    def in_check(self, colour: int | None = None) -> bool:
        side = self.turn if colour is None else colour
        king = self.king_square(side)
        if king < 0:
            return False
        return self.is_attacked(king, 1 - side)

    # ------------------------------------------------------------------ moves
    def pseudo_moves(self) -> list[int]:
        """Every move that does not obviously leave the mover's king attacked."""
        board = self.sq
        us = self.turn
        them = 1 - us
        moves: list[int] = []
        for src in range(64):
            pc = board[src]
            if not pc or colour_of(pc) != us:
                continue
            kind = kind_of(pc)
            if kind == PAWN:
                moves.extend(self._pawn_moves(src, us))
            elif kind == KNIGHT:
                for dst in KNIGHT_TARGETS[src]:
                    target = board[dst]
                    if not target or colour_of(target) == them:
                        moves.append(make_move(src, dst))
            elif kind == KING:
                for dst in KING_TARGETS[src]:
                    target = board[dst]
                    if not target or colour_of(target) == them:
                        moves.append(make_move(src, dst))
                moves.extend(self._castle_moves(src, us))
            else:
                rays = ROOK_RAYS[src] if kind == ROOK else BISHOP_RAYS[src] if kind == BISHOP else ROOK_RAYS[src] + BISHOP_RAYS[src]
                for ray in rays:
                    for dst in ray:
                        target = board[dst]
                        if not target:
                            moves.append(make_move(src, dst))
                            continue
                        if colour_of(target) == them:
                            moves.append(make_move(src, dst))
                        break
        return moves

    def _pawn_moves(self, src: int, colour: int) -> list[int]:
        board = self.sq
        out: list[int] = []
        forward = 8 if colour == WHITE else -8
        start_rank = 1 if colour == WHITE else 6
        last_rank = 7 if colour == WHITE else 0
        one = src + forward
        if 0 <= one < 64 and board[one] == EMPTY:
            if RANKS[one] == last_rank:
                for promotion in (QUEEN, ROOK, BISHOP, KNIGHT):
                    out.append(make_move(src, one, promotion, PROMO))
            else:
                out.append(make_move(src, one))
                if RANKS[src] == start_rank:
                    two = src + 2 * forward
                    if board[two] == EMPTY:
                        out.append(make_move(src, two, 0, DOUBLE))
        for offset in (forward - 1, forward + 1):
            dst = src + offset
            if not (0 <= dst < 64):
                continue
            if abs(FILES[dst] - FILES[src]) != 1:
                continue
            target = board[dst]
            if target and colour_of(target) != colour:
                if RANKS[dst] == last_rank:
                    for promotion in (QUEEN, ROOK, BISHOP, KNIGHT):
                        out.append(make_move(src, dst, promotion, PROMO))
                else:
                    out.append(make_move(src, dst))
            elif dst == self.ep:
                out.append(make_move(src, dst, 0, EP))
        return out

    def _castle_moves(self, src: int, colour: int) -> list[int]:
        if colour == WHITE and src != 4:
            return []
        if colour == BLACK and src != 60:
            return []
        board = self.sq
        them = 1 - colour
        out: list[int] = []
        king_side = WK if colour == WHITE else BK
        queen_side = WQ if colour == WHITE else BQ
        if self.castling & king_side:
            if (
                board[src + 1] == EMPTY
                and board[src + 2] == EMPTY
                and not self.is_attacked(src, them)
                and not self.is_attacked(src + 1, them)
                and not self.is_attacked(src + 2, them)
                and board[src + 3] == piece(ROOK, colour)
            ):
                out.append(make_move(src, src + 2, 0, CASTLE))
        if self.castling & queen_side:
            if (
                board[src - 1] == EMPTY
                and board[src - 2] == EMPTY
                and board[src - 3] == EMPTY
                and not self.is_attacked(src, them)
                and not self.is_attacked(src - 1, them)
                and not self.is_attacked(src - 2, them)
                and board[src - 4] == piece(ROOK, colour)
            ):
                out.append(make_move(src, src - 2, 0, CASTLE))
        return out

    def legal_moves(self) -> list[int]:
        """Pseudo-legal moves filtered by king safety. Raises nothing."""
        mover = self.turn
        out = []
        for move in self.pseudo_moves():
            self.make(move)
            legal = not self.in_check(mover)
            self.undo()
            if legal:
                out.append(move)
        return out

    def is_capture(self, move: int) -> bool:
        return self.sq[move_dst(move)] != EMPTY or move_flag(move) == EP

    # ------------------------------------------------------------------ state
    def make(self, move: int) -> None:
        board = self.sq
        src = move_src(move)
        dst = move_dst(move)
        promotion = move_promotion(move)
        flag = move_flag(move)
        mover = self.turn
        pc = board[src]
        cap_sq = dst
        if flag == EP:
            cap_sq = dst - 8 if mover == WHITE else dst + 8
        captured = board[cap_sq]
        self.stack.append((move, captured, cap_sq, self.castling, self.ep, self.halfmove, self.fullmove))

        h = self.hash ^ ZCASTLE[self.castling] ^ ZSIDE
        if self.ep >= 0:
            h ^= ZEP[FILES[self.ep]]
        if captured:
            board[cap_sq] = EMPTY
            h ^= ZPIECE[captured][cap_sq]
        board[src] = EMPTY
        h ^= ZPIECE[pc][src] ^ ZPIECE[pc][dst]
        if promotion:
            new_piece = piece(promotion, mover)
            board[dst] = new_piece
            h ^= ZPIECE[pc][dst] ^ ZPIECE[new_piece][dst]
        else:
            board[dst] = pc
        if flag == CASTLE:
            base = 0 if mover == WHITE else 56
            if dst > src:
                rook_from, rook_to = base + 7, base + 5
            else:
                rook_from, rook_to = base, base + 3
            rook = board[rook_from]
            board[rook_from] = EMPTY
            board[rook_to] = rook
            h ^= ZPIECE[rook][rook_from] ^ ZPIECE[rook][rook_to]
        self.castling &= ~(CASTLE_LOSS[src] | CASTLE_LOSS[dst])
        h ^= ZCASTLE[self.castling]
        self.ep = -1
        if flag == DOUBLE:
            self.ep = (src + dst) // 2
            h ^= ZEP[FILES[self.ep]]
        if kind_of(pc) == PAWN or captured:
            self.halfmove = 0
        else:
            self.halfmove += 1
        if mover == BLACK:
            self.fullmove += 1
        self.turn = 1 - mover
        self.hash = h
        self.hist.append(h)

    def undo(self) -> None:
        if not self.stack:
            raise IndexError("nothing to undo")
        move, captured, cap_sq, castling, ep, halfmove, fullmove = self.stack.pop()
        board = self.sq
        src = move_src(move)
        dst = move_dst(move)
        promotion = move_promotion(move)
        flag = move_flag(move)
        self.turn = 1 - self.turn
        mover = self.turn
        self.castling = castling
        self.ep = ep
        self.halfmove = halfmove
        self.fullmove = fullmove
        self.hist.pop()
        self.hash = self.hist[-1]
        if promotion:
            board[dst] = EMPTY
            board[src] = piece(PAWN, mover)
        else:
            board[src] = board[dst]
            board[dst] = EMPTY
        if captured:
            board[cap_sq] = captured
        if flag == CASTLE:
            base = 0 if mover == WHITE else 56
            if dst > src:
                rook_from, rook_to = base + 7, base + 5
            else:
                rook_from, rook_to = base, base + 3
            board[rook_from] = board[rook_to]
            board[rook_to] = EMPTY

    # ------------------------------------------------------------------ history
    def repetition_count(self) -> int:
        return self.hist.count(self.hash)

    def is_repetition(self) -> bool:
        return self.repetition_count() >= 2

    def apply_uci(self, uci: str) -> int:
        """Apply a legal UCI move, or raise ValueError without changing the board."""
        for move in self.legal_moves():
            if move_uci(move) == uci:
                self.make(move)
                return move
        raise ValueError(f"illegal move {uci!r} in {self.fen()}")

    def replay(self, moves: list[str] | tuple[str, ...], start_fen: str = START_FEN) -> "Board":
        """The position after a game's moves, with full repetition history."""
        board = Board(start_fen)
        for uci in moves:
            board.apply_uci(uci)
        return board


__all__ = [
    "BISHOP",
    "BLACK",
    "Board",
    "CASTLE",
    "DOUBLE",
    "EMPTY",
    "EP",
    "FILES",
    "KING",
    "KNIGHT",
    "NORMAL",
    "PAWN",
    "PROMO",
    "QUEEN",
    "RANKS",
    "ROOK",
    "START_FEN",
    "SQUARE_INDEX",
    "SQUARE_NAMES",
    "WHITE",
    "colour_of",
    "kind_of",
    "make_move",
    "move_dst",
    "move_flag",
    "move_promotion",
    "move_src",
    "move_uci",
    "piece",
]
