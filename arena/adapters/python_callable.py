"""In-process adapter for a lab Python bot (fast, trusted, not isolated)."""

from __future__ import annotations

import importlib
import sys
from pathlib import Path
from typing import Any, Callable

from ..models import CRASH, INVALID_PROTOCOL, TurnReply, TurnRequest
from .base import AdapterError, BotAdapter, reply_from

_LOADED: dict[str, Callable[..., Any]] = {}


def load_entry(entry: str) -> Callable[..., Any]:
    """Resolve ``module:function`` to a callable, importing only once."""
    if entry in _LOADED:
        return _LOADED[entry]
    if ":" not in entry:
        raise AdapterError(INVALID_PROTOCOL, f"entry must be 'module:function', got {entry!r}")
    module_name, func_name = entry.split(":", 1)
    root = Path(__file__).resolve().parents[2]
    if str(root) not in sys.path:
        sys.path.insert(0, str(root))
    try:
        module = importlib.import_module(module_name)
    except Exception as err:  # noqa: BLE001 - a broken bot is data, not a crash of the lab
        raise AdapterError(CRASH, f"cannot import {module_name}: {err!r}") from None
    try:
        func = getattr(module, func_name)
    except AttributeError:
        raise AdapterError(INVALID_PROTOCOL, f"{module_name} has no {func_name}") from None
    _LOADED[entry] = func
    return func


class PythonCallableAdapter(BotAdapter):
    """Calls a Python function in the arena's own process.

    Use this for trusted lab engines and quick prototypes. A hang here hangs
    the runner; use :class:`arena.adapters.python_subprocess.PythonSubprocessAdapter`
    when a hard timeout or statelessness proof matters.
    """

    def __init__(self, spec: Any) -> None:
        super().__init__(spec)
        if not spec.entry:
            raise AdapterError(INVALID_PROTOCOL, f"bot {spec.id} has no entry")
        self._fn = load_entry(spec.entry)

    def choose(self, request: TurnRequest) -> TurnReply:
        try:
            value = self._fn(request.fen, request.moves_uci, dict(request.limits))
        except AdapterError:
            raise
        except Exception as err:  # noqa: BLE001 - classify a bot crash, never mask it
            raise AdapterError(CRASH, f"{type(err).__name__}: {err}") from None
        reply = reply_from(value)
        if not reply.uci:
            raise AdapterError(INVALID_PROTOCOL, "empty move")
        return reply


__all__ = ["PythonCallableAdapter", "load_entry"]
