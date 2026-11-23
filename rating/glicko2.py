"""Glicko-2, exactly as specified, with no I/O and no dependencies.

Reference: Mark E. Glickman, "The Glicko-2 system for rating players in
tournaments", https://www.glicko.net/glicko/glicko2.pdf

This module is deliberately pure: no clock, no database, no engine, no model.
A rating comes out of verified results only. Everything else imports from here;
nothing here imports anything else from the project.
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from typing import Sequence

SCALE = 173.7178
DEFAULT_RATING = 1500.0
DEFAULT_DEVIATION = 350.0
DEFAULT_VOLATILITY = 0.06
MIN_DEVIATION = 30.0
MAX_DEVIATION = 350.0


class GlickoError(ValueError):
    """Invalid rating input or a failed numerical guarantee."""


@dataclass(frozen=True)
class Settings:
    tau: float = 0.5
    convergence: float = 1e-6
    max_iterations: int = 100

    def __post_init__(self) -> None:
        if not math.isfinite(self.tau) or self.tau <= 0:
            raise GlickoError("tau must be a positive finite number")
        if not math.isfinite(self.convergence) or self.convergence <= 0:
            raise GlickoError("convergence must be a positive finite number")
        if self.max_iterations < 1:
            raise GlickoError("max_iterations must be at least 1")


@dataclass(frozen=True)
class Rating:
    rating: float = DEFAULT_RATING
    deviation: float = DEFAULT_DEVIATION
    volatility: float = DEFAULT_VOLATILITY

    def __post_init__(self) -> None:
        for name, value in (
            ("rating", self.rating),
            ("deviation", self.deviation),
            ("volatility", self.volatility),
        ):
            if not math.isfinite(value):
                raise GlickoError(f"{name} must be finite")
        if self.deviation <= 0:
            raise GlickoError("deviation must be positive")
        if self.volatility <= 0:
            raise GlickoError("volatility must be positive")

    def inflated(self, periods: float = 1.0) -> Rating:
        """RD grows across rating periods with no games.

        ``periods`` may be fractional: an event-driven pool maps elapsed days to
        missed periods, and one day need not be a whole number of them.
        """
        if (not isinstance(periods, (int, float)) or not math.isfinite(periods)
                or periods < 0):
            raise GlickoError("periods must be a non-negative finite number")
        if periods == 0:
            return self
        phi = self.deviation / SCALE
        phi = math.sqrt(phi**2 + periods * self.volatility**2)
        return Rating(self.rating, _clamp_deviation(phi * SCALE), self.volatility)


@dataclass(frozen=True)
class OpponentResult:
    """One verified result against one rated opponent."""

    opponent: Rating
    score: float  # 1.0 win, 0.5 draw, 0.0 loss

    def __post_init__(self) -> None:
        if not math.isfinite(self.score) or self.score not in (0.0, 0.5, 1.0):
            raise GlickoError("score must be 1.0, 0.5 or 0.0 from a verified game")
        if not math.isfinite(self.opponent.rating):
            raise GlickoError("opponent rating must be finite")


def _clamp_deviation(deviation: float) -> float:
    return min(MAX_DEVIATION, max(MIN_DEVIATION, deviation))


def _g(phi: float) -> float:
    return 1.0 / math.sqrt(1.0 + 3.0 * phi**2 / math.pi**2)


def _expected(mu: float, mu_opponent: float, g: float) -> float:
    exponent = -g * (mu - mu_opponent)
    if exponent > 700:  # exp would overflow; the limit is 0
        return 0.0
    if exponent < -700:  # the limit is 1
        return 1.0
    return 1.0 / (1.0 + math.exp(exponent))


def _new_volatility(
    phi: float, sigma: float, v: float, delta: float, settings: Settings
) -> float:
    """Illinois-algorithm root finder from the Glicko-2 paper (step 5)."""

    anchor = math.log(sigma**2)

    def f(x: float) -> float:
        ex = math.exp(x)
        numerator = ex * (delta**2 - phi**2 - v - ex)
        denominator = 2.0 * (phi**2 + v + ex) ** 2
        return numerator / denominator - (x - anchor) / settings.tau**2

    lower = anchor
    if delta**2 > phi**2 + v:
        upper = math.log(delta**2 - phi**2 - v)
    else:
        k = 1
        while k <= 1000 and f(lower - k * settings.tau) < 0:
            k += 1
        if k > 1000:
            raise GlickoError("volatility bracket did not converge")
        upper = lower - k * settings.tau

    f_lower, f_upper = f(lower), f(upper)
    for _ in range(settings.max_iterations):
        if abs(upper - lower) <= settings.convergence:
            break
        if f_upper == f_lower:
            break
        point = lower + (lower - upper) * f_lower / (f_upper - f_lower)
        f_point = f(point)
        if f_point * f_upper <= 0:
            lower, f_lower = upper, f_upper
        else:
            f_lower /= 2.0
        upper, f_upper = point, f_point
    else:
        raise GlickoError("volatility iteration did not converge")
    if abs(upper - lower) > settings.convergence:
        raise GlickoError("volatility iteration did not converge")
    return math.exp(lower / 2.0)


def update_period(
    player: Rating,
    results: Sequence[OpponentResult],
    settings: Settings | None = None,
) -> Rating:
    """Update one player for one rating period, or return them unchanged."""
    settings = settings or Settings()
    if not results:
        return player

    mu = (player.rating - 1500.0) / SCALE
    phi = player.deviation / SCALE
    sigma = player.volatility

    variance_sum = 0.0
    delta_sum = 0.0
    for result in results:
        mu_opponent = (result.opponent.rating - 1500.0) / SCALE
        phi_opponent = result.opponent.deviation / SCALE
        g = _g(phi_opponent)
        expected = _expected(mu, mu_opponent, g)
        expected = min(1.0 - 1e-12, max(1e-12, expected))
        variance_sum += g**2 * expected * (1.0 - expected)
        delta_sum += g * (result.score - expected)

    if variance_sum <= 0:
        raise GlickoError("no information in the opponent set")
    v = 1.0 / variance_sum
    delta = v * delta_sum
    sigma_new = _new_volatility(phi, sigma, v, delta, settings)

    phi_star = math.sqrt(phi**2 + sigma_new**2)
    phi_new = 1.0 / math.sqrt(1.0 / phi_star**2 + 1.0 / v)
    mu_new = mu + phi_new**2 * delta_sum

    rating = 1500.0 + SCALE * mu_new
    deviation = _clamp_deviation(SCALE * phi_new)
    if not (math.isfinite(rating) and math.isfinite(deviation) and math.isfinite(sigma_new)):
        raise GlickoError("update produced a non-finite rating")
    return Rating(rating, deviation, sigma_new)
