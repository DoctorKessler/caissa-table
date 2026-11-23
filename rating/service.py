"""The rating application service.

Two flows over one append-only ledger:

- interactive: ``rate_verified_match`` stores a result and applies it as its
  own Glicko-2 period in one transaction. The period id is derived from the
  match id, so the game never invents one and a retry cannot apply twice.
  Before the result is applied, the player's RD is inflated for the days since
  their last rated period: with one period per game, an absent player would
  otherwise keep an overconfident RD. The elapsed days are recorded on the event
  so replay and verification reproduce the same inflation.
- batch: ``record_verified_match`` queues a result, then ``close_period``
  applies everything queued for a pool as one named period and inflates the RD
  of players who sat it out.

There is deliberately no API that accepts an engine evaluation, a centipawn
loss, a win probability or an LLM opinion. A rating can only move on a verified
result with a score in {0, 0.5, 1} and a PGN hash.
"""

from __future__ import annotations

import math
import sqlite3
from dataclasses import dataclass, replace
from datetime import datetime, timezone
from typing import Callable, Iterable

from .domain import (
    OpponentCalibration,
    PlayerSnapshot,
    RatedMatchEvent,
    RatingPool,
    is_provisional,
)
from .glicko2 import (
    DEFAULT_DEVIATION,
    DEFAULT_RATING,
    DEFAULT_VOLATILITY,
    GlickoError,
    OpponentResult,
    Rating,
    Settings,
    update_period,
)
from .store import RatingStore

PER_GAME_POLICY_VERSION = "glicko2-per-game-v2"
BATCH_POLICY_VERSION = "glicko2-period-v1"

# One game is one period, so periods have no calendar length. For a returning
# player we treat one day away as one missed period. This is a documented
# convention, not a measured constant: it is the smallest calendar unit and it
# makes a two-week break visibly widen the interval. Change it only with a new
# policy version.
INACTIVITY_PERIOD_DAYS = 1.0


class RatingError(RuntimeError):
    """A rating operation was refused."""


class UnknownPool(RatingError):
    pass


class UnknownOpponent(RatingError):
    pass


class ContradictoryResult(RatingError):
    pass


class PeriodAlreadyClosed(RatingError):
    pass


class LedgerMismatch(RatingError):
    pass


@dataclass(frozen=True)
class RecordReceipt:
    match_id: str
    pool_id: str
    status: str  # "pending" until its period closes, "duplicate" if repeated


@dataclass(frozen=True)
class RatedMatchResult:
    """One verified match applied as its own period, with the resulting rating."""

    match_id: str
    pool_id: str
    player_id: str
    period_id: str
    status: str  # "rated", or "duplicate" when this result was already applied
    snapshot: PlayerSnapshot
    inactivity_days: float = 0.0  # gap applied when this result was first rated


@dataclass(frozen=True)
class PeriodCloseResult:
    pool_id: str
    period_id: str
    matches_applied: int
    players_updated: int
    players_inflated: int


@dataclass(frozen=True)
class LedgerCheck:
    ok: bool
    mismatches: tuple[str, ...]


def _initial_snapshot(player_id: str, pool_id: str) -> PlayerSnapshot:
    return PlayerSnapshot(player_id, pool_id, DEFAULT_RATING, DEFAULT_DEVIATION,
                          DEFAULT_VOLATILITY, 0, 0, None, 0)


def _advanced_snapshot(previous: PlayerSnapshot, after: Rating, *, games: int,
                       period_id: str) -> PlayerSnapshot:
    """Advance one snapshot by a period, keeping every derived field in sync."""
    return replace(
        previous, rating=after.rating, deviation=after.deviation,
        volatility=after.volatility, rated_games=previous.rated_games + games,
        periods_played=previous.periods_played + 1,
        last_period_id=period_id, revision=previous.revision + 1,
    )


def _pool_from_row(row: sqlite3.Row) -> RatingPool:
    return RatingPool(
        row["id"], row["name"], row["time_control"], row["variant"],
        row["algorithm_version"], row["provisional_rd"], row["provisional_games"],
    )


def _utc(value: str) -> datetime:
    try:
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except (AttributeError, ValueError) as exc:
        raise RatingError(f"ledger timestamp {value!r} is not ISO-8601") from exc
    if parsed.tzinfo is None:
        parsed = parsed.replace(tzinfo=timezone.utc)
    return parsed.astimezone(timezone.utc)


