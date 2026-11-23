"""A plain alpha-beta baseline: material only, fixed depth, no clock.

This is the lab's measuring stick, not a contest entry. It uses python-chess
for legality and therefore can never be shipped.
"""

from __future__ import annotations

import chess

VALUES = {
    chess.PAWN: 100,
    chess.KNIGHT: 320,
    chess.BISHOP: 330,
    chess.ROOK: 500,
    chess.QUEEN: 900,
    chess.KING: 0,
}
MATE = 1_000_000


def evaluate(board: chess.Board) -> int:
    if board.is_checkmate():
        return -MATE if board.turn == chess.WHITE else MATE
    score = 0
    for piece_type, value in VALUES.items():
        score += value * (len(board.pieces(piece_type, chess.WHITE)) - len(board.pieces(piece_type, chess.BLACK)))
    return score if board.turn == chess.WHITE else -score


def ordered(board: chess.Board) -> list[chess.Move]:
    moves = list(board.legal_moves)

    def key(move: chess.Move) -> tuple[int, str]:
        victim = board.piece_at(move.to_square)
        return (-VALUES[victim.piece_type] if victim else 0, move.uci())

    return sorted(moves, key=key)


def negamax(board: chess.Board, depth: int, alpha: int, beta: int) -> int:
    if depth <= 0 or board.is_game_over(claim_draw=False):
        return evaluate(board)
    best = -MATE * 2
    for move in ordered(board):
        board.push(move)
        score = -negamax(board, depth - 1, -beta, -alpha)
        board.pop()
        if score > best:
            best = score
        if score > alpha:
            alpha = score
        if alpha >= beta:
            break
    return best


def choose(fen: str, moves: tuple[str, ...] = (), limits: dict | None = None) -> dict:
    limits = limits or {}
    depth = int(limits.get("depth", 2))
    board = chess.Board(fen)
    legal = ordered(board)
    if not legal:
        return {"uci": ""}
    best_move = legal[0]
    best_score = -MATE * 3
    alpha = -MATE * 3
    for move in legal:
        board.push(move)
        score = -negamax(board, max(0, depth - 1), -MATE * 3, -alpha)
        board.pop()
        if score > best_score:
            best_score, best_move = score, move
        if score > alpha:
            alpha = score
    return {"uci": best_move.uci(), "score_cp": int(best_score)}


__all__ = ["choose", "evaluate", "negamax", "ordered"]
