import json

import chess
import pytest

from forge import source_builder
from engines.compact import engine
from engines.compact.engine import Board, START, ev, uci


def _knight_cycle(board):
    for move in ("g1f3", "g8f6", "f3g1", "f6g8"):
        board.apply(move)


def test_search_cycle_cutoff_trips_on_second_occurrence():
    board = Board(START)
    _knight_cycle(board)
    assert board.rep() is True
    _knight_cycle(board)
    assert board.rep() is True


def test_evaluation_returns_integer_scores():
    assert type(ev(Board(START))) is int


def test_choose_uses_matching_prepacked_opening_move(monkeypatch):
    history = ("d2d4", "d7d5", "c2c4", "c7c6", "g1f3", "g8f6", "b1c3", "d5c4")
    board = Board(START)
    chess_board = chess.Board()
    for move in history:
        board.apply(move)
        chess_board.push_uci(move)
    target = "b2b3"
    move = next(m for m in board.legal() if uci(m) == target)
    packed_move = (move & 0x3FFF) | ((move >> 17 & 3) << 14)
    payload = (board.h & 0xFFFFFF).to_bytes(3, "little") + packed_move.to_bytes(2, "little")
    monkeypatch.setattr(engine, "BOOK", payload, raising=False)

    reply = engine.choose(chess_board.fen(), history, {"nodes": 25000, "depth": 6})

    assert reply["uci"] == target
    assert reply["nodes"] == 0


def test_render_compact_embeds_only_valid_book_moves(tmp_path, monkeypatch):
    history = ["d2d4", "d7d5", "c2c4", "c7c6", "g1f3", "g8f6", "b1c3", "d5c4"]
    config = tmp_path / "config"
    config.mkdir()
    (config / "openings.json").write_text(
        json.dumps({"openings": [{"id": "slav", "moves": history, "book_move": "b2b3"}]}),
        encoding="utf-8",
    )
    engine_source = tmp_path / "engine.py"
    engine_source.write_text("BOOK = b''\n", encoding="utf-8")
    monkeypatch.setattr(source_builder, "ROOT", tmp_path)
    monkeypatch.setattr(source_builder, "COMPACT_ENGINE", engine_source)

    rendered = source_builder.render_compact()

    assert "BOOK = bytes.fromhex('" in rendered
    compile(rendered, "<rendered>", "exec")


def test_render_compact_rejects_book_data_without_engine_placeholder(tmp_path, monkeypatch):
    history = ["d2d4", "d7d5", "c2c4", "c7c6", "g1f3", "g8f6", "b1c3", "d5c4"]
    config = tmp_path / "config"
    config.mkdir()
    (config / "openings.json").write_text(
        json.dumps(
            {"openings": [{"id": "slav", "moves": history, "book_move": "b2b3"}]}
        ),
        encoding="utf-8",
    )
    engine_source = tmp_path / "engine.py"
    engine_source.write_text("VALUE = 1\n", encoding="utf-8")
    monkeypatch.setattr(source_builder, "ROOT", tmp_path)
    monkeypatch.setattr(source_builder, "COMPACT_ENGINE", engine_source)

    with pytest.raises(ValueError, match="BOOK placeholder"):
        source_builder.render_compact()
