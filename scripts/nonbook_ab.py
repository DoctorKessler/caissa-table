"""Paired non-book A/B between two recovered engine sources.

The 3,984 build's hardcoded book covers petrov, sicilian-najdorf,
queens-gambit-declined and slav-defence in config/openings.json.  This runner
uses only openings outside that book and plays each opening with both colours.
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
import selfplay_match as sm  # noqa: E402

OPENING_IDS = (
    "italian-game",
    "ruy-lopez-berlin",
    "sicilian-classical",
    "semi-slav",
    "kings-indian",
    "catalan-opening",
)


def points(result: str, a_is_white: bool) -> float:
    # python-chess can return "*" when is_game_over(claim_draw=True) is true
    # but result() without claim_draw is not a terminal result.  That is a
    # claimable draw (repetition/fifty), not a loss.
    if result in {"1/2-1/2", "*"}:
        return 0.5
    a_won = (result == "1-0") == a_is_white
    return 1.0 if a_won else 0.0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--a", required=True)
    parser.add_argument("--b", required=True)
    parser.add_argument("--nodes", type=int, default=25000)
    parser.add_argument("--out", default="artifacts/experiments/nonbook-ab.json")
    args = parser.parse_args()

    a = sm.load(Path(args.a), "engine_a")
    b = sm.load(Path(args.b), "engine_b")
    book = json.loads((ROOT / "config" / "openings.json").read_text(encoding="utf-8"))
    rows = {row["id"]: row for row in book["openings"]}
    selected = [rows[opening] for opening in OPENING_IDS]

    wins = draws = losses = 0
    games = []
    for opening in selected:
        moves = list(opening["moves"])
        for a_is_white in (True, False):
            white, black = (a, b) if a_is_white else (b, a)
            result = sm.play(white, black, moves, args.nodes)
            pts = points(result, a_is_white)
            if pts == 1:
                wins += 1
            elif pts == 0.5:
                draws += 1
            else:
                losses += 1
            label = "A=white" if a_is_white else "A=black"
            print(f"{opening['id']:24s} {label:7s} {result:7s} A={pts}")
            games.append({
                "opening": opening["id"],
                "moves": moves,
                "a_white": a_is_white,
                "result": result,
                "a_points": pts,
            })

    total = wins + draws + losses
    score = (wins + 0.5 * draws) / total if total else 0.0
    elo = -400.0 * math.log10(1.0 / score - 1.0) if 0.0 < score < 1.0 else None
    payload = {
        "a": str(Path(args.a)),
        "b": str(Path(args.b)),
        "nodes": args.nodes,
        "openings": list(OPENING_IDS),
        "games": total,
        "wins": wins,
        "draws": draws,
        "losses": losses,
        "score": score,
        "elo_a_minus_b": elo,
        "results": games,
    }
    out = Path(args.out)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    print(f"\nA {wins}W {draws}D {losses}L  score {score:.3f}  Elo A-B {elo:+.1f}" if elo is not None
          else f"\nA {wins}W {draws}D {losses}L  score {score:.3f}")
    print(f"record: {out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
