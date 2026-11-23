"""Fixed-depth equivalence check: alpha-beta + TT + PVS must match plain negamax.

Both engines share one evaluation, so at a completed depth the score is an
invariant. Different scores mean the search or the table is unsound.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import chess

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))

from selfplay_match import load  # noqa: E402


def positions(limit: int) -> list[tuple[str, list[str]]]:
    book = json.loads((ROOT / "config" / "openings.json").read_text(encoding="utf-8"))
    rows = book["openings"][:limit] if isinstance(book, dict) else book[:limit]
    out = []
    for row in rows:
        board = chess.Board()
        for u in row["moves"]:
            board.push_uci(u)
        out.append((board.fen(), [m.uci() for m in board.move_stack]))
    return out


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--old", required=True)
    parser.add_argument("--new", required=True)
    parser.add_argument("--depth", type=int, default=4)
    parser.add_argument("--limit", type=int, default=12)
    args = parser.parse_args()

    old = load(Path(args.old), "old_e")
    new = load(Path(args.new), "new_e")
    limits = {"depth": args.depth, "nodes": 5_000_000}
    bad = 0
    for fen, moves in positions(args.limit):
        a = old.choose(fen, tuple(moves), limits)
        b = new.choose(fen, tuple(moves), limits)
        same = a["score_cp"] == b["score_cp"]
        bad += 0 if same else 1
        print(
            f"{'ok  ' if same else 'DIFF'} {a['uci']:6s} {a['score_cp']:7d} {a['nodes']:7d} | "
            f"{b['uci']:6s} {b['score_cp']:7d} {b['nodes']:7d}  {fen[:44]}"
        )
    print(f"\ndepth {args.depth}: {bad} mismatched of {args.limit}")
    return 0 if bad == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
