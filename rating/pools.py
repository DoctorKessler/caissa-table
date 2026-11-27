"""Load in-game rating pools from YAML or packaged JSON.

The opponent ratings here are the *measured* Caissa values from the calibration
pool. Stockfish's `UCI_Elo` labels are refused by name: they are not player
ratings and must never become one.
"""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from .domain import DomainError, OpponentCalibration, RatingPool

FORBIDDEN_KEYS = {
    "uci_elo", "elo_label", "stockfish_elo", "label", "fide", "lichess", "skill_level",
}
POOL_KEYS = {
    "id", "name", "time_control", "variant", "algorithm_version",
    "provisional_rd", "provisional_games", "opponents",
}
REQUIRED_POOL_KEYS = {"id", "name", "time_control"}
OPPONENT_KEYS = {
    "id", "build", "rating", "ci95", "games", "source_experiment",
    "calibrated_at", "protocol_version",
}
REQUIRED_OPPONENT_KEYS = {
    "id", "build", "rating", "ci95", "games", "source_experiment", "calibrated_at",
}


class PoolConfigError(DomainError):
    """The pool configuration is not usable."""


@dataclass(frozen=True)
class PoolDefinition:
    pool: RatingPool
    opponents: tuple[OpponentCalibration, ...]


def _check_keys(entry: dict[str, Any], allowed: set[str], required: set[str],
                where: str) -> None:
    missing = required - set(entry)
    if missing:
        raise PoolConfigError(f"{where}: missing required keys {sorted(missing)}")
    forbidden = FORBIDDEN_KEYS & set(entry)
    if forbidden:
        raise PoolConfigError(
            f"{where}: {sorted(forbidden)} are not rating inputs; "
            "opponents must carry a measured rating and interval"
        )
    unknown = set(entry) - allowed
    if unknown:
        raise PoolConfigError(f"{where}: unknown keys {sorted(unknown)}")


def load_pools(path: str | Path = "config/rating-pools.yaml") -> list[PoolDefinition]:
    """Read pools and validate every measured opponent.

    Raises ``PoolConfigError`` for a missing or duplicated id, an unknown or
    forbidden key, an interval that does not contain its own rating, or a pool
    without a calibrated opponent.
    """
    path = Path(path)
    text = path.read_text(encoding="utf-8")
    if path.suffix.lower() == ".json":
        data = json.loads(text)
    else:
        import yaml

        data = yaml.safe_load(text)
    if not isinstance(data, dict) or not isinstance(data.get("pools"), list):
        raise PoolConfigError(f"{path}: expected a 'pools' list")

    definitions: list[PoolDefinition] = []
    seen_pools: set[str] = set()
    for index, entry in enumerate(data["pools"]):
        where = f"pools[{index}]"
        if not isinstance(entry, dict):
            raise PoolConfigError(f"{where}: expected a mapping")
        _check_keys(entry, POOL_KEYS, REQUIRED_POOL_KEYS, where)
        pool = RatingPool(
            id=entry["id"],
            name=entry["name"],
            time_control=entry["time_control"],
            variant=entry.get("variant", "standard"),
            algorithm_version=entry.get("algorithm_version", "glicko2-1"),
            provisional_rd=float(entry.get("provisional_rd", 110.0)),
            provisional_games=int(entry.get("provisional_games", 10)),
        )
        if pool.id in seen_pools:
            raise PoolConfigError(
                f"{where}: duplicate pool id {pool.id!r}; pools never merge"
            )
        seen_pools.add(pool.id)

        raw_opponents = entry.get("opponents", [])
        if not isinstance(raw_opponents, list):
            raise PoolConfigError(f"{where}.opponents: expected a list")
        opponents = []
        seen_opponents: set[str] = set()
        for opponent_index, opponent in enumerate(raw_opponents):
            opponent_where = f"{where}.opponents[{opponent_index}]"
            if not isinstance(opponent, dict):
                raise PoolConfigError(f"{opponent_where}: expected a mapping")
            _check_keys(opponent, OPPONENT_KEYS, REQUIRED_OPPONENT_KEYS, opponent_where)
            ci95 = opponent["ci95"]
            if not isinstance(ci95, (list, tuple)) or len(ci95) != 2:
                raise PoolConfigError(f"{opponent_where}: ci95 must be [low, high]")
            opponent_id = opponent["id"]
            if opponent_id in seen_opponents:
                raise PoolConfigError(
                    f"{opponent_where}: duplicate opponent id {opponent_id!r} in {pool.id}"
                )
            seen_opponents.add(opponent_id)
            opponents.append(OpponentCalibration.from_interval(
                pool_id=pool.id,
                opponent_id=opponent_id,
                build_id=opponent["build"],
                rating=float(opponent["rating"]),
                ci95=(float(ci95[0]), float(ci95[1])),
                games=int(opponent["games"]),
                source_experiment=opponent["source_experiment"],
                calibrated_at=opponent["calibrated_at"],
                protocol_version=opponent.get("protocol_version", "calibration-1"),
            ))
        if not opponents:
            raise PoolConfigError(f"{where}: a pool needs at least one calibrated opponent")
        definitions.append(PoolDefinition(pool, tuple(opponents)))
    return definitions
