"""UCI front end for a shared Chessbot Gauntlet bot.

Wraps the pinned Caissa binary so the bot can be loaded in any free chess GUI.
The node budget and UCI options come from ``bot.json`` beside this file, so the
bot plays the same strength here as it does in the arena.

    python uci_bot.py

Speaks UCI on stdin/stdout. Every ``go`` is replaced with ``go nodes N``: the
bot never reads a clock and always answers at the same strength.
"""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def main() -> int:
    config_path = HERE / "bot.json"
    if not config_path.is_file():
        print(f"missing {config_path.name} beside uci_bot.py", file=sys.stderr)
        return 2
    config = json.loads(config_path.read_text(encoding="utf-8"))
    engine = Path(config["engine"])
    if not engine.is_absolute():
        engine = HERE / engine
    if not engine.is_file():
        print(f"engine not found: {engine}", file=sys.stderr)
        return 2

    name = str(config.get("name") or "Chessbot Gauntlet bot")
    nodes = int(config.get("nodes") or 5000)
    options = dict(config.get("options") or {})

    proc = subprocess.Popen(
        [str(engine)],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
        text=True,
        encoding="utf-8",
        errors="replace",
        bufsize=1,
    )
    assert proc.stdin is not None and proc.stdout is not None

    def send(text: str) -> None:
        proc.stdin.write(text + "\n")
        proc.stdin.flush()

    def read_until(done) -> bool:
        """Relay engine output, renaming the engine, until ``done(line)``."""
        while True:
            line = proc.stdout.readline()
            if not line:
                return False
            line = line.rstrip("\r\n")
            if line.startswith("id name "):
                print(f"id name {name}", flush=True)
            else:
                print(line, flush=True)
            if done(line):
                return True

    for raw in sys.stdin:
        command = raw.strip()
        if not command:
            continue
        if command == "uci":
            send("uci")
            if not read_until(lambda line: line == "uciok"):
                return 1
            for key, value in options.items():
                if isinstance(value, bool):
                    value = "true" if value else "false"
                send(f"setoption name {key} value {value}")
            send("isready")
            if not read_until(lambda line: line == "readyok"):
                return 1
        elif command.startswith("go"):
            send(f"go nodes {nodes}")
            if not read_until(lambda line: line.startswith("bestmove")):
                return 1
        elif command == "quit":
            send("quit")
            break
        else:
            send(command)
    try:
        proc.wait(timeout=5)
    except subprocess.TimeoutExpired:
        proc.kill()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
