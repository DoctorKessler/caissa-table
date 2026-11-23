"""Scripted, seeded-random and deliberately broken adapters.

These exist to prove the referee's failure handling: a crash, a hang, an
illegal move and malformed output must each produce a distinct, stored outcome.
"""

from __future__ import annotations

import hashlib
import random
import time
from typing import Any, Sequence

from ..models import INVALID_PROTOCOL, ILLEGAL_MOVE, TurnReply, TurnRequest
from .base import AdapterError, BotAdapter


class ScriptedAdapter(BotAdapter):
    """Plays a fixed legal sequence; used for replay and edge-case fixtures."""

    def __init__(self, spec: Any, moves: Sequence[str]) -> None:
        super().__init__(spec)
        self.moves = list(moves)
        self.index = 0

    def reset(self, game_id: str) -> None:
        self.index = 0

    def choose(self, request: TurnRequest) -> TurnReply:
        if self.index >= len(self.moves):
            raise AdapterError(INVALID_PROTOCOL, "script exhausted")
        move = self.moves[self.index]
        self.index += 1
        return TurnReply(uci=move, nodes=0, score_cp=0)


class RandomLegalAdapter(BotAdapter):
    """Uniform legal move from an explicit seed: a sanity baseline, never a bot."""

    def __init__(self, spec: Any, seed: int = 0) -> None:
        super().__init__(spec)
        self.seed = seed
        self._rng = random.Random(seed)
        self._game = ""

    def reset(self, game_id: str) -> None:
        self._game = game_id
        # Derive from (seed, game) so replay is exact and games differ.
        h = hashlib.sha256(f"{self.seed}:{game_id}".encode()).digest()
        self._rng = random.Random(int.from_bytes(h[:8], "big"))

    def choose(self, request: TurnRequest) -> TurnReply:
        import chess

        board = chess.Board(request.fen)
        moves = [m.uci() for m in board.legal_moves]
        if not moves:
            raise AdapterError(INVALID_PROTOCOL, "no legal moves")
        return TurnReply(uci=sorted(moves)[self._rng.randrange(len(moves))], nodes=0)


class FailureAdapter(BotAdapter):
    """A bot that fails on purpose. ``mode`` picks the failure class."""

    MODES = ("crash", "illegal", "hang", "garbage", "resign")

    def __init__(self, spec: Any, mode: str = "crash", hang_seconds: float = 3.0) -> None:
        super().__init__(spec)
        if mode not in self.MODES:
            raise ValueError(f"mode must be one of {self.MODES}")
        self.mode = mode
        self.hang_seconds = hang_seconds

    def choose(self, request: TurnRequest) -> TurnReply:
        if self.mode == "crash":
            raise RuntimeError("deliberate crash")
        if self.mode == "illegal":
            return TurnReply(uci="a1a8")
        if self.mode == "garbage":
            raise AdapterError(INVALID_PROTOCOL, '{"bestmove": null}')
        if self.mode == "hang":
            time.sleep(self.hang_seconds)
            return TurnReply(uci="a1a8")
        raise AdapterError(ILLEGAL_MOVE, "resign-by-adapter")


__all__ = ["FailureAdapter", "RandomLegalAdapter", "ScriptedAdapter"]
