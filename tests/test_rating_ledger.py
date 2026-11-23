"""Ledger edge cases: frozen configuration, honest reads, tamper detection."""

from __future__ import annotations

import sqlite3

import pytest

from rating.domain import (
    DomainError,
    OpponentCalibration,
    RatedMatchEvent,
    RatingPool,
)
from rating.pools import PoolConfigError, load_pools
from rating.service import RatingService, UnknownPool
from rating.store import RatingStore, StoreError

POOL = RatingPool("p", "Test pool", "fixed nodes")
OPPONENT = OpponentCalibration(
    "p", "bot", "build-1", 2000.0, 35.0, 100, "exp-1", "2026-11-23"
)


def digest(n: int) -> str:
    return f"{n:064x}"


# The rating_events table exactly as it shipped before inactivity was modelled.
# Frozen on purpose: a migration test must start from the historical schema,
# not from today's schema with the new column removed, or it only proves that
# today's column can be dropped and added back.
PRE_INACTIVITY_EVENTS_SCHEMA = """
CREATE TABLE rating_events(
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
  algorithm_version TEXT NOT NULL,
  created_at TEXT NOT NULL,
  UNIQUE(match_id, player_id, pool_id)
)
"""


def event_columns(connection: sqlite3.Connection) -> set[str]:
    return {row[1] for row in connection.execute("PRAGMA table_info(rating_events)")}


def match(match_id: str, **overrides) -> RatedMatchEvent:
    values = dict(
        match_id=match_id, pool_id="p", player_id="alice", opponent_id="bot",
        score=1.0, termination="checkmate", pgn_sha256=digest(1),
        completed_at="2026-11-23T10:00:00+00:00",
        eligibility_policy_version="rated-v1",
    )
    values.update(overrides)
    return RatedMatchEvent(**values)


def service_at(tmp_path, pool: RatingPool = POOL, opponents=(OPPONENT,)):
    store = RatingStore(tmp_path / "rating.sqlite3")
    service = RatingService(store)
    service.register_pool(pool, opponents)
    return service, store


def test_pool_registration_is_idempotent_but_its_settings_are_frozen(tmp_path):
    service, _ = service_at(tmp_path)
    service.register_pool(POOL, (OPPONENT,))  # identical: a no-op

    for changed in (
        RatingPool("p", "Test pool", "fixed nodes", provisional_games=3),
        RatingPool("p", "Test pool", "fixed nodes", provisional_rd=60.0),
        RatingPool("p", "Test pool", "fixed nodes", variant="chess960"),
        RatingPool("p", "Test pool", "fixed nodes", algorithm_version="glicko2-2"),
        RatingPool("p", "Renamed", "fixed nodes"),
    ):
        with pytest.raises(StoreError, match="different settings"):
            service.register_pool(changed, (OPPONENT,))


def test_opponent_calibration_is_frozen_once_registered(tmp_path):
    _, store = service_at(tmp_path)
    for changed in (
        OpponentCalibration("p", "bot", "build-1", 2010.0, 35.0, 100, "exp-1", "2026-11-23"),
        OpponentCalibration("p", "bot", "build-2", 2000.0, 35.0, 100, "exp-1", "2026-11-23"),
        OpponentCalibration("p", "bot", "build-1", 2000.0, 20.0, 100, "exp-1", "2026-11-23"),
        OpponentCalibration("p", "bot", "build-1", 2000.0, 35.0, 100, "exp-1",
                            "2026-11-23", protocol_version="calibration-2"),
    ):
        with pytest.raises(StoreError, match="new opponent id"):
            store.add_opponent(changed)


def test_a_typo_pool_is_never_mistaken_for_a_rating(tmp_path):
    service, _ = service_at(tmp_path)
    with pytest.raises(UnknownPool):
        service.get_snapshot("alice", "typo-pool")
    fresh = service.get_snapshot("alice", "p")
    assert (fresh.rating, fresh.deviation, fresh.rated_games) == (1500.0, 350.0, 0)


def test_tampered_event_chain_is_detected(tmp_path):
    service, store = service_at(tmp_path)
    for index in range(2):
        service.record_verified_match(match(f"m{index}", pgn_sha256=digest(index + 1)))
        service.close_period("p", f"p{index + 1}")
    assert service.verify_ledger("p").ok

    # The triggers make the ledger append-only; a writer who drops them must
    # still not be able to rewrite history without verify_ledger noticing.
    store.connection.execute("DROP TRIGGER rating_events_no_update")
    store.connection.execute(
        "UPDATE rating_events SET rating_after = rating_after + 10 WHERE event_id = 1"
    )
    check = service.verify_ledger("p")
    assert not check.ok
    assert any("event 1" in problem for problem in check.mismatches)


