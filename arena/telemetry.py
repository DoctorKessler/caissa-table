"""Cheap instrumentation: timing, node counts, failure classes."""

from __future__ import annotations

from collections import Counter
from typing import Iterable, Sequence

from .models import FORFEIT_CODES, TurnRecord

FAILURE_CLASSES = {
    "illegal_move": "rule violation",
    "no_response": "no reply",
    "timeout": "hang / too slow",
    "crash": "process death or exception",
    "invalid_protocol": "malformed output",
    "resigned": "resignation",
    "abandoned": "program exited mid-game",
}


def classify(error: str | None) -> str:
    return FAILURE_CLASSES.get(error or "", "none" if not error else error)


def summarize(turns: Iterable[TurnRecord]) -> dict[str, object]:
    rows = list(turns)
    if not rows:
        return {"turns": 0, "elapsed_ms_total": 0.0, "elapsed_ms_max": 0.0, "nodes_total": 0, "errors": {}}
    elapsed = [float(t.elapsed_ms) for t in rows]
    nodes = [int(t.nodes) for t in rows if t.nodes is not None]
    errors = Counter(t.error for t in rows if t.error)
    return {
        "turns": len(rows),
        "elapsed_ms_total": round(sum(elapsed), 1),
        "elapsed_ms_mean": round(sum(elapsed) / len(elapsed), 1),
        "elapsed_ms_max": round(max(elapsed), 1),
        "nodes_total": sum(nodes),
        "nodes_max": max(nodes) if nodes else None,
        "errors": dict(errors),
    }


def per_bot(turns: Sequence[TurnRecord], white: str, black: str) -> dict[str, dict[str, object]]:
    return {
        white: summarize(t for t in turns if t.mover == "white"),
        black: summarize(t for t in turns if t.mover == "black"),
    }


def is_forfeit(error: str | None) -> bool:
    return bool(error) and error in FORFEIT_CODES


__all__ = ["FAILURE_CLASSES", "classify", "is_forfeit", "per_bot", "summarize"]
