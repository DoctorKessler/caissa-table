"""Period policy: one finished game is one Glicko-2 period."""

from __future__ import annotations

from concurrent.futures import ThreadPoolExecutor

import pytest

from rating.domain import OpponentCalibration, RatedMatchEvent, RatingPool
from rating.glicko2 import OpponentResult, Rating, Settings, update_period
from rating.service import (
    ContradictoryResult,
    RatingError,
    RatingService,
    UnknownOpponent,
    UnknownPool,
)
from rating.store import RatingStore

POOL = RatingPool("p", "Test pool", "fixed nodes")
OPPONENT = OpponentCalibration(
    "p", "bot", "build-1", 2000.0, 35.0, 100, "exp-1", "2026-11-23"
)


def digest(n: int) -> str:
    return f"{n:064x}"


def match(match_id: str, **overrides) -> RatedMatchEvent:
    values = dict(
        match_id=match_id, pool_id="p", player_id="alice", opponent_id="bot",
        score=1.0, termination="checkmate", pgn_sha256=digest(1),
        completed_at="2026-11-23T10:00:00+00:00",
        eligibility_policy_version="rated-v1",
    )
    values.update(overrides)
    return RatedMatchEvent(**values)


def service_at(tmp_path):
    store = RatingStore(tmp_path / "rating.sqlite3")
    service = RatingService(store)
    service.register_pool(POOL, (OPPONENT,))
    return service, store


def service_with_clock(tmp_path):
    now = ["2026-11-01T00:00:00+00:00"]
    store = RatingStore(tmp_path / "rating.sqlite3")
    service = RatingService(store, clock=lambda: now[0])
    service.register_pool(POOL, (OPPONENT,))
    return service, store, now


def test_a_finished_game_rates_immediately(tmp_path):
    service, store = service_at(tmp_path)
    result = service.rate_verified_match(match("m1"))

    assert result.status == "rated"
    assert result.period_id == "match-m1"
    assert result.snapshot.rated_games == 1
    assert result.snapshot.periods_played == 1
    assert result.snapshot.last_period_id == "match-m1"
    assert result.snapshot.rating > 1500
    assert service.get_snapshot("alice", "p") == result.snapshot
    assert [row["policy_version"] for row in store.periods("p")] == [
        "glicko2-per-game-v2"
    ]
    assert service.verify_ledger("p").ok


def test_the_same_result_twice_applies_once(tmp_path):
    service, store = service_at(tmp_path)
    first = service.rate_verified_match(match("m1"))
    again = service.rate_verified_match(match("m1"))

    assert again.status == "duplicate"
    assert again.period_id == "match-m1"
    assert again.snapshot == first.snapshot
    assert len(store.all_events("p")) == 1


def test_each_game_is_its_own_period_and_replays(tmp_path):
    service, _ = service_at(tmp_path)
    service.rate_verified_match(match("m1"))
    service.rate_verified_match(match("m2", score=0.5, pgn_sha256=digest(2)))

    snapshot = service.get_snapshot("alice", "p")
    assert (snapshot.rated_games, snapshot.periods_played) == (2, 2)
    assert snapshot.last_period_id == "match-m2"
    replayed = service.replay("p")["alice"]
    assert replayed.rating == pytest.approx(snapshot.rating)
    assert replayed.deviation == pytest.approx(snapshot.deviation)
    assert replayed.rated_games == snapshot.rated_games
    assert service.verify_ledger("p").ok


def test_a_long_absence_inflates_rd_before_the_next_game(tmp_path):
    service, store, now = service_with_clock(tmp_path)
    first = service.rate_verified_match(match("m1"))

    now[0] = "2026-11-22T00:00:00+00:00"  # 21 days later
    second = service.rate_verified_match(match("m2", pgn_sha256=digest(2)))

    event = store.get_event("m2", "alice", "p")
    assert event["inactivity_days"] == pytest.approx(21.0)
    inflated = Rating(first.snapshot.rating, first.snapshot.deviation,
                      first.snapshot.volatility).inflated(21)
    assert event["deviation_before"] == pytest.approx(inflated.deviation)
    assert event["deviation_before"] > first.snapshot.deviation
    assert event["rating_before"] == pytest.approx(first.snapshot.rating)
    assert event["volatility_before"] == pytest.approx(first.snapshot.volatility)

    # The same game played without the gap trusts the old RD more.
    immediate = update_period(
        Rating(first.snapshot.rating, first.snapshot.deviation,
               first.snapshot.volatility),
        [OpponentResult(Rating(OPPONENT.rating, OPPONENT.deviation), 1.0)],
        Settings(),
    )
    assert second.snapshot.deviation > immediate.deviation
    assert second.inactivity_days == pytest.approx(21.0)
    assert service.replay("p")["alice"].deviation == pytest.approx(
        second.snapshot.deviation
    )
    assert service.verify_ledger("p").ok