def test_a_ledger_from_before_inactivity_days_migrates_and_still_replays(tmp_path):
    """An old ledger gains the column without changing any recorded rating."""
    service, store = service_at(tmp_path)
    # Old ledgers only had the batch flow: queue results, then close one period.
    service.record_verified_match(match("m1"))
    service.record_verified_match(match("m2", pgn_sha256=digest(2)))
    service.close_period("p", "2026-W47")
    assert [row["policy_version"] for row in store.periods("p")] == [
        "glicko2-period-v1"
    ]
    original = service.get_snapshot("alice", "p")
    old_events = [dict(row) for row in store.all_events("p")]
    store.close()

    # Replace the table with the frozen historical definition and put the same
    # event rows back, minus the column that did not exist yet.
    old_columns = [name for name in old_events[0] if name != "inactivity_days"]
    connection = sqlite3.connect(store.path)
    try:
        connection.execute("DROP TABLE rating_events")
        connection.executescript(PRE_INACTIVITY_EVENTS_SCHEMA)
        connection.executemany(
            f"INSERT INTO rating_events ({', '.join(old_columns)}) "
            f"VALUES ({', '.join(['?'] * len(old_columns))})",
            [tuple(row[name] for name in old_columns) for row in old_events],
        )
        connection.commit()
        columns_before = event_columns(connection)
    finally:
        connection.close()
    assert "inactivity_days" not in columns_before

    reused = RatingStore(store.path)
    reused.initialize()
    assert event_columns(reused.connection) == columns_before | {"inactivity_days"}
    migrated = [dict(row) for row in reused.all_events("p")]
    assert [row["inactivity_days"] for row in migrated] == [0.0, 0.0]
    assert [
        {key: value for key, value in row.items() if key != "inactivity_days"}
        for row in migrated
    ] == [
        {key: value for key, value in row.items() if key != "inactivity_days"}
        for row in old_events
    ]

    migrated_service = RatingService(reused)  # initialize() runs again here
    assert event_columns(reused.connection) == columns_before | {"inactivity_days"}
    check = migrated_service.verify_ledger("p")
    assert check.ok, check.mismatches
    assert migrated_service.get_snapshot("alice", "p") == original
    replayed = migrated_service.replay("p")["alice"]
    assert replayed.rating == pytest.approx(original.rating)
    assert replayed.deviation == pytest.approx(original.deviation)
    assert replayed.rated_games == original.rated_games


def test_snapshot_tampering_in_volatility_or_period_is_detected(tmp_path):
    service, store = service_at(tmp_path)
    service.record_verified_match(match("m1"))
    service.close_period("p", "p1")
    for column, value in (("volatility", "volatility + 0.01"),
                          ("last_period_id", "'somewhere-else'")):
        store.connection.execute(f"UPDATE rating_snapshots SET {column} = {value}")
        assert not service.verify_ledger("p").ok, column


def test_config_refuses_duplicates_and_impossible_intervals(tmp_path):
    duplicate_opponent = tmp_path / "dupes.yaml"
    duplicate_opponent.write_text(
        "pools:\n"
        "  - id: p\n"
        "    name: P\n"
        "    time_control: t\n"
        "    opponents:\n"
        "      - {id: bot, build: b, rating: 2000, ci95: [1900, 2100],"
        " games: 10, source_experiment: e, calibrated_at: now}\n"
        "      - {id: bot, build: b, rating: 2000, ci95: [1900, 2100],"
        " games: 10, source_experiment: e, calibrated_at: now}\n",
        encoding="utf-8",
    )
    with pytest.raises(PoolConfigError, match="duplicate opponent id"):
        load_pools(duplicate_opponent)

    duplicate_pool = tmp_path / "pools.yaml"
    opponent = (
        "    opponents:\n"
        "      - {id: bot, build: b, rating: 2000, ci95: [1900, 2100],"
        " games: 10, source_experiment: e, calibrated_at: now}\n"
    )
    duplicate_pool.write_text(
        "pools:\n"
        "  - id: p\n"
        "    name: P\n"
        "    time_control: t\n"
        + opponent
        + "  - id: p\n"
        "    name: P again\n"
        "    time_control: t\n"
        + opponent,
        encoding="utf-8",
    )
    with pytest.raises(PoolConfigError, match="duplicate pool id"):
        load_pools(duplicate_pool)

    with pytest.raises(DomainError, match="outside its own ci95"):
        OpponentCalibration.from_interval(
            pool_id="p", opponent_id="bot", build_id="b", rating=2600,
            ci95=(1900, 2100), games=10, source_experiment="e", calibrated_at="now",
        )


def test_config_refuses_a_missing_required_key(tmp_path):
    config = tmp_path / "incomplete.yaml"
    config.write_text("pools:\n  - id: p\n    name: P\n", encoding="utf-8")
    with pytest.raises(PoolConfigError, match="missing required keys"):
        load_pools(config)
