"""Opening suites.

The lab's book is extracted from the official kit's env bundle (the same 40
lines the house uses), so local tests exercise the openings the contest plays.
A held-out suite is kept in ``config/openings-heldout.json`` and is never used
for tuning.
"""

from __future__ import annotations

import json
import random
from pathlib import Path
from typing import Iterable, Sequence

from .models import Opening

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_BOOK = ROOT / "config" / "openings.json"
HELDOUT_BOOK = ROOT / "config" / "openings-heldout.json"


def load_book(path: Path | str | None = None) -> list[Opening]:
    p = Path(path) if path else DEFAULT_BOOK
    if not p.exists():
        return _fallback_book()
    data = json.loads(p.read_text(encoding="utf-8"))
    rows = data.get("openings", data) if isinstance(data, dict) else data
    out: list[Opening] = []
    for row in rows:
        moves = row["moves"] if isinstance(row["moves"], list) else row["moves"].split()
        out.append(
            Opening(
                id=str(row["id"]),
                name=str(row.get("name", row["id"])),
                moves=tuple(moves),
                split=str(row.get("split", "main")),
            )
        )
    return out


def from_gauntlet(path: Path | str) -> list[Opening]:
    """Read a practice instance's env gauntlet into openings."""
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    out = []
    for game in data.get("games", []):
        op = game["opening"]
        out.append(
            Opening(id=str(op["id"]), name=str(op.get("name", op["id"])), moves=tuple(op["moves"]), split="practice")
        )
    return out


def suites() -> dict[str, list[Opening]]:
    main = load_book()
    out = {"main": main, "balanced": balanced(main), "all": main}
    if HELDOUT_BOOK.exists():
        out["heldout"] = load_book(HELDOUT_BOOK)
    return out


def balanced(openings: Sequence[Opening], limit: int = 16) -> list[Opening]:
    """A spread across 1.e4, 1.d4 and flank openings, deterministic."""
    buckets: dict[str, list[Opening]] = {"e4": [], "d4": [], "other": []}
    for op in openings:
        first = op.moves[0] if op.moves else ""
        if first.startswith("e2"):
            buckets["e4"].append(op)
        elif first.startswith("d2"):
            buckets["d4"].append(op)
        else:
            buckets["other"].append(op)
    out: list[Opening] = []
    per = max(1, limit // 3)
    for key in ("e4", "d4", "other"):
        out.extend(buckets[key][:per])
    return out


def select(openings: Sequence[Opening], count: int, seed: int = 0) -> list[Opening]:
    """Deterministic sample without replacement, cycling if ``count`` is larger."""
    if not openings:
        raise ValueError("empty opening suite")
    rng = random.Random(seed)
    pool = list(openings)
    rng.shuffle(pool)
    out: list[Opening] = []
    while len(out) < count:
        out.extend(pool[: count - len(out)])
    return out


def _fallback_book() -> list[Opening]:
    """The six practice openings, if the generated book is missing."""
    return [
        Opening("semi-slav", "Semi-Slav Defence", ("d2d4", "d7d5", "c2c4", "c7c6", "b1c3", "g8f6", "e2e3", "e7e6")),
        Opening("sicilian-najdorf", "Sicilian Defence, Open with 2...d6", ("e2e4", "c7c5", "g1f3", "d7d6", "d2d4", "c5d4", "f3d4", "g8f6")),
        Opening("italian-game", "Italian Game", ("e2e4", "e7e5", "g1f3", "b8c6", "f1c4", "f8c5", "c2c3", "g8f6")),
        Opening("ruy-lopez-berlin", "Ruy Lopez, Berlin Defence", ("e2e4", "e7e5", "g1f3", "b8c6", "f1b5", "g8f6", "e1g1", "f6e4")),
        Opening("slav-defence", "Slav Defence", ("d2d4", "d7d5", "c2c4", "c7c6", "g1f3", "g8f6", "b1c3", "d5c4")),
        Opening("philidor-defence", "Philidor Defence", ("e2e4", "e7e5", "g1f3", "d7d6", "d2d4", "g8f6", "b1c3", "b8d7")),
    ]


__all__ = ["DEFAULT_BOOK", "HELDOUT_BOOK", "balanced", "from_gauntlet", "load_book", "select", "suites"]
