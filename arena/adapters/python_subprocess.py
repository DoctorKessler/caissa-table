"""Isolated Python bot: one JSON line in, one out, in a separate process.

Two modes, both required by the research plan:

``per_turn``
    A fresh process for every move. Proves the bot is stateless: nothing can
    survive between calls except what is in the request.
``persistent``
    One process for the whole trial, like the contest's single ``main.py``.
    A hang is killed and the game is forfeited; the next call restarts it.

The worker is ``python -m arena.sandbox.worker <module> <function>``.
"""

from __future__ import annotations

import json
import queue
import subprocess
import sys
import threading
import time
from typing import Any

from ..models import CRASH, INVALID_PROTOCOL, NO_RESPONSE, TIMEOUT, TurnReply, TurnRequest
from .base import AdapterError, BotAdapter, reply_from


class PythonSubprocessAdapter(BotAdapter):
    def __init__(self, spec: Any, mode: str = "per_turn", python: str | None = None) -> None:
        super().__init__(spec)
        if not spec.entry or ":" not in spec.entry:
            raise AdapterError(INVALID_PROTOCOL, f"bot {spec.id} needs a 'module:function' entry")
        self.module, self.func = spec.entry.split(":", 1)
        self.mode = mode
        self.python = python or sys.executable
        self.move_limit_ms = int(spec.settings.get("move_limit_ms", 10_000))
        self._proc: subprocess.Popen[str] | None = None
        self._lines: queue.Queue[str | None] = queue.Queue()

    # ------------------------------------------------------------------ process
    def _start(self) -> subprocess.Popen[str]:
        proc = subprocess.Popen(
            [self.python, "-m", "arena.sandbox.worker", self.module, self.func],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            errors="replace",
            bufsize=1,
        )
        self._lines = queue.Queue()

        def pump() -> None:
            assert proc.stdout is not None
            for line in proc.stdout:
                self._lines.put(line)
            self._lines.put(None)

        threading.Thread(target=pump, daemon=True, name=f"bot-{self.spec.id}").start()
        return proc

    def _kill(self) -> None:
        if self._proc is not None and self._proc.poll() is None:
            self._proc.kill()
        self._proc = None

    def _exchange(self, payload: dict[str, Any], timeout_s: float) -> dict[str, Any]:
        proc = self._proc or self._start()
        self._proc = proc
        assert proc.stdin is not None
        try:
            proc.stdin.write(json.dumps(payload, separators=(",", ":")) + "\n")
            proc.stdin.flush()
        except (BrokenPipeError, OSError) as err:
            self._kill()
            raise AdapterError(CRASH, f"worker stdin closed: {err}") from None
        deadline = time.monotonic() + timeout_s
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                self._kill()
                raise AdapterError(TIMEOUT, f"no reply in {timeout_s:.2f}s")
            try:
                line = self._lines.get(timeout=remaining)
            except queue.Empty:
                self._kill()
                raise AdapterError(TIMEOUT, f"no reply in {timeout_s:.2f}s") from None
            if line is None:
                code = proc.poll()
                stderr = ""
                if proc.stderr is not None:
                    try:
                        stderr = proc.stderr.read()
                    except Exception:  # noqa: BLE001
                        stderr = ""
                self._kill()
                raise AdapterError(CRASH, f"worker exited ({code}): {stderr[-500:].strip()}")
            text = line.strip()
            if not text:
                continue
            try:
                out = json.loads(text)
            except ValueError:
                self._kill()
                raise AdapterError(INVALID_PROTOCOL, f"stdout is not JSON: {text[:200]!r}") from None
            if not isinstance(out, dict):
                raise AdapterError(INVALID_PROTOCOL, f"reply is not an object: {out!r}")
            if out.get("error"):
                raise AdapterError(CRASH, str(out["error"]))
            return out

    # ------------------------------------------------------------------ adapter
    def reset(self, game_id: str) -> None:
        if self.mode == "persistent" and self._proc is not None:
            self._exchange({"op": "ping"}, self.move_limit_ms / 1000.0)

    def choose(self, request: TurnRequest) -> TurnReply:
        payload = {
            "game_id": request.game_id,
            "initial_fen": request.initial_fen,
            "moves": list(request.moves_uci),
            "fen": request.fen,
            "side_to_move": request.side_to_move,
            "ply": request.ply,
            "limits": dict(request.limits),
        }
        timeout_s = max(0.05, self.move_limit_ms / 1000.0)
        out = self._exchange(payload, timeout_s)
        if self.mode == "per_turn":
            self._kill()
        reply = reply_from(out)
        if not reply.uci:
            raise AdapterError(NO_RESPONSE, "empty move")
        return reply

    def close(self) -> None:
        self._kill()


__all__ = ["PythonSubprocessAdapter"]
