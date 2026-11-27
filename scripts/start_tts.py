"""Start the Chatterbox Turbo speech service or check that it is ready.

    python scripts/start_tts.py --check
    python scripts/start_tts.py --mock --port 8766

Loads the model in the service process. The shipping environment is locked in
services/tts/requirements.lock.txt; the game only talks to loopback HTTP.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SERVICE = ROOT / "services" / "tts"
PYTHON = SERVICE / ".venv-shipping" / "Scripts" / "python.exe"
LOG_FILE = ROOT / "tmp" / "tts-server.log"
PID_FILE = ROOT / "tmp" / "tts-server.pid"


def _health(port: int, timeout: float = 2.0) -> dict | None:
    try:
        with urllib.request.urlopen(f"http://127.0.0.1:{port}/health", timeout=timeout) as response:
            return json.loads(response.read().decode("utf-8"))
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError, OSError):
        return None


def start(port: int, mock: bool) -> subprocess.Popen:
    if not PYTHON.is_file():
        raise SystemExit(
            "TTS environment missing. Follow services/tts/README.md to sync "
            "services/tts/.venv-shipping with Python 3.13.12 and uv."
        )

    LOG_FILE.parent.mkdir(parents=True, exist_ok=True)
    environment = os.environ.copy()
    environment["TTS_PORT"] = str(port)
    if mock:
        environment["TTS_MOCK"] = "1"

    flags = 0
    if os.name == "nt":
        flags = 0x00000008 | 0x00000200  # DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP

    with LOG_FILE.open("ab") as log:
        process = subprocess.Popen(
            [str(PYTHON), str(SERVICE / "app.py")],
            cwd=str(SERVICE),
            env=environment,
            stdout=log,
            stderr=subprocess.STDOUT,
            stdin=subprocess.DEVNULL,
            creationflags=flags,
            close_fds=True,
        )
    PID_FILE.write_text(str(process.pid), encoding="utf-8")
    return process


def wait_until_ready(port: int, timeout: float) -> dict | None:
    deadline = time.time() + timeout
    while time.time() < deadline:
        body = _health(port)
        if body and body.get("ready"):
            return body
        if body and body.get("error"):
            return body
        time.sleep(2.0)
    return _health(port)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--mock", action="store_true", help="start without model weights")
    parser.add_argument("--check", action="store_true", help="wait for ready and exit 0/1")
    parser.add_argument("--timeout", type=float, default=420.0)
    args = parser.parse_args(argv)

    body = _health(args.port)
    if body and body.get("ready"):
        print(json.dumps({"ok": True, "already_running": True, **body}, indent=2))
        return 0

    process = start(args.port, args.mock)

    if args.check:
        body = wait_until_ready(args.port, args.timeout)
        ok = bool(body and body.get("ready"))
        tail = ""
        if LOG_FILE.is_file():
            tail = "\n".join(LOG_FILE.read_text(encoding="utf-8", errors="replace").splitlines()[-15:])
        print(json.dumps({
            "ok": ok,
            "pid": process.pid,
            "url": f"http://127.0.0.1:{args.port}",
            "health": body,
            "log": str(LOG_FILE),
            "log_tail": "" if ok else tail,
        }, indent=2))
        return 0 if ok else 1

    print(json.dumps({
        "ok": True,
        "pid": process.pid,
        "url": f"http://127.0.0.1:{args.port}",
        "log": str(LOG_FILE),
    }, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
