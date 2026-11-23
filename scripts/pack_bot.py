"""Package one arena bot so a friend can play it in a free chess GUI.

    python scripts/pack_bot.py --bot caissa-fast --name "Kestrel (test)" --out dist

The package is self-contained apart from Python 3: the pinned engine binary,
the UCI shim, the bot's settings, a double-click launcher, a short README and
the upstream license notice. Nothing in it talks to the network.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from arena.registry import BotRegistry  # noqa: E402

SHIM = ROOT / "share" / "uci_bot.py"

LICENSE = """Caissa chess engine
Copyright (c) 2021-2026 Michal Witanowski
https://github.com/Witek902/Caissa

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
"""

README = """# {name}

A chess bot from the Chessbot Gauntlet project, packaged so you can play it.

It always thinks for exactly {nodes} nodes per move, so it plays the same
strength every game and never depends on your computer's speed or the clock.

## Play it (5 minutes, all free)

1. Download Cute Chess (free, open source): https://cutechess.com/
   Any chess GUI that accepts UCI engines works; Cute Chess is the simplest.
2. In the GUI, add a new engine and point it at `play.bat` in this folder.
   If your GUI asks for a command directly, use:
   `python uci_bot.py`
3. Start a game. Set the time control to anything you like; the bot ignores it
   and uses its {nodes}-node budget.

`play.bat` needs Python 3 on PATH. If you don't have it, install it from
https://www.python.org/downloads/windows/ (tick "Add python.exe to PATH").

## What I need back

Please save the games as PGN from the GUI and send them over, with a line on
how each one felt: too strong, too weak, predictable, weird, fun. That is the
feedback that shapes the bot's personality.

## What's inside

| File | Purpose |
| --- | --- |
| `engine/caissa.exe` | Pinned Caissa 2.0 engine (MIT), sha256 `{engine_sha}` |
| `uci_bot.py` | UCI shim: fixed node budget and bot options |
| `bot.json` | Bot name, engine path, node budget, UCI options |
| `play.bat` | Launcher for the GUI |
| `NOTICE.txt` | Upstream license text |
"""

LAUNCHER = '@echo off\r\npython "%~dp0uci_bot.py"\r\n'


def slug(text: str) -> str:
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-") or "bot"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bot", default="caissa-fast", help="registry id to package")
    parser.add_argument("--name", default=None, help="display name the opponent sees")
    parser.add_argument("--nodes", type=int, default=None, help="override the node budget")
    parser.add_argument("--out", default="dist", help="directory for the package and zip")
    args = parser.parse_args()

    registry = BotRegistry.from_yaml()
    spec = registry.get(args.bot)
    if spec.kind != "uci" or not spec.path:
        print(f"{args.bot} is not a packaged UCI bot (kind={spec.kind})")
        return 1
    engine = Path(spec.path)
    if not engine.is_file():
        print(f"engine binary missing: {engine}")
        return 1

    name = args.name or spec.name
    nodes = args.nodes or int((spec.settings.get("go") or {}).get("nodes") or 5000)
    options = {k: v for k, v in (spec.settings.get("options") or {}).items()}
    engine_sha = sha256(engine)

    package = Path(args.out) / slug(name)
    if package.exists():
        shutil.rmtree(package)
    (package / "engine").mkdir(parents=True)
    target_engine = package / "engine" / engine.name
    shutil.copy2(engine, target_engine)

    shutil.copy2(SHIM, package / "uci_bot.py")
    (package / "bot.json").write_text(
        json.dumps(
            {
                "name": name,
                "engine": f"engine/{engine.name}",
                "nodes": nodes,
                "options": options,
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    (package / "play.bat").write_text(LAUNCHER, encoding="utf-8", newline="")
    (package / "NOTICE.txt").write_text(LICENSE, encoding="utf-8")
    (package / "README.md").write_text(
        README.format(name=name, nodes=nodes, engine_sha=engine_sha), encoding="utf-8"
    )

    archive = package.with_suffix(".zip")
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as bundle:
        for path in sorted(package.rglob("*")):
            if path.is_file():
                bundle.write(path, path.relative_to(package.parent))
    print(json.dumps({
        "package": str(package),
        "zip": str(archive),
        "zip_bytes": archive.stat().st_size,
        "engine_sha256": engine_sha,
        "nodes": nodes,
        "name": name,
    }, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
