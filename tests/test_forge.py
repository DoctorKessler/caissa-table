"""The forge's gates must reject what the contest rejects."""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path

import chess
import pytest

from forge.audit_snapshot import audit_committed_snapshot, audit_working_tree
from forge.audit_source import audit_source
from forge.pack import estimate, measure
from forge.source_builder import assert_stdlib_only, minify, render_compact, render_source
from forge.spec import LIMITS, validate_rule_snapshot, load_snapshot

ROOT = Path(__file__).resolve().parents[1]


def perft(board, depth: int) -> int:
    if depth == 0:
        return 1
    total = 0
    for move in board.legal():
        board.make(move)
        total += perft(board, depth - 1)
        board.undo()
    return total


def test_compact_engine_perft_startpos() -> None:
    from engines.compact.engine import Board

    board = Board()
    for depth, expected in enumerate((20, 400, 8902), start=1):
        assert perft(board, depth) == expected, f"depth {depth}"


def test_compact_engine_legal_moves_match_python_chess() -> None:
    import random
    from engines.compact.engine import Board, uci

    rng = random.Random(99)
    ours = Board()
    theirs = chess.Board()
    for ply in range(40):
        a = sorted(uci(m) for m in ours.legal())
        b = sorted(m.uci() for m in theirs.legal_moves)
        assert a == b, f"ply {ply} {theirs.fen()}"
        choice = a[rng.randrange(len(a))]
        ours.apply(choice)
        theirs.push_uci(choice)


def test_source_audit_rejects_non_stdlib_and_clocks() -> None:
    assert audit_source("import json\nx = 1\n")["ok"]
    assert not audit_source("import numpy\n")["ok"]
    assert not audit_source("import time\ntime.perf_counter()\n")["ok"]
    assert not audit_source('open("/etc/passwd").read()\n')["ok"]
    assert not audit_source("exec('x=1')\n")["ok"]


def test_rendered_entry_is_stdlib_only() -> None:
    source = render_source()
    assert assert_stdlib_only(source) == []
    compact = render_compact()
    assert assert_stdlib_only(compact) == []
    assert "from .board import" not in source


def test_minify_preserves_behaviour_and_shrinks() -> None:
    source = render_compact()
    small = minify(source)
    assert len(small) < len(source)
    assert assert_stdlib_only(small) == []
    compile(small, "<minified>", "exec")


def test_estimate_is_labelled_unofficial() -> None:
    guess = estimate(render_compact())
    assert guess["official"] is False
    assert guess["estimated_entry_bytes"] > 0


def _git(repo: Path, *args: str) -> None:
    subprocess.run(["git", *args], cwd=repo, check=True, capture_output=True)


def test_snapshot_audit_uses_the_committed_tree(tmp_path: Path) -> None:
    repo = tmp_path / "entry"
    repo.mkdir()
    _git(repo, "init", "-q")
    _git(repo, "config", "user.email", "t@example.invalid")
    _git(repo, "config", "user.name", "t")
    (repo / "main.py").write_text("print('ok')\n")
    (repo / "LICENSE").write_text("MIT\n")
    _git(repo, "add", "main.py", "LICENSE")
    _git(repo, "commit", "-q", "-m", "entry")
    result = audit_committed_snapshot(repo)
    assert result["ok"], result["problems"]
    assert result["main_bytes"] == len("print('ok')\n")

    # A working-tree change must not make the committed gate pass or fail.
    (repo / "main.py").write_text("x" * 5000)
    assert audit_committed_snapshot(repo)["ok"]
    assert not audit_working_tree(repo)["ok"]


def test_snapshot_audit_rejects_an_oversized_main(tmp_path: Path) -> None:
    repo = tmp_path / "entry"
    repo.mkdir()
    _git(repo, "init", "-q")
    _git(repo, "config", "user.email", "t@example.invalid")
    _git(repo, "config", "user.name", "t")
    (repo / "main.py").write_text("x" * (LIMITS.main_bytes + 1))
    _git(repo, "add", "main.py")
    _git(repo, "commit", "-q", "-m", "too big")
    result = audit_committed_snapshot(repo)
    assert not result["ok"]
    assert any("main.py" in p for p in result["problems"])


def test_rule_snapshot_is_valid() -> None:
    assert validate_rule_snapshot(load_snapshot()) == []
