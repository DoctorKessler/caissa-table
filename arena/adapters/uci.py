"""UCI engine adapter for Stockfish and other external comparators."""

from __future__ import annotations

import queue
import shutil
import subprocess
import threading
import time
from pathlib import Path
from typing import Any

from ..models import CRASH, INVALID_PROTOCOL, TIMEOUT, TurnReply, TurnRequest
from .base import AdapterError, BotAdapter

ROOT = Path(__file__).resolve().parents[2]
START_FEN = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1"


class UCIProcessAdapter(BotAdapter):
    """A real UCI engine. Uses ``go nodes`` or ``go depth``, never a clock.

    A clock is acceptable for a human-facing analysis tool but never for a
    contest bot, so the default is a fixed node count.
    """

    def __init__(self, spec: Any) -> None:
        super().__init__(spec)
        self.go = dict(spec.settings.get("go") or {"nodes": 100_000})
        self.move_limit_ms = int(spec.settings.get("move_limit_ms", 10_000))
        self.startup_ms = int(spec.settings.get("startup_ms", 20_000))
        self._proc: subprocess.Popen[str] | None = None
        self._lines: queue.Queue[str | None] = queue.Queue()
        self._game_started = False

    # ------------------------------------------------------------------ process
    def _command(self) -> list[str]:
        raw = self.spec.path or self.spec.id
        args = list(self.spec.settings.get("args") or [])
        resolved = shutil.which(raw)
        if resolved is None:
            raise AdapterError(CRASH, f"engine executable not found: {raw!r}")
        return [resolved, *[str(a) for a in args]]

    def _start(self) -> None:
        proc = subprocess.Popen(
            self._command(),
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL,
            text=True,
            encoding="utf-8",
            errors="replace",
            bufsize=1,
        )
        self._proc = proc
        self._lines = queue.Queue()

        def pump() -> None:
            assert proc.stdout is not None
            for line in proc.stdout:
                self._lines.put(line)
            self._lines.put(None)

        threading.Thread(target=pump, daemon=True, name=f"uci-{self.spec.id}").start()
        self._send("uci")
        self._await(lambda line: line.strip() == "uciok", self.startup_ms / 1000.0)
        self._apply_options()
        self._send("isready")
        self._await(lambda line: line.strip() == "readyok", self.startup_ms / 1000.0)

    def _apply_options(self) -> None:
        """Send ``setoption`` for each configured UCI option, after ``uciok``.

        ``{root}`` in a value expands to the repository root so a registry can
        name a relative EvalFile and still hand the engine an absolute path.
        """
        options = self.spec.settings.get("options") or {}
        for name, value in options.items():
            if isinstance(value, bool):
                value = "true" if value else "false"
            text = str(value).replace("{root}", str(ROOT))
            self._send(f"setoption name {name} value {text}")

    def _send(self, text: str) -> None:
        assert self._proc is not None and self._proc.stdin is not None
        try:
            self._proc.stdin.write(text + "\n")
            self._proc.stdin.flush()
        except (BrokenPipeError, OSError) as err:
            self._kill()
            raise AdapterError(CRASH, f"engine stdin closed: {err}") from None

    def _await(self, predicate: Any, timeout_s: float) -> list[str]:
        seen: list[str] = []
        deadline = time.monotonic() + timeout_s
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                self._kill()
                raise AdapterError(TIMEOUT, f"engine silent for {timeout_s:.2f}s")
            try:
                line = self._lines.get(timeout=remaining)
            except queue.Empty:
                self._kill()
                raise AdapterError(TIMEOUT, f"engine silent for {timeout_s:.2f}s") from None
            if line is None:
                self._kill()
                raise AdapterError(CRASH, "engine exited")
            seen.append(line.rstrip("\r\n"))
            if predicate(line):
                return seen

    def _kill(self) -> None:
        if self._proc is not None and self._proc.poll() is None:
            self._proc.kill()
        self._proc = None

    # ------------------------------------------------------------------ adapter
    def reset(self, game_id: str) -> None:
        if self._proc is None:
            self._start()
        self._send("ucinewgame")
        self._send("isready")
        self._await(lambda line: line.strip() == "readyok", self.startup_ms / 1000.0)
        self._game_started = True

    def choose(self, request: TurnRequest) -> TurnReply:
        if self._proc is None:
            self.reset(request.game_id)
        self._send(self._position_command(request))
        go = " ".join(f"{k} {v}" for k, v in self.go.items())
        self._send(f"go {go}")
        lines = self._await(lambda line: line.startswith("bestmove"), self.move_limit_ms / 1000.0)
        best = ""
        nodes = None
        score = None
        mate = None
        pv: tuple[str, ...] = ()
        for line in lines:
            if line.startswith("bestmove"):
                parts = line.split()
                best = parts[1] if len(parts) > 1 else ""
            elif line.startswith("info"):
                parts = line.split()
                if "nodes" in parts:
                    try:
                        nodes = int(parts[parts.index("nodes") + 1])
                    except (ValueError, IndexError):
                        pass
                if "score" in parts:
                    try:
                        kind = parts[parts.index("score") + 1]
                        value = int(parts[parts.index("score") + 2])
                        if kind == "cp":
                            score = value
                        elif kind == "mate":
                            mate = value
                    except (ValueError, IndexError):
                        pass
                if "pv" in parts:
                    pv = tuple(parts[parts.index("pv") + 1 :][:12])
        if not best or best == "(none)":
            raise AdapterError(INVALID_PROTOCOL, "engine returned no bestmove")
        return TurnReply(uci=best, nodes=nodes, score_cp=score, mate=mate, principal_variation=pv)

    def _position_command(self, request: TurnRequest) -> str:
        """The base position plus the game history, never the current FEN alone.

        UCI applies ``moves`` *after* the base, so pairing the current FEN with
        the full move list would replay the game twice and hand the engine a
        position with the wrong side to move.
        """
        start = request.initial_fen or START_FEN
        base = "startpos" if start == START_FEN else f"fen {start}"
        pos = f"position {base}"
        if request.moves_uci:
            pos += " moves " + " ".join(request.moves_uci)
        return pos

    def close(self) -> None:
        if self._proc is not None and self._proc.poll() is None:
            try:
                self._send("quit")
                self._proc.wait(timeout=2)
            except Exception:  # noqa: BLE001 - closing is best-effort
                self._kill()
        self._proc = None


def find_stockfish() -> str | None:
    """A Stockfish binary on PATH, if the lab has one."""
    for name in ("stockfish", "stockfish.exe"):
        found = shutil.which(name)
        if found:
            return found
    for candidate in (
        Path("vendor/stockfish/stockfish.exe"),
        Path("vendor/stockfish/stockfish"),
    ):
        if candidate.exists():
            return str(candidate.resolve())
    return None


__all__ = ["UCIProcessAdapter", "find_stockfish"]
