"""The weakest useful lab opponent: take the most valuable piece.

It mirrors the official starter's chess but uses python-chess for legality, so
it is a rules-correct floor for every experiment. Lab-only.
"""

from __future__ import annotations

import chess

VALUES = {
    chess.PAWN: 1,
    chess.KNIGHT: 3,
    chess.BISHOP: 3,
    chess.ROOK: 5,
    chess.QUEEN: 9,
    chess.KING: 100,
}


def choose(fen: str, moves: tuple[str, ...] = (), limits: dict | None = None) -> str:
    board = chess.Board(fen)
    legal = list(board.legal_moves)
    if not legal:
        return ""

    def rank(move: chess.Move) -> tuple[int, int, int, str]:
        victim = board.piece_at(move.to_square)
        taken = VALUES[victim.piece_type] if victim else 0
        promotion = VALUES[move.promotion] if move.promotion else 0
        mover = board.piece_at(move.from_square)
        cost = VALUES[mover.piece_type] if mover else 0
        return (-taken, -promotion, cost, move.uci())

    return min(legal, key=rank).uci()


__all__ = ["choose"]
