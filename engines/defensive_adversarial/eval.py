"""Static evaluation: material, piece squares, bishop pair, king safety.

Piece values follow the house gauntlet (RULES.txt: pawn 100, knight 320,
bishop 330, rook 500, queen 900) so local tuning is comparable to the contest.
The piece-square numbers are a hand-written simplified table; they are values,
not code from another engine.
"""

from __future__ import annotations

from .board import (
    BISHOP,
    BLACK,
    EMPTY,
    KING,
    KNIGHT,
    PAWN,
    QUEEN,
    ROOK,
    WHITE,
    Board,
    FILES,
    KING_TARGETS,
    RANKS,
    colour_of,
    kind_of,
)

VALUES = {PAWN: 100, KNIGHT: 320, BISHOP: 330, ROOK: 500, QUEEN: 900, KING: 0}
NONPAWN_TOTAL = 2 * (320 + 330 + 500 + 900)

PAWN_PST = [
    0, 0, 0, 0, 0, 0, 0, 0,
    5, 10, 10, 15, 15, 10, 10, 5,
    10, 15, 20, 25, 25, 20, 15, 10,
    20, 25, 30, 40, 40, 30, 25, 20,
    40, 50, 55, 60, 60, 55, 50, 40,
    80, 90, 95, 100, 100, 95, 90, 80,
    0, 0, 0, 0, 0, 0, 0, 0,
    0, 0, 0, 0, 0, 0, 0, 0,
]

KNIGHT_PST = [
    -50, -40, -30, -30, -30, -30, -40, -50,
    -40, -20, 0, 5, 5, 0, -20, -40,
    -30, 5, 10, 15, 15, 10, 5, -30,
    -30, 0, 15, 20, 20, 15, 0, -30,
    -30, 5, 15, 20, 20, 15, 5, -30,
    -30, 0, 10, 15, 15, 10, 0, -30,
    -40, -20, 0, 0, 0, 0, -20, -40,
    -50, -40, -30, -30, -30, -30, -40, -50,
]

BISHOP_PST = [
    -20, -10, -10, -10, -10, -10, -10, -20,
    -10, 0, 0, 0, 0, 0, 0, -10,
    -10, 0, 5, 10, 10, 5, 0, -10,
    -10, 5, 5, 10, 10, 5, 5, -10,
    -10, 0, 10, 10, 10, 10, 0, -10,
    -10, 10, 10, 10, 10, 10, 10, -10,
    -10, 5, 0, 0, 0, 0, 5, -10,
    -20, -10, -10, -10, -10, -10, -10, -20,
]

ROOK_PST = [
    0, 0, 0, 0, 0, 0, 0, 0,
    5, 10, 10, 10, 10, 10, 10, 5,
    -5, 0, 0, 0, 0, 0, 0, -5,
    -5, 0, 0, 0, 0, 0, 0, -5,
    -5, 0, 0, 0, 0, 0, 0, -5,
    -5, 0, 0, 0, 0, 0, 0, -5,
    -5, 0, 0, 0, 0, 0, 0, -5,
    0, 0, 0, 5, 5, 0, 0, 0,
]

QUEEN_PST = [
    -20, -10, -10, -5, -5, -10, -10, -20,
    -10, 0, 0, 0, 0, 0, 0, -10,
    -10, 0, 5, 5, 5, 5, 0, -10,
    -5, 0, 5, 5, 5, 5, 0, -5,
    0, 0, 5, 5, 5, 5, 0, -5,
    -10, 5, 5, 5, 5, 5, 0, -10,
    -10, 0, 5, 0, 0, 0, 0, -10,
    -20, -10, -10, -5, -5, -10, -10, -20,
]

KING_MID = [
    -30, -40, -40, -50, -50, -40, -40, -30,
    -30, -40, -40, -50, -50, -40, -40, -30,
    -30, -40, -40, -50, -50, -40, -40, -30,
    -30, -40, -40, -50, -50, -40, -40, -30,
    -20, -30, -30, -40, -40, -30, -30, -20,
    -10, -20, -20, -20, -20, -20, -20, -10,
    20, 20, 0, 0, 0, 0, 20, 20,
    20, 30, 10, 0, 0, 10, 30, 20,
]

