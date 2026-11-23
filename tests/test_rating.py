"""Rating service tests: official fixture, ledger invariants, and guards."""

from __future__ import annotations

import sqlite3
from concurrent.futures import ThreadPoolExecutor
from dataclasses import replace
from pathlib import Path

import pytest

from rating.domain import (
    DomainError,
    OpponentCalibration,
    PlayerSnapshot,
    RatedMatchEvent,
    RatingPool,
    is_provisional,
)
from rating.glicko2 import GlickoError, OpponentResult, Rating, Settings, update_period
from rating.pools import PoolConfigError, load_pools
from rating.service import (
    ContradictoryResult,
    PeriodAlreadyClosed,
    RatingService,
    UnknownOpponent,
    UnknownPool,
)
from rating.store import RatingStore

POOL = RatingPool("standard-rapid-v1", "Test rapid", "fixed nodes")
OPPONENTS = (
    OpponentCalibration("standard-rapid-v1", "caissa-100", "caissa-2.0", 1988, 35, 152,
                        "exp-100", "2026-11-23"),
    OpponentCalibration("standard-rapid-v1", "caissa-300", "caissa-2.0", 2117, 30, 152,
                        "exp-300", "2026-11-23"),
)


def digest(n: int) -> str:
    return f"{n:064x}"


def match(match_id: str, score: float = 1.0, *, player: str = "alice",
          opponent: str = "caissa-100", pool: str = "standard-rapid-v1",
          rated: bool = True, pgn: str | None = None) -> RatedMatchEvent:
    return RatedMatchEvent(
        match_id=match_id, pool_id=pool, player_id=player, opponent_id=opponent,
        score=score, termination="checkmate", pgn_sha256=pgn or digest(len(match_id)),
        completed_at="2026-11-23T10:00:00+00:00",
        eligibility_policy_version="rated-v1", rated=rated,
    )


def service_at(tmp_path: Path, opponents=OPPONENTS, pool: RatingPool = POOL):
    store = RatingStore(tmp_path / "rating.sqlite3")
    service = RatingService(store)
    service.register_pool(pool, opponents)
    return service, store


# Glicko-2 ---------------------------------------------------------------
def test_official_reference_vector():
    result = update_period(
        Rating(1500, 200, 0.06),
        [OpponentResult(Rating(1400, 30), 1.0),
         OpponentResult(Rating(1550, 100), 0.0),
         OpponentResult(Rating(1700, 300), 0.0)],
        Settings(tau=0.5),
    )
    assert result.rating == pytest.approx(1464.06, abs=0.1)
    assert result.deviation == pytest.approx(151.52, abs=0.05)
    assert result.volatility == pytest.approx(0.05999, abs=1e-4)


def test_no_games_means_no_change():
    player = Rating(1720, 90, 0.06)
    assert update_period(player, [], Settings()) == player


def test_draw_is_half_a_win():
    win = update_period(Rating(), [OpponentResult(Rating(1500, 50), 1.0)], Settings())
    draw = update_period(Rating(), [OpponentResult(Rating(1500, 50), 0.5)], Settings())
    loss = update_period(Rating(), [OpponentResult(Rating(1500, 50), 0.0)], Settings())
    assert win.rating > draw.rating > loss.rating


def test_order_does_not_matter():
    results = [OpponentResult(Rating(1400, 30), 1.0),
               OpponentResult(Rating(1550, 100), 0.0),
               OpponentResult(Rating(1700, 300), 0.0)]
    a = update_period(Rating(1500, 200, 0.06), results, Settings())
    b = update_period(Rating(1500, 200, 0.06), list(reversed(results)), Settings())
    assert (a.rating, a.deviation, a.volatility) == pytest.approx(
        (b.rating, b.deviation, b.volatility)
    )


def test_extreme_difference_stays_finite():
    result = update_period(Rating(), [OpponentResult(Rating(4000, 30), 1.0)], Settings())
    assert 1500 < result.rating < 4000
    assert result.deviation > 0


def test_invalid_inputs_are_rejected():
    with pytest.raises(GlickoError):
        Rating(1500, 0, 0.06)
    with pytest.raises(GlickoError):
        Rating(1500, 200, 0)
    with pytest.raises(GlickoError):
        OpponentResult(Rating(1500, 30), 0.73)  # engine win probability
    with pytest.raises(GlickoError):
        Rating(float("nan"), 200, 0.06)
    with pytest.raises(GlickoError):
        update_period(Rating(), [OpponentResult(Rating(float("inf"), 30), 0.5)], Settings())


def test_rd_inflation_grows_with_skipped_periods():
    once = Rating(1500, 100, 0.06).inflated(1)
    thrice = Rating(1500, 100, 0.06).inflated(3)
    assert once.deviation > 100
    assert thrice.deviation > once.deviation
    assert Rating(1500, 100, 0.06).inflated(0).deviation == 100


