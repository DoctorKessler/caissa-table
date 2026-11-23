"""Replay: re-apply a stored move list and prove it reaches the stored state."""

from __future__ import annotations

from typing import Any

import chess

from .referee import ContestPolicy, IllegalMove, Referee
from .storage import Store


def replay_game(row: dict[str, Any], policy: ContestPolicy | None = None) -> dict[str, Any]:
    """Rebuild one game from the database and compare it with the stored facts."""
    pol = policy or ContestPolicy()
    opening = (row.get("opening_moves") or "").split()
    try:
        ref = Referee(chess.STARTING_FEN, pol, initial_moves=tuple(opening))
    except Exception as err:  # noqa: BLE001 - a corrupt record is a finding
        return {"ok": False, "game": row["id"], "problems": [f"cannot rebuild: {err}"]}
    problems: list[str] = []
    for turn in sorted(row.get("turns", []), key=lambda t: t["ply"]):
        if turn.get("error"):
            continue
        uci = turn.get("uci")
        if not uci:
            problems.append(f"ply {turn['ply']}: no move and no error")
            continue
        try:
            ref.apply(uci)
        except IllegalMove as err:
            problems.append(f"ply {turn['ply']}: {err}")
            break
    if not problems:
        if ref.fen != row.get("final_fen"):
            problems.append(f"final fen differs: replay {ref.fen} != stored {row.get('final_fen')}")
        result = ref.result()
        if result is not None and result.result != row.get("result"):
            problems.append(f"result differs: replay {result.result} != stored {row.get('result')}")
        if len(ref.moves) != int(row.get("ply_count", 0)):
            problems.append(f"ply count differs: replay {len(ref.moves)} != stored {row.get('ply_count')}")
    return {"ok": not problems, "game": row["id"], "problems": problems, "fen": ref.fen}


def verify_experiment(store: Store, experiment_id: str | None = None, policy: ContestPolicy | None = None) -> dict[str, Any]:
    rows = store.games(experiment_id=experiment_id, limit=100_000)
    bad = []
    for row in rows:
        full = store.game(row["id"])
        if full is None:
            bad.append({"game": row["id"], "problems": ["missing"]})
            continue
        result = replay_game(full, policy)
        if not result["ok"]:
            bad.append(result)
    return {"games": len(rows), "ok": len(rows) - len(bad), "failures": bad}


__all__ = ["replay_game", "verify_experiment"]
