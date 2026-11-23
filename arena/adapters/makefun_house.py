"""Local adapter around the exact alpha-beta house opponents in the kit."""

from __future__ import annotations

import json
import subprocess
from pathlib import Path
from typing import Any

from ..models import CRASH, INVALID_PROTOCOL, TurnReply
from .base import AdapterError, BotAdapter

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_BUNDLE = ROOT / "kit" / "tiny-chess-01-kit" / "tiny-chess-01-kit" / "program" / "env" / "server.mjs"
WORKER = ROOT / "arena" / "sandbox" / "makefun_house_worker.mjs"
SUPPORTED = frozenset({
    "depth-2", "depth-3", "depth-4", "nodes-100k", "nodes-250k", "nodes-500k",
    "nodes-1M", "nodes-2M",
})


class MakefunHouseAdapter(BotAdapter):
    """Serve exact kit alpha-beta moves through a persistent Node worker."""

    def __init__(self, spec: Any) -> None:
        super().__init__(spec)
        self._closed = False
        self._opponent = str(spec.settings.get("opponent", spec.id))
        if self._opponent not in SUPPORTED:
            raise AdapterError(INVALID_PROTOCOL, f"unsupported make.fun house opponent {self._opponent!r}")
        bundle = Path(spec.settings.get("bundle_path") or spec.path or DEFAULT_BUNDLE).resolve()
        if not bundle.is_file():
            raise AdapterError(INVALID_PROTOCOL, f"kit house bundle not found: {bundle}")
        node = str(spec.settings.get("node", "node"))
        try:
            self._process = subprocess.Popen(
                [node, str(WORKER), str(bundle), self._opponent],
                stdin=subprocess.PIPE,
                stdout=subprocess.PIPE,
                stderr=None,
                text=True,
                encoding="utf-8",
                bufsize=1,
            )
            ready = self._process.stdout.readline() if self._process.stdout else ""
            response = json.loads(ready)
            if not response.get("ready"):
                raise ValueError(response.get("error", "worker did not become ready"))
        except Exception as exc:  # noqa: BLE001 - adapter setup is a classified loss
            process = getattr(self, "_process", None)
            if process is not None and process.poll() is None:
                process.kill()
                process.wait()
            raise AdapterError(CRASH, f"cannot start local house worker: {exc}") from None

    def choose(self, request: Any) -> TurnReply:
        if self._closed or self._process.poll() is not None:
            raise AdapterError(CRASH, "local house worker is not running")
        try:
            assert self._process.stdin is not None and self._process.stdout is not None
            self._process.stdin.write(json.dumps({"moves": request.moves_uci}, separators=(",", ":")) + "\n")
            self._process.stdin.flush()
            line = self._process.stdout.readline()
            if not line:
                raise ValueError(f"worker exited with status {self._process.poll()}")
            result = json.loads(line)
            if result.get("error"):
                raise ValueError(result["error"])
            return TurnReply(
                uci=str(result["uci"]),
                nodes=int(result["nodes"]),
                score_cp=int(result["score_cp"]),
            )
        except Exception as exc:  # noqa: BLE001 - adapter errors become a classified loss
            raise AdapterError(CRASH, f"local house worker failed: {exc}") from None

    def close(self) -> None:
        if self._closed:
            return
        self._closed = True
        process = self._process
        if process.poll() is None:
            if process.stdin is not None:
                process.stdin.close()
            try:
                process.wait(timeout=3)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


__all__ = ["MakefunHouseAdapter"]
