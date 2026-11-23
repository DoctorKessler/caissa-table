"""Promotion: gates first, then a measured improvement with uncertainty."""

from __future__ import annotations

from typing import Any


def compare_against_champion(
    challenger: dict[str, Any],
    champion: dict[str, Any],
    minimum_games: int = 20,
    margin: float = 0.0,
) -> dict[str, Any]:
    """Compare two trial/duel summaries on the same schedule."""
    problems: list[str] = []
    for name, row in (("challenger", challenger), ("champion", champion)):
        if int(row.get("games") or 0) < minimum_games:
            problems.append(f"{name} has {row.get('games')} games, needs {minimum_games}")
    diff = float(challenger.get("elo") or 0) - float(champion.get("elo") or 0)
    return {
        "comparable": not problems,
        "problems": problems,
        "elo_delta": round(diff, 1),
        "beats_margin": diff > margin,
        "challenger_elo": challenger.get("elo"),
        "champion_elo": champion.get("elo"),
    }


def recommend_promotion(
    comparison: dict[str, Any],
    gates: dict[str, Any],
    require_ci: bool = True,
) -> dict[str, Any]:
    failed = [name for name, value in gates.items() if value is False]
    reasons = []
    if failed:
        reasons.append("failed gates: " + ", ".join(sorted(failed)))
    if not comparison.get("comparable"):
        reasons.extend(comparison.get("problems") or ["not comparable"])
    if not comparison.get("beats_margin"):
        reasons.append(f"elo delta {comparison.get('elo_delta')} does not beat the margin")
    ci = comparison.get("ci90")
    if require_ci and ci and not (ci[0] > 0 or ci[1] < 0):
        reasons.append(f"90% CI {ci} contains zero")
    return {"promote": not reasons, "reasons": reasons, "gates": gates, "comparison": comparison}


__all__ = ["compare_against_champion", "recommend_promotion"]
