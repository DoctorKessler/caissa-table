"""Measured results only: no rating without games, no significance without a CI."""

from __future__ import annotations

import random
from collections import defaultdict
from typing import Any, Iterable, Sequence

from .models import DRAW, WHITE_WIN


def standings(games: Iterable[dict[str, Any]]) -> list[dict[str, Any]]:
    """W/D/L and points per bot from stored games."""
    table: dict[str, dict[str, Any]] = defaultdict(
        lambda: {"bot": "", "games": 0, "wins": 0, "draws": 0, "losses": 0, "points": 0.0, "white": 0, "black": 0}
    )
    for g in games:
        result = g["result"]
        for side, bot in (("white", g["white_bot_id"]), ("black", g["black_bot_id"])):
            row = table[bot]
            row["bot"] = bot
            row["games"] += 1
            row[side] += 1
            if result == DRAW:
                row["draws"] += 1
                row["points"] += 0.5
            elif (result == WHITE_WIN) == (side == "white"):
                row["wins"] += 1
                row["points"] += 1.0
            else:
                row["losses"] += 1
    out = []
    for row in table.values():
        row["score_pct"] = round(100.0 * row["points"] / row["games"], 1) if row["games"] else 0.0
        out.append(row)
    out.sort(key=lambda r: (-r["points"], -r["score_pct"], r["bot"]))
    return out


def head_to_head(games: Iterable[dict[str, Any]]) -> list[dict[str, Any]]:
    """One row per ordered pair, from the first bot's point of view."""
    pairs: dict[tuple[str, str], dict[str, Any]] = {}
    for g in games:
        for a, b in ((g["white_bot_id"], g["black_bot_id"]), (g["black_bot_id"], g["white_bot_id"])):
            key = (a, b)
            if key not in pairs:
                pairs[key] = {"bot": a, "opponent": b, "games": 0, "wins": 0, "draws": 0, "losses": 0, "points": 0.0}
            row = pairs[key]
            row["games"] += 1
            if g["result"] == DRAW:
                row["draws"] += 1
                row["points"] += 0.5
            elif (g["result"] == WHITE_WIN) == (g["white_bot_id"] == a):
                row["wins"] += 1
                row["points"] += 1.0
            else:
                row["losses"] += 1
    out = list(pairs.values())
    for row in out:
        row["score_pct"] = round(100.0 * row["points"] / row["games"], 1) if row["games"] else 0.0
    out.sort(key=lambda r: (r["bot"], -r["points"], r["opponent"]))
    return out


def per_game_points(games: Sequence[dict[str, Any]], bot: str) -> list[float]:
    """That bot's points in each game, in stored order."""
    out: list[float] = []
    for g in games:
        if g["white_bot_id"] == bot:
            out.append(1.0 if g["result"] == WHITE_WIN else 0.0 if g["result"] == DRAW else 0.5)
        elif g["black_bot_id"] == bot:
            out.append(0.0 if g["result"] == WHITE_WIN else 0.5 if g["result"] == DRAW else 1.0)
    return out


def bootstrap_mean_ci(values: Sequence[float], iterations: int = 4000, seed: int = 0, alpha: float = 0.10) -> tuple[float, float]:
    """Percentile bootstrap for the mean. 90% by default, matching the contest's tie rule spirit."""
    if not values:
        return (0.0, 0.0)
    rng = random.Random(seed)
    n = len(values)
    means = []
    for _ in range(iterations):
        means.append(sum(values[rng.randrange(n)] for _ in range(n)) / n)
    means.sort()
    lo = means[int((alpha / 2) * iterations)]
    hi = means[min(iterations - 1, int((1 - alpha / 2) * iterations))]
    return (round(lo, 4), round(hi, 4))


def paired_difference(
    games: Sequence[dict[str, Any]], bot_a: str, bot_b: str, iterations: int = 4000, seed: int = 0
) -> dict[str, Any]:
    """A/B comparison on identical schedules (paired by game index).

    Games are paired by position in the schedule, which is only valid when both
    bots played the same openings in the same order. The caller is responsible
    for that; the result carries the pairing assumption so a report can say it.
    """
    a = per_game_points(games, bot_a)
    b = per_game_points(games, bot_b)
    if len(a) != len(b) or not a:
        return {"comparable": False, "reason": "game lists differ in length"}
    diffs = [x - y for x, y in zip(a, b)]
    lo, hi = bootstrap_mean_ci(diffs, iterations, seed)
    mean = sum(diffs) / len(diffs)
    return {
        "comparable": True,
        "mean_diff": round(mean, 4),
        "ci90": [lo, hi],
        "significant": lo > 0 or hi < 0,
        "games": len(diffs),
    }


def replay_fingerprint(games: Iterable[dict[str, Any]]) -> str:
    """A hashable summary of moves and results, for replay equality checks."""
    import hashlib

    h = hashlib.sha256()
    for g in games:
        h.update(g["id"].encode())
        h.update(g["result"].encode())
        h.update(g["final_fen"].encode())
    return h.hexdigest()


__all__ = [
    "bootstrap_mean_ci",
    "head_to_head",
    "paired_difference",
    "per_game_points",
    "replay_fingerprint",
    "standings",
]
