"""Adapter construction from a BotSpec."""

from __future__ import annotations

from typing import Any

from ..models import INVALID_PROTOCOL
from .base import AdapterError, BotAdapter
from .makefun_house import MakefunHouseAdapter
from .python_file import PythonFileAdapter
from .python_callable import PythonCallableAdapter
from .python_subprocess import PythonSubprocessAdapter
from .scripted import FailureAdapter, RandomLegalAdapter, ScriptedAdapter
from .uci import UCIProcessAdapter


def build_adapter(spec: Any) -> BotAdapter:
    kind = spec.kind
    settings = dict(spec.settings or {})
    if spec.unavailable:
        raise AdapterError(INVALID_PROTOCOL, f"{spec.id} is unavailable: {spec.unavailable}")
    if kind == "python_callable":
        return PythonCallableAdapter(spec)
    if kind == "python_file":
        return PythonFileAdapter(spec)
    if kind == "python_subprocess":
        return PythonSubprocessAdapter(spec, mode=str(settings.get("mode", "per_turn")))
    if kind == "uci":
        return UCIProcessAdapter(spec)
    if kind == "random_legal":
        return RandomLegalAdapter(spec, seed=int(settings.get("seed", 0)))
    if kind == "failure":
        return FailureAdapter(spec, mode=str(settings.get("mode", "crash")))
    if kind == "scripted":
        return ScriptedAdapter(spec, moves=settings.get("moves") or [])
    if kind == "official_entry":
        raise AdapterError(
            INVALID_PROTOCOL,
            "an official entry is not a duel adapter: run it through arena.adapters.official_env",
        )
    if kind == "makefun_house":
        return MakefunHouseAdapter(spec)
    raise AdapterError(INVALID_PROTOCOL, f"unknown bot kind {kind!r}")


__all__ = ["build_adapter"]
