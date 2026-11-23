"""The JSON command-line contract used by the game and by other agents."""

from __future__ import annotations

import hashlib
import json

from rating.cli import main


def run(tmp_path, capsys, *argv):
    code = main(["--db", str(tmp_path / "cli.sqlite3"), *argv])
    return code, json.loads(capsys.readouterr().out)


def digest(n: int) -> str:
    return f"{n:064x}"


def test_cli_registers_records_closes_and_prints_the_snapshot(tmp_path, capsys):
    code, registered = run(tmp_path, capsys, "register")
    assert code == 0 and registered["ok"] is True
    pool = registered["pools"][0]
    assert pool["pool_id"] == "standard-rapid-v1"
    assert [opponent["opponent_id"] for opponent in pool["opponents"]] == [
        "caissa-100", "caissa-300", "caissa-1k", "caissa-4k", "caissa-16k",
    ]

    code, receipt = run(
        tmp_path, capsys, "record", "--player", "alice", "--opponent", "caissa-300",
        "--score", "win", "--match-id", "g-1", "--termination", "checkmate",
        "--pgn-sha256", digest(9),
    )
    assert code == 0
    assert receipt["status"] == "pending" and receipt["pending"] is True
    assert receipt["pgn_sha256"] == digest(9)

    code, closed = run(tmp_path, capsys, "close", "--period", "2026-W47")
    assert code == 0
    assert closed["matches_applied"] == 1
    snapshot = closed["snapshots"][0]
    assert snapshot["player_id"] == "alice"
    assert snapshot["rated_games"] == 1
    assert snapshot["rating"] > 1500
    assert snapshot["provisional"] is True
    assert snapshot["interval95"][0] < snapshot["rating"] < snapshot["interval95"][1]

    code, shot = run(tmp_path, capsys, "snapshot", "--player", "alice")
    assert code == 0 and shot["snapshot"] == snapshot

    code, verified = run(tmp_path, capsys, "verify")
    assert code == 0 and verified["ok"] is True


def test_cli_works_without_a_separate_register_call(tmp_path, capsys):
    code, shot = run(tmp_path, capsys, "snapshot", "--player", "newcomer")
    assert code == 0
    assert shot["snapshot"]["rating"] == 1500.0
    assert shot["snapshot"]["rated_games"] == 0
    assert shot["snapshot"]["provisional"] is True


def test_cli_duplicate_succeeds_and_a_changed_result_is_refused(tmp_path, capsys):
    argv = [
        "record", "--player", "alice", "--opponent", "caissa-100",
        "--score", "win", "--match-id", "g-1", "--termination", "resignation",
        "--pgn-sha256", digest(3),
    ]
    assert run(tmp_path, capsys, *argv)[1]["status"] == "pending"
    code, duplicate = run(tmp_path, capsys, *argv)
    assert code == 0 and duplicate["status"] == "duplicate"

    argv[6] = "loss"
    code, refused = run(tmp_path, capsys, *argv)
    assert code == 1
    assert refused["ok"] is False
    assert refused["error_type"] == "ContradictoryResult"


def test_cli_refuses_an_unknown_opponent_or_pool(tmp_path, capsys):
    code, refused = run(
        tmp_path, capsys, "record", "--player", "alice", "--opponent", "not-a-bot",
        "--score", "win", "--match-id", "g-1", "--termination", "checkmate",
        "--pgn-sha256", digest(1),
    )
    assert code == 1 and refused["error_type"] == "UnknownOpponent"

    code, refused = run(
        tmp_path, capsys, "snapshot", "--player", "alice", "--pool", "not-a-pool",
    )
    assert code == 1 and refused["error_type"] == "UnknownPool"


def test_cli_refuses_a_non_rating_score(tmp_path, capsys):
    try:
        run(
            tmp_path, capsys, "record", "--player", "alice", "--opponent", "caissa-100",
            "--score", "0.73", "--match-id", "g-1", "--termination", "checkmate",
            "--pgn-sha256", digest(1),
        )
    except SystemExit as exc:  # argparse rejects it before the service runs
        assert exc.code == 2
    else:  # pragma: no cover - argparse must never accept a win probability
        raise AssertionError("an engine win probability was accepted as a score")


def test_cli_hashes_a_pgn_file(tmp_path, capsys):
    pgn = tmp_path / "game.pgn"
    pgn.write_text('[Event "test"]\n\n1. e4 e5 1-0\n', encoding="utf-8")
    code, receipt = run(
        tmp_path, capsys, "record", "--player", "alice", "--opponent", "caissa-100",
        "--score", "win", "--match-id", "g-1", "--termination", "checkmate",
        "--pgn", str(pgn),
    )
    assert code == 0
    assert receipt["pgn_sha256"] == hashlib.sha256(pgn.read_bytes()).hexdigest()
