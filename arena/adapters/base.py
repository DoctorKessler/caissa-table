"""The arena's development-only bot contract.

This is NOT the make.fun protocol. Every adapter translates these calls into
its own interface (in-process function, UCI, JSON-lines subprocess, or the
official env HTTP trial).

A Python bot exposes::

    def choose(fen: str, moves: tuple[str, ...], limits: dict) -> str | dict | tuple

``moves`` is every UCI move from the start position, so an engine can
reconstruct repetition state. Returning a bare string is the common case;
a dict may carry ``uci``, ``nodes``, ``score_cp``, ``mate`` and ``pv``.
"""

from __future__ import annotations

import abc
from typing import Any, Iterable

from ..models import INVALID_PROTOCOL, TurnReply, TurnRequest


class AdapterError(RuntimeError):
    """An adapter could not produce a reply. ``code`` is a models error code."""

    def __init__(self, code: str, detail: str) -> None:
        super().__init__(f"{code}: {detail}")
        self.code = code
        self.detail = detail


class BotAdapter(abc.ABC):
    """One side of a game."""

    def __init__(self, spec: Any) -> None:
        self.spec = spec

    def reset(self, game_id: str) -> None:
        """Start a fresh game. Stateless engines may ignore this."""

    @abc.abstractmethod
    def choose(self, request: TurnRequest) -> TurnReply:
        """Return this side's move and optional telemetry."""

    def close(self) -> None:
        """Release processes or sockets."""

    def __enter__(self) -> "BotAdapter":
        return self

    def __exit__(self, *exc: Any) -> None:
        self.close()


def reply_from(value: Any, legal: Iterable[str] | None = None) -> TurnReply:
    """Normalize whatever a Python bot returned into a TurnReply.

    Never invents telemetry: absent fields stay ``None``.
    """
    if isinstance(value, TurnReply):
        return value
    if isinstance(value, str):
        return TurnReply(uci=value.strip())
    if isinstance(value, dict):
        uci = value.get("uci") or value.get("move") or value.get("bestmove")
        if not isinstance(uci, str):
            raise AdapterError(INVALID_PROTOCOL, f"reply dict has no uci/move: {value!r}")
        pv = value.get("pv") or value.get("principal_variation") or ()
        if isinstance(pv, str):
            pv = tuple(pv.split())
        return TurnReply(
            uci=uci.strip(),
            nodes=_opt_int(value.get("nodes")),
            score_cp=_opt_int(value.get("score_cp", value.get("score"))),
            mate=_opt_int(value.get("mate")),
            principal_variation=tuple(pv),
            raw=value,
        )
    if isinstance(value, (tuple, list)):
        if not value:
            raise AdapterError(INVALID_PROTOCOL, "empty reply sequence")
        return reply_from(value[0])
    raise AdapterError(INVALID_PROTOCOL, f"unsupported reply type {type(value).__name__}: {value!r}")


def _opt_int(value: Any) -> int | None:
    if value is None:
        return None
    try:
        return int(value)
    except (TypeError, ValueError):
        return None


__all__ = ["AdapterError", "BotAdapter", "reply_from"]