KING_END = [
    -50, -30, -30, -30, -30, -30, -30, -50,
    -30, -30, 0, 0, 0, 0, -30, -30,
    -30, -10, 20, 30, 30, 20, -10, -30,
    -30, -10, 30, 40, 40, 30, -10, -30,
    -30, -10, 30, 40, 40, 30, -10, -30,
    -30, -10, 20, 30, 30, 20, -10, -30,
    -30, -20, -10, 0, 0, -10, -20, -30,
    -50, -40, -30, -20, -20, -30, -40, -50,
]

PST = {PAWN: PAWN_PST, KNIGHT: KNIGHT_PST, BISHOP: BISHOP_PST, ROOK: ROOK_PST, QUEEN: QUEEN_PST}


def _mirror(square: int) -> int:
    return square ^ 56


def phase_of(board: Board) -> float:
    """1.0 = full middlegame material, 0.0 = bare endgame."""
    nonpawn = 0
    for pc in board.sq:
        if pc and kind_of(pc) in (KNIGHT, BISHOP, ROOK, QUEEN):
            nonpawn += VALUES[kind_of(pc)]
    return min(1.0, nonpawn / NONPAWN_TOTAL * 2.0)


def evaluate_white(board: Board) -> int:
    """Score in centipawns from white's point of view."""
    score = 0
    bishops = {WHITE: 0, BLACK: 0}
    pawn_files = {WHITE: [0] * 8, BLACK: [0] * 8}
    king_sq = {WHITE: -1, BLACK: -1}
    phase = phase_of(board)

    for sq, pc in enumerate(board.sq):
        if not pc:
            continue
        kind = kind_of(pc)
        colour = colour_of(pc)
        sign = 1 if colour == WHITE else -1
        if kind == PAWN:
            pawn_files[colour][FILES[sq]] += 1
        if kind == KING:
            king_sq[colour] = sq
            index = sq if colour == WHITE else _mirror(sq)
            pst = KING_MID[index] * phase + KING_END[index] * (1.0 - phase)
            score += sign * int(pst)
            continue
        if kind == BISHOP:
            bishops[colour] += 1
        index = sq if colour == WHITE else _mirror(sq)
        score += sign * (VALUES[kind] + PST[kind][index])

    if bishops[WHITE] >= 2:
        score += 30
    if bishops[BLACK] >= 2:
        score -= 30

    for colour, sign in ((WHITE, 1), (BLACK, -1)):
        king = king_sq[colour]
        if king < 0:
            continue
        own_files = pawn_files[colour]
        enemy_files = pawn_files[1 - colour]
        safety = 0
        forward = 8 if colour == WHITE else -8
        # Pawn shield in front of the king.
        for df in (-1, 0, 1):
            file = FILES[king] + df
            if not 0 <= file < 8:
                continue
            square = king + forward + df
            if 0 <= square < 64 and RANKS[square] == RANKS[king] + (1 if colour == WHITE else -1):
                if board.sq[square] == (PAWN | (colour << 3)):
                    safety += 9
                else:
                    safety -= 10
        # Open and semi-open files next to the king.
        for df in (-1, 0, 1):
            file = FILES[king] + df
            if not 0 <= file < 8:
                continue
            if own_files[file] == 0:
                safety -= 14 if enemy_files[file] == 0 else 8
        # Concrete attackers on the king's ring.
        attackers = 0
        ring = KING_TARGETS[king] + [king]
        for square in ring:
            if board.is_attacked(square, 1 - colour):
                attackers += 1
        if attackers > 1:
            safety -= 9 * (attackers - 1)
        score += sign * int(safety * phase)

    # Rook files: an open file is worth more than a half-open one.
    for sq, pc in enumerate(board.sq):
        if not pc or kind_of(pc) != ROOK:
            continue
        colour = colour_of(pc)
        file = FILES[sq]
        own = pawn_files[colour][file]
        enemy = pawn_files[1 - colour][file]
        if own == 0:
            score += (14 if enemy == 0 else 7) * (1 if colour == WHITE else -1)

    return score


def evaluate(board: Board) -> int:
    """Score from the side to move's point of view (negamax convention)."""
    white = evaluate_white(board)
    return white if board.turn == WHITE else -white


__all__ = ["NONPAWN_TOTAL", "VALUES", "evaluate", "evaluate_white", "phase_of"]
