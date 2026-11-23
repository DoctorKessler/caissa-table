"""Adapters translate the arena's common contract into each bot's own interface."""

from .base import AdapterError, BotAdapter, reply_from
from .python_callable import PythonCallableAdapter
from .scripted import FailureAdapter, RandomLegalAdapter, ScriptedAdapter
from .uci import UCIProcessAdapter

__all__ = [
    "AdapterError",
    "BotAdapter",
    "FailureAdapter",
    "PythonCallableAdapter",
    "RandomLegalAdapter",
    "ScriptedAdapter",
    "UCIProcessAdapter",
    "reply_from",
]
