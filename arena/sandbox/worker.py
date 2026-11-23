"""One bot decision, in a process of its own.

The parent writes one JSON request to stdin and reads one JSON reply from
stdout. Anything the bot prints to stdout corrupts that channel, which is
exactly the kind of protocol failure the arena must be able to see.
"""

from __future__ import annotations

import importlib
import json
import sys
import traceback
from pathlib import Path


def _reply(value: object) -> dict:
    if isinstance(value, str):
        return {"uci": value}
    if isinstance(value, dict):
        out = dict(value)
        if "move" in out and "uci" not in out:
            out["uci"] = out.pop("move")
        return out
    if isinstance(value, (tuple, list)) and value:
        return {"uci": str(value[0])}
    return {"uci": ""}


def main(argv: list[str]) -> int:
    if len(argv) != 3:
        print("usage: python -m arena.sandbox.worker <module> <function>", file=sys.stderr)
        return 2
    module_name, func_name = argv[1], argv[2]
    root = Path.cwd()
    if str(root) not in sys.path:
        sys.path.insert(0, str(root))
    try:
        module = importlib.import_module(module_name)
        func = getattr(module, func_name)
    except Exception:
        traceback.print_exc()
        print(json.dumps({"error": "import_failed"}))
        return 3
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
            if req.get("op") == "ping":
                print(json.dumps({"ok": True}), flush=True)
                continue
            value = func(req["fen"], tuple(req.get("moves") or ()), req.get("limits") or {})
            out = _reply(value)
        except Exception as err:  # noqa: BLE001 - report, do not swallow
            traceback.print_exc(file=sys.stderr)
            out = {"error": f"{type(err).__name__}: {err}"}
        print(json.dumps(out, separators=(",", ":")), flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