def test_a_same_session_result_adds_no_inactivity(tmp_path):
    service, store, _ = service_with_clock(tmp_path)
    first = service.rate_verified_match(match("m1"))
    second = service.rate_verified_match(match("m2", pgn_sha256=digest(2)))

    event = store.get_event("m2", "alice", "p")
    assert event["inactivity_days"] == 0.0
    assert event["deviation_before"] == pytest.approx(first.snapshot.deviation)
    assert second.inactivity_days == 0.0
    assert service.verify_ledger("p").ok


def test_a_pending_result_can_be_rated_later(tmp_path):
    service, store = service_at(tmp_path)
    assert service.record_verified_match(match("m1")).status == "pending"
    assert service.get_snapshot("alice", "p").rated_games == 0

    result = service.rate_verified_match(match("m1"))
    assert result.status == "rated"
    assert result.period_id == "match-m1"
    assert service.get_snapshot("alice", "p").rated_games == 1
    assert len(store.all_events("p")) == 1
    assert service.verify_ledger("p").ok


def test_rating_a_result_already_closed_in_a_batch_reports_that_period(tmp_path):
    service, store = service_at(tmp_path)
    service.record_verified_match(match("m1"))
    service.close_period("p", "2026-W47")

    result = service.rate_verified_match(match("m1"))
    assert result.status == "duplicate"
    assert result.period_id == "2026-W47"
    assert len(store.all_events("p")) == 1


def test_rating_one_game_does_not_inflate_other_players(tmp_path):
    service, _ = service_at(tmp_path)
    service.rate_verified_match(match("m1", player_id="bob"))
    bob = service.get_snapshot("bob", "p")

    service.rate_verified_match(match("m2", player_id="alice"))
    after = service.get_snapshot("bob", "p")
    assert (after.rating, after.deviation, after.periods_played) == (
        bob.rating, bob.deviation, bob.periods_played
    )


def test_rate_refuses_contradictions_and_unconfigured_inputs(tmp_path):
    service, store = service_at(tmp_path)
    service.rate_verified_match(match("m1", score=1.0))

    with pytest.raises(ContradictoryResult):
        service.rate_verified_match(match("m1", score=0.0))
    with pytest.raises(UnknownOpponent):
        service.rate_verified_match(match("m2", opponent_id="not-a-bot"))
    with pytest.raises(UnknownPool):
        service.rate_verified_match(match("m3", pool_id="not-a-pool"))
    assert len(store.all_events("p")) == 1


def test_concurrent_duplicate_ratings_apply_once(tmp_path):
    store = RatingStore(tmp_path / "rating.sqlite3")
    RatingService(store).register_pool(POOL, (OPPONENT,))
    event = match("race")

    def rate(_):
        local = RatingStore(tmp_path / "rating.sqlite3")
        try:
            return RatingService(local).rate_verified_match(event).status
        finally:
            local.close()

    with ThreadPoolExecutor(max_workers=2) as pool:
        statuses = list(pool.map(rate, range(2)))
    assert sorted(statuses) == ["duplicate", "rated"]

    service = RatingService(store)
    assert len(store.all_events("p")) == 1
    assert service.get_snapshot("alice", "p").rated_games == 1
    assert service.verify_ledger("p").ok


def test_a_derived_period_id_collision_is_refused(tmp_path):
    service, store = service_at(tmp_path)
    service.record_verified_match(match("other", pgn_sha256=digest(2)))
    service.close_period("p", "match-m1")  # a batch period with the derived name

    with pytest.raises(RatingError, match="choose a different match id"):
        service.rate_verified_match(match("m1"))
    assert store.get_match("m1") is None
    assert len(store.all_events("p")) == 1
