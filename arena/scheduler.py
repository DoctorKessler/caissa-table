"""Match scheduling.

Every schedule is deterministic from (bots, openings, seed, format), pins the
opening and both bot versions in the game id, and gives each opening both
colours. Games are ordered so a paired A/B comparison is possible.
"""

from __future__ import annotations

import hashlib
import random
from dataclasses import dataclass
from typing import Sequence

from .models import BotSpec, GameSpec, Opening
from .openings import select
from .registry import version_key


def _game_id(parts: Sequence[str]) -> str:
    return hashlib.sha256("|".join(parts).encode()).hexdigest()[:16]


@dataclass(frozen=True)
class Schedule:
    kind: str
    games: list[GameSpec]

    def __len__(self) -> int:
        return len(self.games)

    def by_bot(self) -> dict[str, int]:
        counts: dict[str, int] = {}
        for game in self.games:
            counts[game.white.id] = counts.get(game.white.id, 0) + 1
            counts[game.black.id] = counts.get(game.black.id, 0) + 1
        return counts


def duel(
    a: BotSpec,
    b: BotSpec,
    openings: Sequence[Opening],
    games: int = 2,
    seed: int = 0,
    experiment_id: str | None = None,
    swap_colors: bool = True,
) -> Schedule:
    """A vs B. With ``swap_colors``, each opening is played with both colours."""
    if games < 1:
        raise ValueError("games must be >= 1")
    pairs = max(1, games // 2)
    picked = select(openings, pairs, seed)
    out: list[GameSpec] = []
    for i, opening in enumerate(picked):
        r = i * 2
        out.append(_spec(a, b, opening, seed + i * 2, r, experiment_id))
        if swap_colors:
            out.append(_spec(b, a, opening, seed + i * 2 + 1, r + 1, experiment_id))
    if games % 2 == 1:
        opening = picked[0]
        out.append(_spec(a if seed % 2 == 0 else b, b if seed % 2 == 0 else a, opening, seed + 999, len(out), experiment_id))
    return Schedule("duel", out[:games] if games % 2 == 1 else out)


def round_robin(
    bots: Sequence[BotSpec],
    openings: Sequence[Opening],
    games_per_pair: int = 2,
    seed: int = 0,
    experiment_id: str | None = None,
) -> Schedule:
    out: list[GameSpec] = []
    ordered = sorted(bots, key=lambda b: b.id)
    for i, a in enumerate(ordered):
        for b in ordered[i + 1 :]:
            sub = duel(a, b, openings, games_per_pair, seed + i * 1009, experiment_id)
            out.extend(sub.games)
    return Schedule("round_robin", out)


def gauntlet(
    challenger: BotSpec,
    opponents: Sequence[BotSpec],
    openings: Sequence[Opening],
    games_per_pair: int = 2,
    seed: int = 0,
    experiment_id: str | None = None,
) -> Schedule:
    out: list[GameSpec] = []
    for i, opp in enumerate(sorted(opponents, key=lambda b: b.id)):
        sub = duel(challenger, opp, openings, games_per_pair, seed + i * 7919, experiment_id)
        out.extend(sub.games)
    return Schedule("gauntlet", out)


def _spec(
    white: BotSpec,
    black: BotSpec,
    opening: Opening,
    seed: int,
    round_no: int,
    experiment_id: str | None,
) -> GameSpec:
    gid = _game_id(
        [
            experiment_id or "adhoc",
            opening.id,
            version_key(white),
            version_key(black),
            str(seed),
            str(round_no),
        ]
    )
    return GameSpec(
        game_id=gid,
        white=white,
        black=black,
        opening=opening,
        seed=seed,
        round=round_no,
        experiment_id=experiment_id,
        tags={"format": "paired" if round_no % 2 == 0 else "reversed"},
    )


def experiment_id(hypothesis: str, config: dict) -> str:
    import json

    h = hashlib.sha256(hypothesis.encode())
    h.update(json.dumps(config, sort_keys=True, separators=(",", ":")).encode())
    return h.hexdigest()[:16]


__all__ = ["Schedule", "duel", "experiment_id", "gauntlet", "round_robin"]
