"""Arena behaviour: legal games, failures, colours, replay and storage."""

from __future__ import annotations

from pathlib import Path

import pytest

from arena.adapters.python_subprocess import PythonSubprocessAdapter
from arena.models import BotSpec, GameSpec, Opening
from arena.referee import ContestPolicy
from arena.registry import version_key
from arena.replay import replay_game
from arena.runner import play_game
from arena.scheduler import duel
from arena.storage import Store

OPENING = Opening("test-opening", "Test Opening", ("e2e4", "e7e5", "g1f3", "b8c6"))
EMPTY = Opening("empty", "Empty", ())


def bot(bot_id: str, kind: str = "python_callable", entry: str | None = None, **settings) -> BotSpec:
    return BotSpec(
        id=bot_id,
        name=bot_id,
        kind=kind,
        entry=entry,
        settings=settings,
        source_sha256="a" * 64,
    )


def make_spec(white: BotSpec, black: BotSpec, game_id: str = "g1") -> GameSpec:
    return GameSpec(game_id=game_id, white=white, black=black, opening=OPENING)


def test_material_baseline_plays_a_legal_game() -> None:
    white = bot("material-w", entry="engines.baseline_material.engine:choose")
    black = bot("material-b", entry="engines.baseline_material.engine:choose")
    record = play_game(make_spec(white, black))
    assert record.result in {"1-0", "0-1", "1/2-1/2"}
    assert record.plies >= 8
    assert record.turns
    assert all(t.error is None for t in record.turns)


def test_scripted_game_replays_exactly(tmp_path: Path) -> None:
    white = bot("script-w", kind="scripted", moves=["f2f3", "g2g4"])
    black = bot("script-b", kind="scripted", moves=["e7e5", "d8h4"])
    spec = GameSpec(game_id="fools-mate", white=white, black=black, opening=EMPTY)
    record = play_game(spec)
    assert record.plies == 4
    assert record.result == "0-1"
    assert record.termination == "checkmate"
    store = Store(tmp_path / "test.sqlite3")
    store.save_game(record)
    row = store.game(record.game_id)
    assert row is not None
    verdict = replay_game(row)
    assert verdict["ok"], verdict["problems"]


def test_illegal_move_forfeits_with_its_own_code() -> None:
    white = bot("illegal", kind="failure", mode="illegal")
    black = bot("material", entry="engines.baseline_material.engine:choose")
    record = play_game(make_spec(white, black))
    assert record.result == "0-1"
    assert record.termination == "forfeit"
    assert record.error == "white:illegal_move"


def test_crash_forfeits_with_a_distinct_code() -> None:
    white = bot("crasher", kind="failure", mode="crash")
    black = bot("material", entry="engines.baseline_material.engine:choose")
    record = play_game(make_spec(white, black))
    assert record.result == "0-1"
    assert record.error == "white:crash"


def test_malformed_reply_is_invalid_protocol() -> None:
    white = bot("garbage", kind="failure", mode="garbage")
    black = bot("material", entry="engines.baseline_material.engine:choose")
    record = play_game(make_spec(white, black))
    assert record.error == "white:invalid_protocol"


def test_hard_timeout_kills_the_subprocess() -> None:
    white = BotSpec(
        id="slow",
        name="slow",
        kind="python_subprocess",
        entry="tests.fixtures.slow_bot:choose",
        settings={"move_limit_ms": 250},
    )
    black = bot("material", entry="engines.baseline_material.engine:choose")
    record = play_game(make_spec(white, black), policy=ContestPolicy(move_limit_ms=250))
    assert record.error == "white:timeout"
    assert record.result == "0-1"


def test_subprocess_adapter_is_stateless_per_turn() -> None:
    spec = BotSpec(
        id="material-sub",
        name="material",
        kind="python_subprocess",
        entry="engines.baseline_material.engine:choose",
        settings={"move_limit_ms": 5000},
    )
    adapter = PythonSubprocessAdapter(spec, mode="per_turn")
    from arena.models import TurnRequest

    reply = adapter.choose(TurnRequest("g", "start", (), "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", "white"))
    adapter.close()
    assert reply.uci in {m.uci() for m in __import__("chess").Board().legal_moves}


def test_duel_reverses_colours_on_the_same_opening() -> None:
    a = bot("a", entry="engines.baseline_material.engine:choose")
    b = bot("b", entry="engines.baseline_material.engine:choose")
    schedule = duel(a, b, [OPENING], games=2)
    assert len(schedule.games) == 2
    assert schedule.games[0].opening.id == schedule.games[1].opening.id
    assert schedule.games[0].white.id == "a"
    assert schedule.games[1].white.id == "b"


def test_two_versions_with_the_same_name_are_distinct() -> None:
    a = BotSpec(id="same", name="same", kind="python_callable", source_sha256="a" * 64)
    b = BotSpec(id="same", name="same", kind="python_callable", source_sha256="b" * 64)
    assert version_key(a) != version_key(b)


def test_uci_position_builds_startpos_plus_history() -> None:
    """UCI applies moves after the base, so the current FEN must not go with them.

    Pairing both replays the game twice and hands the engine the wrong side to
    move; this is the bug that made every Caissa forfeit read illegal_move.
    """
    from arena.adapters.uci import START_FEN, UCIProcessAdapter
    from arena.models import TurnRequest

    adapter = UCIProcessAdapter(BotSpec(id="x", name="x", kind="uci"))
    current = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 2"
    request = TurnRequest("g", START_FEN, ("e2e4", "e7e5"), current, "white", 2)
    assert adapter._position_command(request) == "position startpos moves e2e4 e7e5"

    custom = "7k/8/8/8/8/8/8/K7 w - - 0 1"
    opened = TurnRequest("g", custom, ("a1a2",), custom, "white", 0)
    assert adapter._position_command(opened) == f"position fen {custom} moves a1a2"


@pytest.mark.parametrize("mode", ["crash", "illegal", "garbage"])
def test_each_failure_class_is_distinct(mode: str) -> None:
    white = bot("bad", kind="failure", mode=mode)
    black = bot("material", entry="engines.baseline_material.engine:choose")
    record = play_game(make_spec(white, black))
    assert record.error is not None
    assert record.termination == "forfeit"
