"""The arbiter is the source of truth: terminal states, forfeits, PGN."""

from __future__ import annotations

import chess
import pytest

from arena.models import BLACK_WIN, DRAW, WHITE_WIN
from arena.referee import ContestPolicy, IllegalMove, Referee, contest_insufficient_material


def test_illegal_move_does_not_change_the_board() -> None:
    ref = Referee()
    before = ref.fen
    with pytest.raises(IllegalMove):
        ref.apply("e2e5")
    assert ref.fen == before
    assert ref.moves == []


def test_checkmate_is_detected_and_recorded() -> None:
    ref = Referee("6k1/5ppp/8/8/8/8/5PPP/R5K1 w - - 0 1")
    ref.apply("a1a8")
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == WHITE_WIN
    assert outcome.reason == "checkmate"
    assert "1-0" in ref.pgn({"Event": "test"})


def test_stalemate_is_a_draw() -> None:
    ref = Referee("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1")
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == DRAW
    assert outcome.reason == "stalemate"


def test_threefold_repetition_is_a_draw() -> None:
    ref = Referee()
    for uci in ("g1f3", "g8f6", "f3g1", "f6g8", "g1f3", "g8f6", "f3g1", "f6g8"):
        ref.apply(uci)
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == DRAW
    assert outcome.reason == "repetition"


def test_fifty_move_rule_at_100_plies() -> None:
    ref = Referee("4k3/8/8/8/8/8/8/R3K3 w - - 99 60")
    ref.apply("a1a2")
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == DRAW
    assert outcome.reason == "fifty"


def test_material_adjudication_at_the_ply_cap() -> None:
    policy = ContestPolicy(max_plies=1)
    ref = Referee("4k3/8/8/8/8/8/8/R3K3 w - - 0 1", policy)
    ref.apply("a1a2")
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == WHITE_WIN
    assert outcome.reason == "material"
    # plain chess has no opinion here; both outcomes are kept for forensics
    assert ref.rules_outcome() is None


def test_rule_draw_takes_precedence_over_ply_cap_adjudication() -> None:
    # The kit ends by the 50-move rule before it adjudicates at the ply cap.
    policy = ContestPolicy(max_plies=1)
    ref = Referee("4k3/8/8/8/8/8/8/R3K3 w - - 99 60", policy)
    ref.apply("a1a2")
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == DRAW
    assert outcome.reason == "fifty"


def test_adjudication_draws_within_the_margin() -> None:
    policy = ContestPolicy(max_plies=1)
    ref = Referee("4k2r/8/8/8/8/8/8/R3K3 w - - 0 1", policy)
    ref.apply("a1a2")
    outcome = ref.result()
    assert outcome is not None
    assert outcome.result == DRAW
    assert outcome.reason == "ply_cap"


def test_insufficient_material_rule() -> None:
    assert contest_insufficient_material(chess.Board("8/8/4k3/8/8/4K3/8/8 w - - 0 1"))
    assert contest_insufficient_material(chess.Board("8/8/4k3/8/8/4K3/5B2/8 w - - 0 1"))
    # two minor pieces in total is not the contest's draw (python-chess differs)
    assert not contest_insufficient_material(chess.Board("8/8/4k3/8/8/4K3/4NN2/8 w - - 0 1"))
    # two bishops on one colour cannot mate either
    assert contest_insufficient_material(chess.Board("8/8/4k3/8/8/4K3/8/2B1B3 w - - 0 1"))
    assert not contest_insufficient_material(chess.Board("8/8/4k3/8/8/4K3/8/2B2B2 w - - 0 1"))


def test_forfeit_and_resign_are_distinct() -> None:
    ref = Referee()
    ref.forfeit("white", "illegal_move", "a1a8")
    assert ref.result().result == BLACK_WIN
    assert ref.result().reason == "forfeit"

    ref2 = Referee()
    ref2.resign("black")
    assert ref2.result().result == WHITE_WIN
    assert ref2.result().reason == "resign"


def test_pgn_round_trip() -> None:
    ref = Referee()
    for uci in ("e2e4", "e7e5", "g1f3"):
        ref.apply(uci)
    pgn = ref.pgn({"White": "A", "Black": "B", "Result": "*"})
    game = chess.pgn.read_game(__import__("io").StringIO(pgn))
    assert game is not None
    assert [m.uci() for m in game.mainline_moves()] == ["e2e4", "e7e5", "g1f3"]
