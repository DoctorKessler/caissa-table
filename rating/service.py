"""The rating application service.

Flow: verified match -> pending match -> close period -> Glicko-2 update ->
append-only events + snapshot, all in one transaction.

There is deliberately no API that accepts an engine evaluation, a centipawn
loss, a win probability or an LLM opinion. ``record_verified_match`` is the
only door, and it requires a score in {0, 0.5, 1} and a PGN hash.
"""

from __future__ import annotations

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


def _pool_from_row(row: sqlite3.Row) -> RatingPool:
    return RatingPool(
        row["id"], row["name"], row["time_control"], row["variant"],
        row["algorithm_version"], row["provisional_rd"], row["provisional_games"],
    )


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
    def record_verified_match(self, event: RatedMatchEvent) -> RecordReceipt:
        """Record a verified result; identical repeats are idempotent."""
        if self.store.get_pool(event.pool_id) is None:
            raise UnknownPool(f"pool {event.pool_id} is not registered")
        if self.store.get_opponent(event.pool_id, event.opponent_id) is None:
            raise UnknownOpponent(
                f"opponent {event.opponent_id} is not calibrated in {event.pool_id}"
            )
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
                    self.store.put_snapshot(replace(
                        previous, rating=after.rating, deviation=after.deviation,
                        volatility=after.volatility,
                        periods_played=previous.periods_played + 1,
                        last_period_id=period_id, revision=previous.revision + 1,
                    ))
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
                self.store.put_snapshot(replace(
                    previous, rating=after.rating, deviation=after.deviation,
                    volatility=after.volatility,
                    rated_games=previous.rated_games + len(matches),
                    periods_played=previous.periods_played + 1,
                    last_period_id=period_id, revision=previous.revision + 1,
                ))
                applied += len(matches)
                updated += 1

            try:
                self.store.record_period(pool_id, period_id, closed_at, "glicko2-period-v1")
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

    def is_provisional(self, snapshot: PlayerSnapshot) -> bool:
        row = self.store.get_pool(snapshot.pool_id)
        if row is None:
            raise UnknownPool(f"pool {snapshot.pool_id} is not registered")
        return is_provisional(snapshot, _pool_from_row(row))

    # Replay ----------------------------------------------------------------
    def replay(self, pool_id: str) -> dict[str, PlayerSnapshot]:
        """Regenerate every snapshot from the append-only event ledger."""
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
                snapshots[player_id] = replace(
                    previous, rating=after.rating, deviation=after.deviation,
                    volatility=after.volatility,
                    periods_played=previous.periods_played + 1,
                    last_period_id=period_id, revision=previous.revision + 1,
                )

            for player_id, player_events in by_player.items():
                previous = snapshots.get(player_id) or _initial_snapshot(player_id, pool_id)
                before = Rating(previous.rating, previous.deviation, previous.volatility)
                results = [
                    OpponentResult(opponent_rating(event["opponent_id"]), event["score"])
                    for event in player_events
                ]
                after = update_period(before, results, self.settings)
                snapshots[player_id] = replace(
                    previous, rating=after.rating, deviation=after.deviation,
                    volatility=after.volatility,
                    rated_games=previous.rated_games + len(player_events),
                    periods_played=previous.periods_played + 1,
                    last_period_id=period_id, revision=previous.revision + 1,
                )
        return snapshots

    def verify_ledger(self, pool_id: str) -> LedgerCheck:
        """Recompute and compare; a mismatch means the snapshot cache is stale."""
        replayed = self.replay(pool_id)
        mismatches = []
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
        mismatches.extend(self._event_chain_problems(pool_id))
        return LedgerCheck(not mismatches, tuple(mismatches))

    def _event_chain_problems(self, pool_id: str) -> list[str]:
        """Every event must start exactly where that player's previous one ended."""
        problems: list[str] = []
        current: dict[str, Rating] = {}
        for event in self.store.all_events(pool_id):
            player_id = event["player_id"]
            expected = current.get(player_id, Rating())
            try:
                before = Rating(event["rating_before"], event["deviation_before"],
                                event["volatility_before"])
                after = Rating(event["rating_after"], event["deviation_after"],
                               event["volatility_after"])
            except GlickoError as exc:
                problems.append(
                    f"{player_id}: event {event['event_id']} is not a usable rating ({exc})"
                )
                continue
            if (abs(before.rating - expected.rating) > 1e-6
                    or abs(before.deviation - expected.deviation) > 1e-6
                    or abs(before.volatility - expected.volatility) > 1e-9):
                problems.append(
                    f"{player_id}: event {event['event_id']} starts at "
                    f"{before.rating:.2f} but the ledger ended at {expected.rating:.2f}"
                )
            current[player_id] = after
        return problems

    @staticmethod
    def _snapshot_of(player_id: str, pool_id: str, row: sqlite3.Row | None) -> PlayerSnapshot:
        if row is None:
            return _initial_snapshot(player_id, pool_id)
        return PlayerSnapshot(
            player_id, pool_id, row["rating"], row["deviation"], row["volatility"],
            row["rated_games"], row["periods_played"], row["last_period_id"],
            row["revision"],
        )