# Records ----------------------------------------------------------------
def test_unrated_and_non_verified_results_are_refused():
    with pytest.raises(DomainError, match="unrated"):
        match("m1", rated=False)
    with pytest.raises(DomainError, match="verified game"):
        match("m1", score=0.73)
    with pytest.raises(DomainError, match="pgn_sha256"):
        match("m1", pgn="not-a-hash")
    with pytest.raises(DomainError):
        OpponentCalibration("p", "o", "b", 2000, 0, 10, "e", "now")


def test_opponent_rd_comes_from_the_interval_and_never_hits_zero():
    calibration = OpponentCalibration.from_interval(
        pool_id="p", opponent_id="o", build_id="b", rating=2000,
        ci95=(1990, 2010), games=100, source_experiment="e", calibrated_at="now",
    )
    assert calibration.deviation == 30.0  # an opponent is never certain


# Service ----------------------------------------------------------------
def test_match_is_pending_until_the_period_closes(tmp_path):
    service, store = service_at(tmp_path)
    receipt = service.record_verified_match(match("m1"))
    assert receipt.status == "pending"
    assert service.get_snapshot("alice", POOL.id).rated_games == 0
    result = service.close_period(POOL.id, "2026-W47")
    assert result.matches_applied == 1
    snapshot = service.get_snapshot("alice", POOL.id)
    assert snapshot.rated_games == 1
    assert snapshot.rating > 1500
    assert store.get_match("m1")["score"] == 1.0


def test_duplicate_match_is_idempotent(tmp_path):
    service, store = service_at(tmp_path)
    assert service.record_verified_match(match("m1")).status == "pending"
    assert service.record_verified_match(match("m1")).status == "duplicate"
    assert len(store.pending_matches(POOL.id)) == 1
    service.close_period(POOL.id, "p1")
    assert service.record_verified_match(match("m1")).status == "duplicate"
    assert len(store.all_events(POOL.id)) == 1


def test_contradictory_result_is_rejected(tmp_path):
    service, _ = service_at(tmp_path)
    service.record_verified_match(match("m1", 1.0))
    with pytest.raises(ContradictoryResult):
        service.record_verified_match(match("m1", 0.0))


def test_concurrent_duplicate_inserts_leave_one_row(tmp_path):
    store = RatingStore(tmp_path / "rating.sqlite3")
    RatingService(store).register_pool(POOL, OPPONENTS)
    event = match("race")

    def record(_):
        local = RatingStore(tmp_path / "rating.sqlite3")
        try:
            return RatingService(local).record_verified_match(event).status
        finally:
            local.close()

    with ThreadPoolExecutor(max_workers=2) as pool:
        statuses = list(pool.map(record, range(2)))
    assert sorted(statuses) == ["duplicate", "pending"]
    assert len(RatingService(store).store.pending_matches(POOL.id)) == 1


def test_unknown_pool_and_opponent_are_refused(tmp_path):
    service, _ = service_at(tmp_path)
    with pytest.raises(UnknownPool):
        service.record_verified_match(match("m1", pool="nope"))
    with pytest.raises(UnknownOpponent):
        service.record_verified_match(match("m1", opponent="caissa-999"))


def test_rate_only_against_calibrated_opponents(tmp_path):
    service, _ = service_at(tmp_path)
    service.record_verified_match(match("m1", opponent="caissa-100"))
    service.close_period(POOL.id, "p1")
    with pytest.raises(UnknownOpponent):
        service.record_verified_match(match("m2", opponent="caissa-999"))


def test_period_cannot_be_closed_twice(tmp_path):
    service, _ = service_at(tmp_path)
    service.close_period(POOL.id, "p1")
    with pytest.raises(PeriodAlreadyClosed):
        service.close_period(POOL.id, "p1")


def test_idle_period_inflates_rd_and_still_replays(tmp_path):
    service, _ = service_at(tmp_path)
    service.record_verified_match(match("m1"))
    service.close_period(POOL.id, "p1")
    before = service.get_snapshot("alice", POOL.id)
    service.close_period(POOL.id, "p2")
    after = service.get_snapshot("alice", POOL.id)
    assert after.deviation > before.deviation
    assert after.periods_played == 2
    assert service.verify_ledger(POOL.id).ok


def test_provisional_until_games_and_rd_allow(tmp_path):
    pool = RatingPool(POOL.id, POOL.name, POOL.time_control,
                      provisional_rd=350.0, provisional_games=2)
    service, _ = service_at(tmp_path, pool=pool)
    service.record_verified_match(match("m1"))
    service.close_period(POOL.id, "p1")
    first = service.get_snapshot("alice", POOL.id)
    assert service.is_provisional(first)
    service.record_verified_match(match("m2"))
    service.close_period(POOL.id, "p2")
    second = service.get_snapshot("alice", POOL.id)
    assert not service.is_provisional(second)


