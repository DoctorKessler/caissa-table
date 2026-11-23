"""The candidate's entry point.

``choose(fen, moves, limits)`` is the arena's common contract. It rebuilds the
whole position from the start and the move list, so repetition state is real;
it searches to a fixed node/depth budget; it keeps no state between calls.
"""

from __future__ import annotations

from .board import START_FEN, Board, move_uci
from .search import choose_move

DEFAULT_NODES = 60_000
DEFAULT_DEPTH = 6


def _same_position(board: Board, fen: str) -> bool:
    """Compare everything a move depends on, ignoring the move counters."""
    return board.fen().split()[:4] == fen.split()[:4]


def rebuild(fen: str, moves: tuple[str, ...] | list[str]) -> Board:
    """The full position, with history for repetition when the moves allow it."""
    if moves:
        try:
            board = Board(START_FEN)
            for uci in moves:
                board.apply_uci(uci)
            if _same_position(board, fen):
                return board
        except ValueError:
            pass
    return Board(fen)


def choose(fen: str, moves: tuple[str, ...] | list[str] = (), limits: dict | None = None) -> dict:
    limits = limits or {}
    board = rebuild(fen, tuple(moves))
    nodes = int(limits.get("nodes", DEFAULT_NODES))
    depth = int(limits.get("depth", DEFAULT_DEPTH))
    move, score, searched = choose_move(board, nodes, depth)
    if not move:
        return {"uci": "", "nodes": searched}
    return {"uci": move_uci(move), "nodes": searched, "score_cp": int(score)}


__all__ = ["DEFAULT_DEPTH", "DEFAULT_NODES", "choose", "rebuild"]
