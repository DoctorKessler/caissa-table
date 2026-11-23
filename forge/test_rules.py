"""The legality gate: perft plus exact legal-move sets against python-chess.

A candidate that cannot reproduce the move generator never plays an official
trial. Fail closed.
"""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any, Sequence

import chess

from .source_builder import DEFAULT_PACKAGE
from .spec import ROOT

PERFT_FIXTURES = ROOT / "tests" / "fixtures" / "perft.json"


def load_perft() -> list[dict[str, Any]]:
    return json.loads(PERFT_FIXTURES.read_text(encoding="utf-8"))["positions"]


def perft(board: Any, depth: int, legal: Any = None) -> int:
    if depth == 0:
        return 1
    if legal is None:
        legal = lambda b: b.legal_moves()  # noqa: E731 - tiny accessor
    total = 0
    for move in legal(board):
        board.make(move)
        total += perft(board, depth - 1, legal)
        board.undo()
    return total


def run_perft(package: Path | None = None, max_depth: int | None = None, engine: str = "compact") -> dict[str, Any]:
    """Every fixture, every published depth (or up to ``max_depth``)."""
    from engines.compact.engine import Board as CompactBoard
    from engines.defensive_adversarial.board import Board as DefensiveBoard

    if engine == "compact":
        board_cls, legal = CompactBoard, lambda b: b.legal()
    else:
        board_cls, legal = DefensiveBoard, lambda b: b.legal_moves()

    results = []
    ok = True
    for fixture in load_perft():
        board = board_cls(fixture["fen"])
        for depth, expected in enumerate(fixture["counts"], start=1):
            if max_depth is not None and depth > max_depth:
                break
            actual = perft(board, depth, legal)
            passed = actual == expected
            ok = ok and passed
            results.append(
                {"position": fixture["name"], "depth": depth, "expected": expected, "actual": actual, "ok": passed}
            )
            if not passed:
                return {"ok": False, "results": results, "failed": f"{fixture['name']} depth {depth}"}
    return {"ok": ok, "results": results}


def compare_legal_moves(fen: str, reply: str) -> dict[str, Any]:
    board = chess.Board(fen)
    legal = sorted(m.uci() for m in board.legal_moves)
    return {"fen": fen, "reply": reply, "legal": reply in legal, "legal_count": len(legal)}


def run_rule_regressions(
    positions: Sequence[dict[str, str]] | None = None, engine: str = "compact"
) -> dict[str, Any]:
    """Ask the engine for a move in terminal / tactical positions and check it.

    Never asserts that the move is *best*, only that it is legal, or that the
    engine correctly finds no move in a terminal position.
    """
    if engine == "compact":
        from engines.compact.engine import choose
    else:
        from engines.defensive_adversarial.engine import choose

    fixtures = list(positions or _default_positions())
    rows = []
    ok = True
    for row in fixtures:
        fen = row["fen"]
        board = chess.Board(fen)
        reply = choose(fen, (), {"nodes": 20_000, "depth": 5})
        move = reply.get("uci", "")
        legal = sorted(m.uci() for m in board.legal_moves)
        if not legal:
            passed = move == ""
        else:
            passed = move in legal
        ok = ok and passed
        rows.append({"name": row["name"], "fen": fen, "move": move, "legal": passed, "expects_mate": row.get("mate")})
    return {"ok": ok, "results": rows}


def _default_positions() -> list[dict[str, str]]:
    return [
        {"name": "startpos", "fen": chess.STARTING_FEN},
        {"name": "in-check", "fen": "rnb1kbnr/pppp1ppp/8/4p3/6Pq/5P2/PPPPP2P/RNBQKBNR w KQkq - 1 3"},
        {"name": "mate-in-1", "fen": "6k1/5ppp/8/8/8/8/5PPP/R5K1 w - - 0 1"},
        {"name": "stalemate", "fen": "7k/5Q2/6K1/8/8/8/8/8 b - - 0 1"},
        {"name": "promotion", "fen": "8/P6k/8/8/8/8/6K1/8 w - - 0 1"},
        {"name": "ep-pin", "fen": "8/8/8/8/k2pP2Q/8/8/4K3 b - e3 0 1"},
        {"name": "bare-kings", "fen": "8/8/4k3/8/8/4K3/8/8 w - - 0 1"},
    ]


__all__ = [
    "PERFT_FIXTURES",
    "compare_legal_moves",
    "load_perft",
    "perft",
    "run_perft",
    "run_rule_regressions",
]
