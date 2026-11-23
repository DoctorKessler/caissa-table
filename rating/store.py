"""SQLite persistence for the rating ledger.

The ledger is append-only: triggers reject UPDATE and DELETE on ``rating_events``
and ``rating_matches``. Snapshots are a read cache that can be regenerated from
the events, so a crash can never leave a half-written rating.
"""

from __future__ import annotations

import sqlite3
from contextlib import contextmanager
from pathlib import Path
from typing import Iterator

from .domain import OpponentCalibration, RatingPool

SCHEMA = """
CREATE TABLE IF NOT EXISTS rating_pools(
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  time_control TEXT NOT NULL,
  variant TEXT NOT NULL,
  algorithm_version TEXT NOT NULL,
  provisional_rd REAL NOT NULL,
  provisional_games INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS opponent_calibrations(
  pool_id TEXT NOT NULL,
  opponent_id TEXT NOT NULL,
  build_id TEXT NOT NULL,
  rating REAL NOT NULL,
  deviation REAL NOT NULL,
  games INTEGER NOT NULL,
  source_experiment TEXT NOT NULL,
  calibrated_at TEXT NOT NULL,
  protocol_version TEXT NOT NULL,
  PRIMARY KEY(pool_id, opponent_id),
  FOREIGN KEY(pool_id) REFERENCES rating_pools(id)
);
CREATE TABLE IF NOT EXISTS rating_matches(
  match_id TEXT PRIMARY KEY,
  pool_id TEXT NOT NULL,
  player_id TEXT NOT NULL,
  opponent_id TEXT NOT NULL,
  score REAL NOT NULL,
  termination TEXT NOT NULL,
  pgn_sha256 TEXT NOT NULL,
  completed_at TEXT NOT NULL,
  eligibility_policy_version TEXT NOT NULL,
  FOREIGN KEY(pool_id) REFERENCES rating_pools(id)
);
CREATE TABLE IF NOT EXISTS rating_periods(
  pool_id TEXT NOT NULL,
  period_id TEXT NOT NULL,
  closed_at TEXT NOT NULL,
  policy_version TEXT NOT NULL,
  PRIMARY KEY(pool_id, period_id)
);
CREATE TABLE IF NOT EXISTS rating_events(
  event_id INTEGER PRIMARY KEY AUTOINCREMENT,
  match_id TEXT NOT NULL,
  player_id TEXT NOT NULL,
  pool_id TEXT NOT NULL,
  opponent_id TEXT NOT NULL,
  score REAL NOT NULL,
  period_id TEXT NOT NULL,
  rating_before REAL NOT NULL,
  deviation_before REAL NOT NULL,
  volatility_before REAL NOT NULL,
  rating_after REAL NOT NULL,
  deviation_after REAL NOT NULL,
  volatility_after REAL NOT NULL,
  inactivity_days REAL NOT NULL DEFAULT 0,
  algorithm_version TEXT NOT NULL,
  created_at TEXT NOT NULL,
  UNIQUE(match_id, player_id, pool_id)
);
CREATE TABLE IF NOT EXISTS rating_snapshots(
  player_id TEXT NOT NULL,
  pool_id TEXT NOT NULL,
  rating REAL NOT NULL,
  deviation REAL NOT NULL,
  volatility REAL NOT NULL,
  rated_games INTEGER NOT NULL,
  periods_played INTEGER NOT NULL,
  last_period_id TEXT,
  revision INTEGER NOT NULL,
  PRIMARY KEY(player_id, pool_id)
);
CREATE TRIGGER IF NOT EXISTS rating_events_no_update
BEFORE UPDATE ON rating_events BEGIN
  SELECT RAISE(ABORT, 'rating_events is append-only');
END;
CREATE TRIGGER IF NOT EXISTS rating_events_no_delete
BEFORE DELETE ON rating_events BEGIN
  SELECT RAISE(ABORT, 'rating_events is append-only');
END;
CREATE TRIGGER IF NOT EXISTS rating_matches_no_update
BEFORE UPDATE ON rating_matches BEGIN
  SELECT RAISE(ABORT, 'rating_matches is immutable');
END;
CREATE TRIGGER IF NOT EXISTS rating_matches_no_delete
BEFORE DELETE ON rating_matches BEGIN
  SELECT RAISE(ABORT, 'rating_matches is immutable');
END;
"""


class StoreError(RuntimeError):
    """Persistence-level failure that the caller must not swallow."""


