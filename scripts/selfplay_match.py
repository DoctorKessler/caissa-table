"""Head-to-head match between two recovered engine sources.

Chess rules come from python-chess; each engine only chooses moves, so this is a
strength comparison, not a rules gate.
"""

from __future__ import annotations

import argparse
import importlib.util
from pathlib import Path

import chess

ROOT = Path(__file__).resolve().parents[1]


def load(path: Path, name: str):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(module)
    return module


def openings(limit: int) -> list[list[str]]:
    import json

    book = json.loads((ROOT / "config" / "openings.json").read_text(encoding="utf-8"))
    rows = book if isinstance(book, list) else book.get("openings", [])
    out = []
    for row in rows:
        moves = row.get("moves") if isinstance(row, dict) else row
        if moves:
            out.append(list(moves))
    return out[:limit]


def play(white, black, moves: list[str], nodes: int, max_plies: int = 220) -> str:
    board = chess.Board()
    for u in moves:
        board.push_uci(u)
    history = [m.uci() for m in board.move_stack]
    while not board.is_game_over(claim_draw=True) and board.ply() < max_plies:
        engine = white if board.turn == chess.WHITE else black
        reply = engine.choose(board.fen(), tuple(history), {"nodes": nodes, "depth": 6})
        u = (reply.get("uci") or "").strip()
        if not u:
            u = next(iter(board.legal_moves)).uci()
        board.push_uci(u)
        history.append(u)
    if board.is_game_over(claim_draw=True):
        return board.result()
    return "1/2-1/2"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--a", required=True)
    parser.add_argument("--b", required=True)
    parser.add_argument("--games", type=int, default=12)
    parser.add_argument("--nodes", type=int, default=2000)
    args = parser.parse_args()

    a = load(Path(args.a), "engine_a")
    b = load(Path(args.b), "engine_b")
    book = openings(args.games)
    wins = draws = losses = 0
    for i in range(args.games):
        line = book[i % len(book)] if book else []
        white, black = (a, b) if i % 2 == 0 else (b, a)
        result = play(white, black, line, args.nodes)
        a_white = i % 2 == 0
        if result == "1/2-1/2":
            draws += 1
            score = "draw"
        elif (result == "1-0") == a_white:
            wins += 1
            score = "A wins"
        else:
            losses += 1
            score = "B wins"
        print(f"[{i + 1:2d}/{args.games}] {'A=white' if a_white else 'A=black'} {' '.join(line) or '(start)':40s} {result:7s} {score}")
    total = wins + draws + losses
    pct = (wins + draws / 2) / total * 100 if total else 0.0
    print(f"\nA {wins}W {draws}D {losses}L  score {pct:.1f}%  nodes {args.nodes}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
