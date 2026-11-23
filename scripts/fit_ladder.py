"""Fit Caissa's node budget to Elo on the pinned Stockfish ladder.

    python scripts/fit_ladder.py \
      --point caissa-100=<exp> --point caissa-300=<exp> ... \
      --anchor sf-1320=1320 --anchor sf-1800=1800 ... \
      --out docs/STRENGTH_LADDER.md

Each point is one gauntlet: the challenger played every anchor twice (both
colours on one opening). The rating solves the standard Elo expectation over
those games, exactly as the arena's ``score`` command does, with a bootstrap
interval over the games. The fit is Elo ~ a + b * log2(nodes).
"""

from __future__ import annotations

import argparse
import math
import random
import re
import sys

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from arena.ranking import score_local_games  # noqa: E402
from arena.storage import DEFAULT_DB, Store  # noqa: E402

CAP = 4000


def parse_pairs(values: list[str] | None, kind: str) -> dict[str, str]:
    out: dict[str, str] = {}
    for item in values or []:
        key, sep, value = item.partition("=")
        if not sep or not key or not value:
            raise SystemExit(f"invalid --{kind} {item!r}; expected KEY=VALUE")
        out[key] = value
    return out


def elo_of(games, bot: str, anchors: dict[str, int]) -> tuple[float, int, int, int]:
    result = score_local_games(games, bot, anchors, cap=CAP)
    return float(result["elo"]), int(result["wins"]), int(result["draws"]), int(result["losses"])


def opening_pairs(games, bot: str) -> list[list[dict]]:
    """The two colour games of one opening against one opponent are one unit."""
    groups: dict[tuple[str, str], list[dict]] = {}
    for game in games:
        opponent = game["black_bot_id"] if game["white_bot_id"] == bot else game["white_bot_id"]
        key = (game.get("opening_moves") or game.get("opening_id") or "start", opponent)
        groups.setdefault(key, []).append(game)
    return list(groups.values())


def bootstrap_ci(games, bot: str, anchors: dict[str, int], draws: int, seed: int = 7):
    rng = random.Random(seed)
    groups = opening_pairs(games, bot)
    values = []
    for _ in range(draws):
        sample = []
        for _ in range(len(groups)):
            sample.extend(groups[rng.randrange(len(groups))])
        try:
            values.append(elo_of(sample, bot, anchors)[0])
        except (ValueError, KeyError):
            continue
    values.sort()
    if not values:
        return None, None
    low = values[int(0.025 * (len(values) - 1))]
    high = values[int(0.975 * (len(values) - 1))]
    return low, high


def load_games(store: Store, bot: str, experiments: list[str]) -> list[dict]:
    """Pool runs, dropping exact repeats (same colours and same opening)."""
    seen: set[tuple[str, str, str]] = set()
    games: list[dict] = []
    for experiment in experiments:
        for row in store.games(experiment_id=experiment, limit=100_000, bot=bot):
            game = store.game(row["id"])
            if game is None:
                continue
            key = (game["white_bot_id"], game["black_bot_id"], game.get("opening_moves") or "")
            if key in seen:
                continue
            seen.add(key)
            games.append(game)
    return games


def nodes_of(bot: str) -> int:
    match = re.search(r"(\d+)k?$", bot)
    if not match:
        raise SystemExit(f"cannot read a node budget from {bot!r}")
    value = int(match.group(1))
    return value * 1000 if bot.endswith("k") else value