def _elapsed_days(previous_closed_at: str, now: str) -> float:
    seconds = (_utc(now) - _utc(previous_closed_at)).total_seconds()
    if not math.isfinite(seconds):
        raise RatingError("elapsed time between rated periods is not finite")
    return max(0.0, seconds / 86400.0)


class RatingService:
    """Deterministic Glicko-2 player ratings over a SQLite ledger."""

    def __init__(
        self,
        store: RatingStore,
        settings: Settings | None = None,
        clock: Callable[[], str] | None = None,
    ) -> None:
        self.store = store
        self.store.initialize()
        self.settings = settings or Settings()
        self._clock = clock or (lambda: datetime.now(timezone.utc).isoformat())

    # Registration ----------------------------------------------------------
    def register_pool(self, pool: RatingPool,
                      opponents: Iterable[OpponentCalibration]) -> None:
        """Register a pool and its frozen opponent calibrations."""
        with self.store.transaction():
            self.store.add_pool(pool)
            for opponent in opponents:
                if opponent.pool_id != pool.id:
                    raise RatingError(
                        f"opponent {opponent.opponent_id} belongs to {opponent.pool_id}, "
                        f"not {pool.id}"
                    )
                self.store.add_opponent(opponent)

    # Matches ---------------------------------------------------------------
    def _require_registered(self, event: RatedMatchEvent) -> RatingPool:
        row = self.store.get_pool(event.pool_id)
        if row is None:
            raise UnknownPool(f"pool {event.pool_id} is not registered")
        if self.store.get_opponent(event.pool_id, event.opponent_id) is None:
            raise UnknownOpponent(
                f"opponent {event.opponent_id} is not calibrated in {event.pool_id}"
            )
        return _pool_from_row(row)

    def rate_verified_match(self, event: RatedMatchEvent) -> RatedMatchResult:
        """Record one verified result and rate it as its own Glicko-2 period.

        The period id is derived from the match id (``match-<match_id>``), so a
        caller never invents one. The match row, period row, event and snapshot
        commit together, so a crash cannot leave a half-rated game. An already
        applied result returns ``status="duplicate"`` with the current snapshot,
        the gap recorded on its original event, and applies nothing.

        The player's RD is first inflated for the days since their last rated
        period (``inactivity_days``), using Glicko-2's per-period RD growth.
        The inflation and the result are applied in the same transaction.

        Raises ``UnknownPool`` or ``UnknownOpponent`` when the pool is not
        configured, ``ContradictoryResult`` when the same match id arrives with
        a different result, and ``RatingError`` when the derived period id is
        already taken by an unrelated period.
        """
        pool = self._require_registered(event)

        existing = self.store.get_match(event.match_id)
        if existing is not None:
            self._existing_receipt(existing, event)
            applied = self.store.get_event(
                event.match_id, event.player_id, event.pool_id
            )
            if applied is not None:
                return self._rated_result(
                    event, applied["period_id"], "duplicate",
                    float(applied["inactivity_days"]),
                )

        period_id = f"match-{event.match_id}"
        closed_at = self._clock()
        applied_days = 0.0
        with self.store.transaction():
            # Re-checked under the write lock: a concurrent retry must not apply
            # the same game twice.
            existing = self.store.get_match(event.match_id)
            if existing is not None:
                self._existing_receipt(existing, event)
            applied = self.store.get_event(
                event.match_id, event.player_id, event.pool_id
            )
            if applied is not None:
                status, result_period = "duplicate", applied["period_id"]
                applied_days = float(applied["inactivity_days"])
            else:
                if existing is None:
                    self.store.insert_match(event)
                if self.store.period_exists(event.pool_id, period_id):
                    raise RatingError(
                        f"period {period_id!r} already exists without match "
                        f"{event.match_id!r}; choose a different match id"
                    )
                previous = self.get_snapshot(event.player_id, event.pool_id)
                applied_days = self._apply_one(
                    event, pool, period_id, previous, closed_at
                )
                status, result_period = "rated", period_id
        return self._rated_result(event, result_period, status, applied_days)

    def _apply_one(self, event: RatedMatchEvent, pool: RatingPool, period_id: str,
                   previous: PlayerSnapshot, closed_at: str) -> float:
        """Apply one match as one period; return the inactivity days inflated."""
        inactivity_days = 0.0
        if previous.last_period_id is not None:
            last_period = self.store.get_period(event.pool_id, previous.last_period_id)
            if last_period is None:
                raise LedgerMismatch(
                    f"snapshot for {event.player_id} points at missing period "
                    f"{previous.last_period_id!r} in {event.pool_id}"
                )
            inactivity_days = _elapsed_days(last_period["closed_at"], closed_at)
        before = Rating(
            previous.rating, previous.deviation, previous.volatility
        ).inflated(inactivity_days / INACTIVITY_PERIOD_DAYS)
        # Re-read under the write lock: calibration rows are frozen by
        # convention, not by a trigger, so the earlier check can go stale.
        opponent = self.store.get_opponent(event.pool_id, event.opponent_id)
        if opponent is None:
            raise UnknownOpponent(
                f"opponent {event.opponent_id} is not calibrated in {event.pool_id}"
            )
        after = update_period(
            before,
            [OpponentResult(
                Rating(opponent["rating"], opponent["deviation"]), event.score
            )],
            self.settings,
        )
        self.store.insert_event(
            match_id=event.match_id, player_id=event.player_id,
            pool_id=event.pool_id, opponent_id=event.opponent_id,
            score=event.score, period_id=period_id, before=before, after=after,
            algorithm_version=pool.algorithm_version, created_at=closed_at,
            inactivity_days=inactivity_days,
        )
        self.store.put_snapshot(
            _advanced_snapshot(previous, after, games=1, period_id=period_id)
        )
        self.store.record_period(
            event.pool_id, period_id, closed_at, PER_GAME_POLICY_VERSION
        )
        return inactivity_days

    def _rated_result(self, event: RatedMatchEvent, period_id: str,
                      status: str, inactivity_days: float = 0.0) -> RatedMatchResult:
        return RatedMatchResult(
            event.match_id, event.pool_id, event.player_id, period_id, status,
            self.get_snapshot(event.player_id, event.pool_id), inactivity_days,
        )

    def record_verified_match(self, event: RatedMatchEvent) -> RecordReceipt:
        """Queue a verified result; it applies at the next ``close_period``."""
        self._require_registered(event)
        existing = self.store.get_match(event.match_id)
        if existing is not None:
            return self._existing_receipt(existing, event)
        try:
            with self.store.transaction():
                self.store.insert_match(event)
        except sqlite3.IntegrityError:
            existing = self.store.get_match(event.match_id)
            if existing is None:
                raise RatingError("match insert failed without a row to read back")
            return self._existing_receipt(existing, event)
        return RecordReceipt(event.match_id, event.pool_id, "pending")

    @staticmethod
    def _existing_receipt(existing: sqlite3.Row, event: RatedMatchEvent) -> RecordReceipt:
        same = (
            existing["pool_id"] == event.pool_id
            and existing["player_id"] == event.player_id
            and existing["opponent_id"] == event.opponent_id
            and abs(existing["score"] - event.score) < 1e-9
            and existing["pgn_sha256"] == event.pgn_sha256
        )
        if not same:
            raise ContradictoryResult(
                f"match {event.match_id} already recorded with a different result"
            )
        return RecordReceipt(event.match_id, event.pool_id, "duplicate")

    # Periods ---------------------------------------------------------------
    def close_period(self, pool_id: str, period_id: str) -> PeriodCloseResult:
        """Apply every pending match in one Glicko-2 period, atomically."""
        pool_row = self.store.get_pool(pool_id)
        if pool_row is None:
            raise UnknownPool(f"pool {pool_id} is not registered")
        pool = _pool_from_row(pool_row)
        closed_at = self._clock()

        with self.store.transaction():
            # Re-checked inside the write transaction: two processes closing the
            # same period must not both apply it.
            if self.store.period_exists(pool_id, period_id):
                raise PeriodAlreadyClosed(
                    f"period {period_id} is already closed in {pool_id}"
                )
            pending = self.store.pending_matches(pool_id)
            by_player: dict[str, list[sqlite3.Row]] = {}
            for match in pending:
                by_player.setdefault(match["player_id"], []).append(match)
            stored = {row["player_id"]: row for row in self.store.snapshots(pool_id)}
            applied = updated = inflated = 0

            for player_id in sorted(set(stored) | set(by_player)):
                previous = self._snapshot_of(player_id, pool_id, stored.get(player_id))
                matches = by_player.get(player_id, [])
                before = Rating(previous.rating, previous.deviation, previous.volatility)

                if not matches:
                    if player_id not in stored:
                        continue
                    after = before.inflated(1)
                    self.store.put_snapshot(
                        _advanced_snapshot(previous, after, games=0, period_id=period_id)
                    )
                    inflated += 1
                    continue

                results = []
                for match in matches:
                    opponent = self.store.get_opponent(pool_id, match["opponent_id"])
                    if opponent is None:
                        raise UnknownOpponent(
                            f"opponent {match['opponent_id']} is not calibrated in {pool_id}"
                        )
                    results.append(OpponentResult(
                        Rating(opponent["rating"], opponent["deviation"]), match["score"]
                    ))
                after = update_period(before, results, self.settings)
                for match in matches:
                    self.store.insert_event(
                        match_id=match["match_id"], player_id=player_id, pool_id=pool_id,
                        opponent_id=match["opponent_id"], score=match["score"],
                        period_id=period_id, before=before, after=after,
                        algorithm_version=pool.algorithm_version, created_at=closed_at,
                    )
                self.store.put_snapshot(
                    _advanced_snapshot(previous, after, games=len(matches),
                                       period_id=period_id)
                )
                applied += len(matches)
                updated += 1

            try:
                self.store.record_period(pool_id, period_id, closed_at,
                                         BATCH_POLICY_VERSION)
            except sqlite3.IntegrityError as exc:
                raise PeriodAlreadyClosed(
                    f"period {period_id} was closed concurrently in {pool_id}"
                ) from exc
        return PeriodCloseResult(pool_id, period_id, applied, updated, inflated)

    # Reads -----------------------------------------------------------------
    def get_snapshot(self, player_id: str, pool_id: str) -> PlayerSnapshot:
        if self.store.get_pool(pool_id) is None:
            raise UnknownPool(
                f"pool {pool_id} is not registered; register the pool before reading a rating"
            )
        row = self.store.get_snapshot(player_id, pool_id)
        if row is None:
            return _initial_snapshot(player_id, pool_id)
        return self._snapshot_of(player_id, pool_id, row)

    def last_inactivity_days(self, player_id: str, pool_id: str) -> float | None:
        """Days of RD inflation applied before the player's latest rated game.

        Returns ``None`` when the player has no rated game in the pool. This is
        the gap recorded on the most recent event, not live time since the last
        game: an idle period does not create an event.
        """
        if self.store.get_pool(pool_id) is None:
            raise UnknownPool(f"pool {pool_id} is not registered")
        event = self.store.last_event(player_id, pool_id)
        return None if event is None else float(event["inactivity_days"])

    def is_provisional(self, snapshot: PlayerSnapshot) -> bool:
        row = self.store.get_pool(snapshot.pool_id)
        if row is None:
            raise UnknownPool(f"pool {snapshot.pool_id} is not registered")
        return is_provisional(snapshot, _pool_from_row(row))

    # Replay ----------------------------------------------------------------
    def replay(self, pool_id: str) -> dict[str, PlayerSnapshot]:
        """Regenerate every snapshot from the append-only event ledger."""
        return self._replay(pool_id)[0]

    def _replay(self, pool_id: str) -> tuple[dict[str, PlayerSnapshot], list[str]]:
        """Replay periods and check every recorded event against the recomputation."""
        opponents = {
            row["opponent_id"]: Rating(row["rating"], row["deviation"])
            for row in self.store.opponents(pool_id)
        }

        def opponent_rating(opponent_id: str) -> Rating:
            try:
                return opponents[opponent_id]
            except KeyError:
                raise UnknownOpponent(
                    f"opponent {opponent_id} is not calibrated in {pool_id}"
                ) from None

        snapshots: dict[str, PlayerSnapshot] = {}
        problems: list[str] = []
        for period in self.store.periods(pool_id):
            period_id = period["period_id"]
            events = self.store.events_for_period(pool_id, period_id)
            by_player: dict[str, list[sqlite3.Row]] = {}
            for event in events:
                by_player.setdefault(event["player_id"], []).append(event)

            for player_id in sorted(snapshots):
                if player_id in by_player:
                    continue
                previous = snapshots[player_id]
                after = Rating(previous.rating, previous.deviation,
                               previous.volatility).inflated(1)
                snapshots[player_id] = _advanced_snapshot(
                    previous, after, games=0, period_id=period_id
                )

            for player_id, player_events in by_player.items():
                previous = snapshots.get(player_id) or _initial_snapshot(player_id, pool_id)
                try:
                    inactivity_days = max(
                        float(event["inactivity_days"] or 0.0)
                        for event in player_events
                    )
                except (TypeError, ValueError):
                    inactivity_days = 0.0
                    problems.append(
                        f"{player_id}: period {period_id} has an unusable inactivity_days"
                    )
                if not math.isfinite(inactivity_days) or inactivity_days < 0:
                    inactivity_days = 0.0
                    problems.append(
                        f"{player_id}: period {period_id} has a negative or non-finite "
                        "inactivity_days"
                    )
                before = Rating(
                    previous.rating, previous.deviation, previous.volatility
                ).inflated(inactivity_days / INACTIVITY_PERIOD_DAYS)
                results = [
                    OpponentResult(opponent_rating(event["opponent_id"]), event["score"])
                    for event in player_events
                ]
                after = update_period(before, results, self.settings)
                for event in player_events:
                    self._check_event_rating(player_id, event, before, after, problems)
                snapshots[player_id] = _advanced_snapshot(
                    previous, after, games=len(player_events),
                    period_id=period_id
                )
        return snapshots, problems

    @staticmethod
    def _same_rating(recorded: Rating, expected: Rating) -> bool:
        return (
            abs(recorded.rating - expected.rating) <= 1e-6
            and abs(recorded.deviation - expected.deviation) <= 1e-6
            and abs(recorded.volatility - expected.volatility) <= 1e-9
        )

    @classmethod
    def _check_event_rating(cls, player_id: str, event: sqlite3.Row,
                            before: Rating, after: Rating,
                            problems: list[str]) -> None:
        try:
            recorded_before = Rating(
                event["rating_before"], event["deviation_before"],
                event["volatility_before"],
            )
            recorded_after = Rating(
                event["rating_after"], event["deviation_after"],
                event["volatility_after"],
            )
        except GlickoError as exc:
            problems.append(
                f"{player_id}: event {event['event_id']} is not a usable rating ({exc})"
            )
            return
        if not cls._same_rating(recorded_before, before):
            problems.append(
                f"{player_id}: event {event['event_id']} starts at "
                f"{recorded_before.rating:.2f}/{recorded_before.deviation:.2f} "
                f"but replay produces {before.rating:.2f}/{before.deviation:.2f}"
            )
        if not cls._same_rating(recorded_after, after):
            problems.append(
                f"{player_id}: event {event['event_id']} ends at "
                f"{recorded_after.rating:.2f}/{recorded_after.deviation:.2f} "
                f"but replay produces {after.rating:.2f}/{after.deviation:.2f}"
            )

    def verify_ledger(self, pool_id: str) -> LedgerCheck:
        """Recompute and compare; a mismatch means the snapshot cache is stale."""
        replayed, problems = self._replay(pool_id)
        mismatches = list(problems)
        stored = {row["player_id"]: row for row in self.store.snapshots(pool_id)}
        for player_id in sorted(set(replayed) | set(stored)):
            expected = replayed.get(player_id)
            row = stored.get(player_id)
            if expected is None or row is None:
                mismatches.append(f"{player_id}: present in one side only")
                continue
            if (abs(expected.rating - row["rating"]) > 1e-6
                    or abs(expected.deviation - row["deviation"]) > 1e-6
                    or abs(expected.volatility - row["volatility"]) > 1e-9
                    or expected.rated_games != row["rated_games"]
                    or expected.periods_played != row["periods_played"]
                    or expected.last_period_id != row["last_period_id"]):
                mismatches.append(
                    f"{player_id}: stored {row['rating']:.2f}/{row['deviation']:.2f} "
                    f"vs replay {expected.rating:.2f}/{expected.deviation:.2f}"
                )
        return LedgerCheck(not mismatches, tuple(mismatches))

    @staticmethod
    def _snapshot_of(player_id: str, pool_id: str, row: sqlite3.Row | None) -> PlayerSnapshot:
        if row is None:
            return _initial_snapshot(player_id, pool_id)
        return PlayerSnapshot(
            player_id, pool_id, row["rating"], row["deviation"], row["volatility"],
            row["rated_games"], row["periods_played"], row["last_period_id"],
            row["revision"],
        )
