"""make.fun-style scoring for local arena results and saved trial rows.

The Elo is the kit's anchored per-trial formula. Local results are only
comparable to the contest when their opponents and schedules match the house.
"""

from __future__ import annotations

from collections import defaultdict
from decimal import Decimal, ROUND_HALF_UP
from math import floor, log10
from typing import Any, Iterable, Mapping, Sequence

from .models import BLACK_WIN, DRAW, WHITE_WIN, elo_performance


def score_local_games(
    games: Sequence[Mapping[str, Any]],
    bot: str,
    opponent_anchors: Mapping[str, int],
    *,
    floor_rating: int = 0,
    cap: int = 2112,
    max_plies: int = 200,
) -> dict[str, int | float]:
    """Apply the kit's per-trial scoring formula to arena game records.

    ``opponent_anchors`` maps each local opponent ID to its house anchor. This
    function scores outcomes and trial columns; it does not claim that a local
    opponent plays like the corresponding house engine.
    """
    if not games:
        raise ValueError("no games to score")
    if floor_rating >= cap:
        raise ValueError("floor must be below cap")
    if max_plies < 1:
        raise ValueError("max_plies must be positive")

    points = 0.0
    anchors: list[int] = []
    wins = draws = losses = own_moves = spare_plies = 0

    for game in games:
        white = str(game["white_bot_id"])
        black = str(game["black_bot_id"])
        if white == bot and black != bot:
            colour, opponent = "white", black
        elif black == bot and white != bot:
            colour, opponent = "black", white
        else:
            raise ValueError(f"game {game.get('id', '?')} does not have exactly one seat for {bot!r}")

        if opponent not in opponent_anchors:
            raise ValueError(f"no anchor for local opponent {opponent!r}; supply it explicitly")
        anchor = opponent_anchors[opponent]
        if not isinstance(anchor, int):
            raise ValueError(f"anchor for {opponent!r} must be an integer")
        anchors.append(anchor)

        result = game["result"]
        if result == DRAW:
            game_points = 0.5
            draws += 1
        elif result == WHITE_WIN:
            game_points = 1.0 if colour == "white" else 0.0
            if game_points:
                wins += 1
            else:
                losses += 1
        elif result == BLACK_WIN:
            game_points = 1.0 if colour == "black" else 0.0
            if game_points:
                wins += 1
            else:
                losses += 1
        else:
            raise ValueError(f"game {game.get('id', '?')} has unknown result {result!r}")
        points += game_points

        plies = int(game["ply_count"])
        if plies < 0 or plies > max_plies:
            raise ValueError(f"game {game.get('id', '?')} has {plies} plies, outside 0..{max_plies}")
        if game_points == 1:
            spare_plies += max_plies - plies

        own_moves += sum(
            1
            for turn in game.get("turns", ())
            if turn.get("mover") == colour and turn.get("uci") and not turn.get("error")
        )

    return {
        "elo": elo_performance(points, anchors, floor_rating, cap),
        "working": int(own_moves > 0),
        "wins": wins,
        "draws": draws,
        "losses": losses,
        "spare_plies": spare_plies,
        "games": len(games),
        "points": points,
    }


def _public_elo(value: float) -> str:
    """Round a public leaderboard display to three significant figures."""
    if value == 0:
        return "0"
    exponent = floor(log10(abs(value)))
    place = exponent - 2
    quantum = Decimal(1).scaleb(place)
    rounded = Decimal(str(value)).quantize(quantum, rounding=ROUND_HALF_UP)
    if place >= 0:
        return f"{rounded:,.0f}"
    return f"{rounded:,.{abs(place)}f}"


def official_leaderboard(trials: Iterable[Mapping[str, Any]]) -> list[dict[str, Any]]:
    """Average saved trial columns per bot, like the contest leaderboard.

    Rows with no Elo are retained as unscored counts but excluded from the
    means. Ranking and ties use the exact mean Elo; ``public_elo`` is display
    formatting only.
    """
    grouped: dict[str, list[Mapping[str, Any]]] = defaultdict(list)
    for trial in trials:
        grouped[str(trial["bot"])].append(trial)

    rows: list[dict[str, Any]] = []
    for bot, records in grouped.items():
        scored = [record for record in records if record.get("elo") is not None]
        unscored = len(records) - len(scored)
        if not scored:
            rows.append({"rank": None, "bot": bot, "trials": 0, "unscored_trials": unscored,
                         "mean_elo": None, "public_elo": "—", "plays": None,
                         "wins": None, "draws": None, "losses": None, "spare_plies": None})
            continue

        n = len(scored)
        mean_elo = sum(float(record["elo"]) for record in scored) / n
        rows.append({
            "rank": None,
            "bot": bot,
            "trials": n,
            "unscored_trials": unscored,
            "mean_elo": mean_elo,
            "public_elo": _public_elo(mean_elo),
            "plays": sum(float(record.get("working", 0)) for record in scored) / n,
            "wins": sum(float(record.get("wins", 0)) for record in scored) / n,
            "draws": sum(float(record.get("draws", 0)) for record in scored) / n,
            "losses": sum(float(record.get("losses", 0)) for record in scored) / n,
            "spare_plies": sum(float(record.get("spare_plies", 0)) for record in scored) / n,
        })

    rows.sort(key=lambda row: (row["mean_elo"] is None, -(row["mean_elo"] or 0), row["bot"]))
    rank = 0
    previous: float | None = None
    for index, row in enumerate(rows, start=1):
        score = row["mean_elo"]
        if score is None:
            continue
        if previous is None or score != previous:
            rank = index
            previous = score
        row["rank"] = rank
    return rows


__all__ = ["official_leaderboard", "score_local_games"]