def test_pools_do_not_update_each_other(tmp_path):
    service, _ = service_at(tmp_path)
    other = RatingPool("slow-v1", "Other pool", "fixed nodes")
    service.register_pool(other, (
        OpponentCalibration("slow-v1", "caissa-16k", "caissa-2.0", 2549, 35, 112,
                            "exp-16k", "2026-11-23"),
    ))
    service.record_verified_match(match("m1", opponent="caissa-100"))
    service.record_verified_match(match("m2", opponent="caissa-16k", pool="slow-v1"))
    service.close_period(POOL.id, "p1")
    service.close_period("slow-v1", "p1")
    fast = service.get_snapshot("alice", POOL.id)
    slow = service.get_snapshot("alice", "slow-v1")
    assert fast.rating != slow.rating
    assert fast.pool_id == POOL.id and slow.pool_id == "slow-v1"


def test_vaguely_measured_opponent_counts_for_less(tmp_path):
    service, _ = service_at(tmp_path, opponents=(
        OpponentCalibration(POOL.id, "certain", "b", 2000, 30, 1000, "e", "now"),
        OpponentCalibration(POOL.id, "uncertain", "b", 2000, 300, 100, "e", "now"),
    ))
    service.record_verified_match(match("m1", opponent="certain", player="a"))
    service.record_verified_match(match("m2", opponent="uncertain", player="b"))
    service.close_period(POOL.id, "p1")
    # g(phi) discounts a high-RD opponent: the same win carries less information.
    assert service.get_snapshot("a", POOL.id).rating > service.get_snapshot("b", POOL.id).rating


def test_draw_is_recorded_and_applied(tmp_path):
    service, _ = service_at(tmp_path)
    service.record_verified_match(match("m1", 0.5))
    service.close_period(POOL.id, "p1")
    snapshot = service.get_snapshot("alice", POOL.id)
    assert snapshot.rated_games == 1
    assert service.verify_ledger(POOL.id).ok


def test_ledger_is_append_only(tmp_path):
    service, store = service_at(tmp_path)
    service.record_verified_match(match("m1"))
    service.close_period(POOL.id, "p1")
    with pytest.raises(sqlite3.IntegrityError):
        store.connection.execute("UPDATE rating_events SET score = 0.0")
    with pytest.raises(sqlite3.IntegrityError):
        store.connection.execute("DELETE FROM rating_events")
    with pytest.raises(sqlite3.IntegrityError):
        store.connection.execute("DELETE FROM rating_matches")


def test_replay_matches_snapshots_and_detects_tampering(tmp_path):
    service, store = service_at(tmp_path)
    for index in range(3):
        service.record_verified_match(match(f"m{index}", score=(1.0, 0.5, 0.0)[index]))
        service.close_period(POOL.id, f"p{index + 1}")
    assert service.verify_ledger(POOL.id).ok
    store.connection.execute("UPDATE rating_snapshots SET rating = rating + 50")
    check = service.verify_ledger(POOL.id)
    assert not check.ok
    assert check.mismatches


def test_no_engine_or_llm_path_to_a_rating(tmp_path):
    service, _ = service_at(tmp_path)
    assert not hasattr(service, "record_engine_score")
    assert not hasattr(service, "set_rating")
    with pytest.raises(DomainError):
        match("m1", score=0.88)  # an engine's win probability
    event = match("m1")
    assert isinstance(event.score, float)
    assert event.score in (0.0, 0.5, 1.0)


# Config ----------------------------------------------------------------
def test_shipped_pool_uses_measured_ratings():
    definitions = load_pools(Path("config/rating-pools.yaml"))
    assert definitions
    pool = definitions[0]
    assert pool.pool.id == "standard-rapid-v1"
    assert [opponent.opponent_id for opponent in pool.opponents] == [
        "caissa-100", "caissa-300", "caissa-1k", "caissa-4k", "caissa-16k",
    ]
    assert all(opponent.rating > 1900 for opponent in pool.opponents)
    assert all(30.0 <= opponent.deviation <= 40.0 for opponent in pool.opponents)


def test_stockfish_labels_are_refused(tmp_path):
    config = tmp_path / "pools.yaml"
    config.write_text(
        "pools:\n"
        "  - id: p\n"
        "    name: P\n"
        "    time_control: t\n"
        "    opponents:\n"
        "      - id: bot\n"
        "        build: b\n"
        "        rating: 2000\n"
        "        ci95: [1900, 2100]\n"
        "        games: 10\n"
        "        source_experiment: e\n"
        "        calibrated_at: now\n"
        "        uci_elo: 2300\n",
        encoding="utf-8",
    )
    with pytest.raises(PoolConfigError, match="not rating inputs"):
        load_pools(config)