def fit(points: list[tuple[int, float]]) -> tuple[float, float, float]:
    xs = [math.log2(n) for n, _ in points]
    ys = [e for _, e in points]
    mean_x = sum(xs) / len(xs)
    mean_y = sum(ys) / len(ys)
    sxx = sum((x - mean_x) ** 2 for x in xs)
    sxy = sum((x - mean_x) * (y - mean_y) for x, y in zip(xs, ys))
    slope = sxy / sxx if sxx else 0.0
    intercept = mean_y - slope * mean_x
    ss_tot = sum((y - mean_y) ** 2 for y in ys)
    ss_res = sum((y - (intercept + slope * x)) ** 2 for x, y in zip(xs, ys))
    r2 = 1 - ss_res / ss_tot if ss_tot else 1.0
    return intercept, slope, r2


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--point", action="append", metavar="BOT=EXPERIMENT")
    parser.add_argument("--anchor", action="append", metavar="OPPONENT=RATING")
    parser.add_argument("--out", default="docs/STRENGTH_LADDER.md")
    parser.add_argument("--bootstrap", type=int, default=2000)
    parser.add_argument("--anchor-scale", choices=("label", "measured"), default="label",
                        help="label: Stockfish UCI_Elo values; measured: the anchor round-robin fit")
    parser.add_argument("--db", default=str(DEFAULT_DB))
    args = parser.parse_args()

    points = parse_pairs(args.point, "point")
    anchors = {k: int(v) for k, v in parse_pairs(args.anchor, "anchor").items()}
    if not points or not anchors:
        raise SystemExit("need at least one --point and one --anchor")

    store = Store(Path(args.db))
    rows = []
    measured: list[tuple[int, float]] = []
    for bot, experiments in sorted(points.items(), key=lambda kv: nodes_of(kv[0])):
        ids = [part.strip() for part in experiments.split(",") if part.strip()]
        games = load_games(store, bot, ids)
        if not games:
            raise SystemExit(f"no games for {bot} in experiments {experiments}")
        elo, wins, draws, losses = elo_of(games, bot, anchors)
        low, high = bootstrap_ci(games, bot, anchors, args.bootstrap)
        nodes = nodes_of(bot)
        measured.append((nodes, elo))
        rows.append({
            "bot": bot,
            "experiment": ", ".join(f"`{i}`" for i in ids),
            "nodes": nodes,
            "games": len(games),
            "wins": wins,
            "draws": draws,
            "losses": losses,
            "score": (wins + draws / 2) / len(games),
            "elo": elo,
            "low": low,
            "high": high,
        })

    intercept, slope, r2 = fit(measured)
    scale_note = (
        """- These are ratings on **Stockfish's own `UCI_Elo` scale**, not FIDE and not
  the arena's house-bot anchors from the make.fun competition. Stockfish
  documents `UCI_Elo` as an approximation; treat a rung as that engine's
  claimed strength, not a measured universal number."""
        if args.anchor_scale == "label"
        else """- These are ratings on the **internal calibration pool** fitted from the
  anchor round-robin, not FIDE, Lichess or chess.com. The pool is placed by
  a documented convention (labelled rungs' mean measured rating equals
  their label mean), so differences and ordering carry the evidence, not
  the absolute offset."""
    )
    counts = {r["games"] for r in rows}
    sample_note = f"{counts.pop()}" if len(counts) == 1 else f"{min(counts)}–{max(counts)}"
    anchor_note = (
        "- Anchor values are Stockfish's own `UCI_Elo` labels."
        if args.anchor_scale == "label"
        else "- Anchor values are the **measured** ratings from the anchor round-robin"
        " (`docs/CALIBRATION_PROTOCOL.md`), not Stockfish's labels."
    )
    lines = [
        "# Caissa strength ladder",
        "",
        "How a Caissa 2.0 node budget maps to a rating, measured against a pinned",
        "Stockfish ladder whose own rungs were first measured in a round-robin.",
        "Generated by `scripts/fit_ladder.py`; regenerating it",
        "replays the recorded games, it does not re-run them.",
        "",
        "## Anchors and method",
        "",
        "- Engine: Caissa 2.0 Windows x64, sha256 `5846245ddd84…` (see `docs/SOURCE_LEDGER.md`), embedded net.",
        "- Anchors: Stockfish 19, sha256 `45bc8e49…`, `UCI_LimitStrength=true` with `UCI_Elo` set per rung,",
        "  `Hash=16`, `Threads=1`, `go nodes 100000`. Stockfish is lab-only and gitignored.",
        anchor_note,
        f"- Rungs: {', '.join(f'{name} ({rating})' for name, rating in sorted(anchors.items()))}.",
        "- Ladder control: in a separate 4-game match sf-3190 beat sf-1320 4-0, so the rungs are not flat.",
        "- Each challenger played every rung in both colours from balanced openings;",
        "  budgets with a repeat run pool every sample after de-duplicating identical games.",
        "- Rating solves the Elo expectation over those games (same formula as `arena score`),",
        f"  with a 95% cluster-bootstrap interval over {args.bootstrap} resamples. Cap {CAP}.",
        "  The resampling unit is the opening pair (both colours of one opening against",
        "  one opponent), because those two games are not independent samples.",
        "  A resample with no losses has no finite Elo, so its upper bound is reported",
        "  as `unbounded` rather than as the solver cap.",
        "",
        "## Measured",
        "",
        "| Budget | Games | W-D-L | Score | Elo | 95% CI |",
        "| --- | --- | --- | --- | --- | --- |",
    ]
    for row in rows:
        if row["low"] is None:
            ci = "n/a"
        elif row["high"] is not None and row["high"] >= CAP:
            ci = f"{row['low']:.0f}–unbounded"
        else:
            ci = f"{row['low']:.0f}–{row['high']:.0f}"
        lines.append(
            f"| {row['nodes']:,} nodes | {row['games']} | {row['wins']}-{row['draws']}-{row['losses']} "
            f"| {row['score']:.0%} | **{row['elo']:.0f}** | {ci} |"
        )
    lines += [
        "",
        "## Mapping",
        "",
        f"Fitted line: **Elo ≈ {intercept:.0f} + {slope:.0f} × log2(nodes)** (R² = {r2:.3f}).",
        "",
        "| Nodes | Fitted Elo |",
        "| --- | --- |",
    ]
    for nodes in (50, 100, 250, 500, 1000, 2000, 4000, 8000, 16000, 32000):
        lines.append(f"| {nodes:,} | {intercept + slope * math.log2(nodes):.0f} |")
    lines += [
        "",
        "## Reading it",
        "",
        scale_note,
        f"- The sample is {sample_note} games per point, so the confidence",
        "  intervals are wide; the fitted line is for choosing a budget, not for",
        "  publishing a precise rating. Below the weakest anchor the score",
        "  formula still returns a number but the anchors do not constrain it, and",
        "  above the strongest anchor the fit is extrapolation.",
        "- Stockfish's `UCI_Elo` labels are not trusted as ratings: the anchor round-robin",
        "  shows the label span is compressed and two rungs tie (`docs/CALIBRATION_PROTOCOL.md`).",
        "- The intervals here cover game sampling only; the anchors' own uncertainty",
        "  is propagated into a combined interval in `docs/CALIBRATION_PROTOCOL.md`.",
        "- Fixed nodes, not time: the same budget plays the same strength on any",
        "  machine, which is what makes the mapping portable.",
        "- Every game is legal by the arena referee and replays from its record.",
        "",
        "## Recorded experiments",
        "",
        "| Budget | Experiment |",
        "| --- | --- |",
    ] + [f"| {row['nodes']:,} nodes | {row['experiment']} |" for row in rows] + [
        "",
    ]
    Path(args.out).write_text("\n".join(lines), encoding="utf-8")
    print("\n".join(lines))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