class RatingStore:
    """A single SQLite connection. Use one instance per thread or process."""

    def __init__(self, path: str | Path = "data/rating.sqlite3") -> None:
        self.path = Path(path)
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self.connection = sqlite3.connect(self.path, timeout=10.0, isolation_level=None)
        self.connection.row_factory = sqlite3.Row
        self.connection.execute("PRAGMA foreign_keys = ON")
        self.connection.execute("PRAGMA journal_mode = WAL")
        self.connection.execute("PRAGMA busy_timeout = 10000")

    def initialize(self) -> None:
        self.connection.executescript(SCHEMA)
        # Ledgers created before inactivity was modelled lack the column; the
        # default says those events had no measured gap, which replays exactly.
        columns = {
            row["name"]
            for row in self.connection.execute("PRAGMA table_info(rating_events)")
        }
        if "inactivity_days" not in columns:
            self.connection.execute(
                "ALTER TABLE rating_events "
                "ADD COLUMN inactivity_days REAL NOT NULL DEFAULT 0"
            )

    def close(self) -> None:
        self.connection.close()

    @contextmanager
    def transaction(self) -> Iterator[sqlite3.Connection]:
        self.connection.execute("BEGIN IMMEDIATE")
        try:
            yield self.connection
        except Exception:
            self.connection.execute("ROLLBACK")
            raise
        else:
            self.connection.execute("COMMIT")

    # Pools -----------------------------------------------------------------
    def add_pool(self, pool: RatingPool) -> None:
        existing = self.get_pool(pool.id)
        if existing is not None:
            same = (
                existing["name"] == pool.name
                and existing["time_control"] == pool.time_control
                and existing["variant"] == pool.variant
                and existing["algorithm_version"] == pool.algorithm_version
                and abs(existing["provisional_rd"] - pool.provisional_rd) < 1e-9
                and existing["provisional_games"] == pool.provisional_games
            )
            if not same:
                raise StoreError(
                    f"pool {pool.id} is already registered with different settings; "
                    "a live pool's variant, algorithm and provisional thresholds are "
                    "part of its ratings, so register a new pool id instead"
                )
            return
        self.connection.execute(
            "INSERT INTO rating_pools VALUES (?,?,?,?,?,?,?)",
            (pool.id, pool.name, pool.time_control, pool.variant,
             pool.algorithm_version, pool.provisional_rd, pool.provisional_games),
        )

    def get_pool(self, pool_id: str) -> sqlite3.Row | None:
        return self.connection.execute(
            "SELECT * FROM rating_pools WHERE id = ?", (pool_id,)
        ).fetchone()

    def add_opponent(self, opponent: OpponentCalibration) -> None:
        existing = self.get_opponent(opponent.pool_id, opponent.opponent_id)
        if existing is not None:
            same = (
                existing["build_id"] == opponent.build_id
                and abs(existing["rating"] - opponent.rating) < 1e-9
                and abs(existing["deviation"] - opponent.deviation) < 1e-9
                and existing["protocol_version"] == opponent.protocol_version
            )
            if not same:
                raise StoreError(
                    f"opponent {opponent.opponent_id} is frozen in {opponent.pool_id}; "
                    "publish a new opponent id instead of overwriting its calibration"
                )
            return
        self.connection.execute(
            "INSERT INTO opponent_calibrations VALUES (?,?,?,?,?,?,?,?,?)",
            (opponent.pool_id, opponent.opponent_id, opponent.build_id, opponent.rating,
             opponent.deviation, opponent.games, opponent.source_experiment,
             opponent.calibrated_at, opponent.protocol_version),
        )

    def get_opponent(self, pool_id: str, opponent_id: str) -> sqlite3.Row | None:
        return self.connection.execute(
            "SELECT * FROM opponent_calibrations WHERE pool_id = ? AND opponent_id = ?",
            (pool_id, opponent_id),
        ).fetchone()

    def opponents(self, pool_id: str) -> list[sqlite3.Row]:
        return self.connection.execute(
            "SELECT * FROM opponent_calibrations WHERE pool_id = ? ORDER BY opponent_id",
            (pool_id,),
        ).fetchall()

    # Matches ---------------------------------------------------------------
    def get_match(self, match_id: str) -> sqlite3.Row | None:
        return self.connection.execute(
            "SELECT * FROM rating_matches WHERE match_id = ?", (match_id,)
        ).fetchone()

    def insert_match(self, event) -> None:
        self.connection.execute(
            "INSERT INTO rating_matches VALUES (?,?,?,?,?,?,?,?,?)",
            (event.match_id, event.pool_id, event.player_id, event.opponent_id,
             event.score, event.termination, event.pgn_sha256, event.completed_at,
             event.eligibility_policy_version),
        )

    def pending_matches(self, pool_id: str) -> list[sqlite3.Row]:
        return self.connection.execute(
            """SELECT m.* FROM rating_matches m
               LEFT JOIN rating_events e
                 ON e.match_id = m.match_id
                AND e.pool_id = m.pool_id
                AND e.player_id = m.player_id
               WHERE m.pool_id = ? AND e.match_id IS NULL
               ORDER BY m.completed_at, m.match_id""",
            (pool_id,),
        ).fetchall()

    # Periods ---------------------------------------------------------------
    def period_exists(self, pool_id: str, period_id: str) -> bool:
        return self.connection.execute(
            "SELECT 1 FROM rating_periods WHERE pool_id = ? AND period_id = ?",
            (pool_id, period_id),
        ).fetchone() is not None

    def record_period(self, pool_id: str, period_id: str, closed_at: str,
                      policy_version: str) -> None:
        self.connection.execute(
            "INSERT INTO rating_periods VALUES (?,?,?,?)",
            (pool_id, period_id, closed_at, policy_version),
        )

    def periods(self, pool_id: str) -> list[sqlite3.Row]:
        return self.connection.execute(
            "SELECT * FROM rating_periods WHERE pool_id = ? ORDER BY rowid", (pool_id,)
        ).fetchall()

    def get_period(self, pool_id: str, period_id: str) -> sqlite3.Row | None:
        return self.connection.execute(
            "SELECT * FROM rating_periods WHERE pool_id = ? AND period_id = ?",
            (pool_id, period_id),
        ).fetchone()

    # Events and snapshots --------------------------------------------------
    def insert_event(self, *, match_id: str, player_id: str, pool_id: str,
                     opponent_id: str, score: float, period_id: str,
                     before, after, algorithm_version: str, created_at: str,
                     inactivity_days: float = 0.0) -> None:
        self.connection.execute(
            """INSERT INTO rating_events(
                 match_id, player_id, pool_id, opponent_id, score, period_id,
                 rating_before, deviation_before, volatility_before,
                 rating_after, deviation_after, volatility_after,
                 inactivity_days, algorithm_version, created_at)
               VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)""",
            (match_id, player_id, pool_id, opponent_id, score, period_id,
             before.rating, before.deviation, before.volatility,
             after.rating, after.deviation, after.volatility,
             inactivity_days, algorithm_version, created_at),
        )

    def get_event(self, match_id: str, player_id: str,
                  pool_id: str) -> sqlite3.Row | None:
        return self.connection.execute(
            """SELECT * FROM rating_events
               WHERE match_id = ? AND player_id = ? AND pool_id = ?""",
            (match_id, player_id, pool_id),
        ).fetchone()

    def last_event(self, player_id: str, pool_id: str) -> sqlite3.Row | None:
        """Most recently applied event for a player in a pool, or None."""
        return self.connection.execute(
            "SELECT * FROM rating_events WHERE player_id = ? AND pool_id = ? "
            "ORDER BY event_id DESC LIMIT 1",
            (player_id, pool_id),
        ).fetchone()

    def events_for_period(self, pool_id: str, period_id: str) -> list[sqlite3.Row]:
        return self.connection.execute(
            "SELECT * FROM rating_events WHERE pool_id = ? AND period_id = ? ORDER BY event_id",
            (pool_id, period_id),
        ).fetchall()

    def all_events(self, pool_id: str) -> list[sqlite3.Row]:
        return self.connection.execute(
            "SELECT * FROM rating_events WHERE pool_id = ? ORDER BY event_id", (pool_id,)
        ).fetchall()

    def get_snapshot(self, player_id: str, pool_id: str) -> sqlite3.Row | None:
        return self.connection.execute(
            "SELECT * FROM rating_snapshots WHERE player_id = ? AND pool_id = ?",
            (player_id, pool_id),
        ).fetchone()

    def snapshots(self, pool_id: str) -> list[sqlite3.Row]:
        return self.connection.execute(
            "SELECT * FROM rating_snapshots WHERE pool_id = ? ORDER BY player_id", (pool_id,)
        ).fetchall()

    def put_snapshot(self, snapshot) -> None:
        self.connection.execute(
            """INSERT INTO rating_snapshots(
                 player_id, pool_id, rating, deviation, volatility,
                 rated_games, periods_played, last_period_id, revision)
               VALUES (?,?,?,?,?,?,?,?,?)
               ON CONFLICT(player_id, pool_id) DO UPDATE SET
                 rating=excluded.rating, deviation=excluded.deviation,
                 volatility=excluded.volatility, rated_games=excluded.rated_games,
                 periods_played=excluded.periods_played,
                 last_period_id=excluded.last_period_id, revision=excluded.revision""",
            (snapshot.player_id, snapshot.pool_id, snapshot.rating, snapshot.deviation,
             snapshot.volatility, snapshot.rated_games, snapshot.periods_played,
             snapshot.last_period_id, snapshot.revision),
        )
