"""Legality gate: perft and exact legal-move sets versus python-chess."""

from __future__ import annotations

import json
import random
from pathlib import Path

import chess
import pytest

from engines.defensive_adversarial.board import Board, move_uci

ROOT = Path(__file__).resolve().parents[1]
PERFT = json.loads((ROOT / "tests" / "fixtures" / "perft.json").read_text(encoding="utf-8"))


def perft(board: Board, depth: int) -> int:
    if depth == 0:
        return 1
    total = 0
    for move in board.legal_moves():
        board.make(move)
        total += perft(board, depth - 1)
        board.undo()
    return total


@pytest.mark.parametrize("position", PERFT["positions"], ids=[p["name"] for p in PERFT["positions"]])
def test_perft(position: dict) -> None:
    board = Board(position["fen"])
    for depth, expected in enumerate(position["counts"], start=1):
        assert perft(board, depth) == expected, f"{position['name']} depth {depth}"


def test_legal_move_sets_match_python_chess() -> None:
    """Random playouts: our legal set and python-chess's must be identical."""
    rng = random.Random(20261122)
    our = Board()
    theirs = chess.Board()
    for ply in range(60):
        ours = sorted(move_uci(m) for m in our.legal_moves())
        ref = sorted(m.uci() for m in theirs.legal_moves)
        assert ours == ref, f"ply {ply} {theirs.fen()}"
        choice = ours[rng.randrange(len(ours))]
        our.apply_uci(choice)
        theirs.push_uci(choice)
        assert our.fen().split()[:4] == theirs.fen().split()[:4]


def test_hash_matches_full_recompute() -> None:
    rng = random.Random(7)
    board = Board()
    for _ in range(80):
        moves = board.legal_moves()
        if not moves:
            break
        board.make(moves[rng.randrange(len(moves))])
        assert board.hash == board._recompute()


def test_undo_restores_every_field() -> None:
    rng = random.Random(11)
    board = Board()
    for _ in range(50):
        before = board.fen()
        moves = board.legal_moves()
        if not moves:
            break
        board.make(moves[rng.randrange(len(moves))])
        board.undo()
        assert board.fen() == before
        assert board.hash == board._recompute()
