"""Typed records for the player rating domain.

Nothing here reads a clock, a database, an engine or a model. A rating is a
function of verified match results only; the types make an engine score or an
LLM judgement impossible to pass off as one.
"""

from __future__ import annotations

import math
import re
from dataclasses import dataclass

SHA256_HEX = re.compile(r"^[0-9a-f]{64}$")
VALID_SCORES = (0.0, 0.5, 1.0)


class DomainError(ValueError):
    """A record violates a rating invariant."""


def _require_text(value: str, field: str) -> None:
    if not isinstance(value, str) or not value.strip():
        raise DomainError(f"{field} must be a non-empty string")


def _require_finite(value: float, field: str) -> None:
    if not isinstance(value, (int, float)) or not math.isfinite(value):
        raise DomainError(f"{field} must be a finite number")


@dataclass(frozen=True, slots=True)
class RatingPool:
    """A named ladder. Separate pools never update each other."""

    id: str
    name: str
    time_control: str
    variant: str = "standard"
    algorithm_version: str = "glicko2-1"
    provisional_rd: float = 110.0
    provisional_games: int = 10

    def __post_init__(self) -> None:
        for name in ("id", "name", "time_control", "variant", "algorithm_version"):
            _require_text(getattr(self, name), name)
        _require_finite(self.provisional_rd, "provisional_rd")
        if self.provisional_rd <= 0:
            raise DomainError("provisional_rd must be positive")
        if not isinstance(self.provisional_games, int) or self.provisional_games < 0:
            raise DomainError("provisional_games must be a non-negative integer")


@dataclass(frozen=True, slots=True)
class OpponentCalibration:
    """A frozen opponent build, rated on the engine calibration pool.

    ``deviation`` is a Glicko-2 RD derived from the measured confidence
    interval (``(high - low) / 4``). It is never zero: the opponent's strength
    is uncertain and the update must account for that.
    """

    pool_id: str
    opponent_id: str
    build_id: str
    rating: float
    deviation: float
    games: int
    source_experiment: str
    calibrated_at: str
    protocol_version: str = "calibration-1"

    def __post_init__(self) -> None:
        for name in ("pool_id", "opponent_id", "build_id", "source_experiment",
                     "calibrated_at", "protocol_version"):
            _require_text(getattr(self, name), name)
        _require_finite(self.rating, "rating")
        _require_finite(self.deviation, "deviation")
        if self.deviation <= 0:
            raise DomainError("deviation must be positive; an opponent is never certain")
        if not isinstance(self.games, int) or self.games < 0:
            raise DomainError("games must be a non-negative integer")

    @classmethod
    def from_interval(
        cls,
        *,
        pool_id: str,
        opponent_id: str,
        build_id: str,
        rating: float,
        ci95: tuple[float, float],
        games: int,
        source_experiment: str,
        calibrated_at: str,
        protocol_version: str = "calibration-1",
    ) -> "OpponentCalibration":
        """Build from a measured 95% interval; RD is a quarter of its width."""
        low, high = ci95
        if not (math.isfinite(low) and math.isfinite(high)) or high < low:
            raise DomainError("ci95 must be an ordered pair of finite numbers")
        if not low <= rating <= high:
            raise DomainError(
                f"rating {rating:g} is outside its own ci95 {[low, high]}; "
                "a measured value must lie inside the interval that measures it"
            )
        deviation = max(30.0, (high - low) / 4.0)
        return cls(pool_id, opponent_id, build_id, rating, deviation, games,
                   source_experiment, calibrated_at, protocol_version)


@dataclass(frozen=True, slots=True)
class RatedMatchEvent:
    """One verified, unique result. This is the only way a rating can move."""

    match_id: str
    pool_id: str
    player_id: str
    opponent_id: str
    score: float
    termination: str
    pgn_sha256: str
    completed_at: str
    eligibility_policy_version: str
    rated: bool = True

    def __post_init__(self) -> None:
        for name in ("match_id", "pool_id", "player_id", "opponent_id",
                     "termination", "completed_at", "eligibility_policy_version"):
            _require_text(getattr(self, name), name)
        _require_finite(self.score, "score")
        if self.score not in VALID_SCORES:
            raise DomainError(
                "score must be 1.0, 0.5 or 0.0 from a verified game; "
                "engine evaluations and win probabilities are not results"
            )
        if not SHA256_HEX.match(self.pgn_sha256):
            raise DomainError("pgn_sha256 must be 64 lowercase hex characters")
        if not self.rated:
            raise DomainError("an unrated match cannot enter the rating ledger")


@dataclass(frozen=True, slots=True)
class PlayerSnapshot:
    """A player's rating at a point in the ledger."""

    player_id: str
    pool_id: str
    rating: float
    deviation: float
    volatility: float
    rated_games: int
    periods_played: int
    last_period_id: str | None
    revision: int

    @property
    def interval95(self) -> tuple[float, float]:
        return (self.rating - 2.0 * self.deviation, self.rating + 2.0 * self.deviation)


def is_provisional(snapshot: PlayerSnapshot, pool: RatingPool) -> bool:
    """Provisional until enough games and a tight enough RD have accumulated."""
    return snapshot.rated_games < pool.provisional_games or snapshot.deviation > pool.provisional_rd
