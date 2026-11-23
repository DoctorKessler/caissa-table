"""Load a trusted lab bot callable from a generated source file."""

from __future__ import annotations

import hashlib
import importlib.util
import sys
from pathlib import Path
from typing import Any

from ..models import CRASH, INVALID_PROTOCOL, TurnRequest, TurnReply
from .base import AdapterError, BotAdapter, reply_from

_LOADED: dict[tuple[str, str], Any] = {}


def _load(path: Path, function: str):
    key = (str(path), function)
    if key in _LOADED:
        return _LOADED[key]
    name = "_arena_file_" + hashlib.sha256(str(path).encode()).hexdigest()[:16]
    spec = importlib.util.spec_from_file_location(name, path)
    if spec is None or spec.loader is None:
        raise AdapterError(INVALID_PROTOCOL, f"cannot load Python source file {path}")
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    try:
        spec.loader.exec_module(module)
    except Exception as exc:  # noqa: BLE001 - a broken lab bot is a classified loss
        sys.modules.pop(name, None)
        raise AdapterError(CRASH, f"cannot import {path}: {type(exc).__name__}: {exc}") from None
    callback = getattr(module, function, None)
    if not callable(callback):
        sys.modules.pop(name, None)
        raise AdapterError(INVALID_PROTOCOL, f"{path} has no callable {function!r}")
    _LOADED[key] = callback
    return callback


class PythonFileAdapter(BotAdapter):
    """In-process adapter for a generated or standalone Python source file."""

    def __init__(self, spec: Any) -> None:
        super().__init__(spec)
        if not spec.path:
            raise AdapterError(INVALID_PROTOCOL, f"bot {spec.id} has no Python file path")
        path = Path(spec.path).resolve()
        if not path.is_file():
            raise AdapterError(INVALID_PROTOCOL, f"Python bot source not found: {path}")
        self._function = _load(path, str(spec.settings.get("function", "choose")))

    def choose(self, request: TurnRequest) -> TurnReply:
        try:
            reply = reply_from(self._function(request.fen, request.moves_uci, dict(request.limits)))
        except AdapterError:
            raise
        except Exception as exc:  # noqa: BLE001 - an uncaught bot bug is a forfeit
            raise AdapterError(CRASH, f"{type(exc).__name__}: {exc}") from None
        if not reply.uci:
            raise AdapterError(INVALID_PROTOCOL, "empty move")
        return reply


__all__ = ["PythonFileAdapter"]
