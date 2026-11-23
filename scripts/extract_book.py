"""Extract the official opening book from the kit's env bundle.

The kit is the authority; this only copies its data into a form the arena can
load. Run from the workspace root after unpacking the kit.
"""

from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
KIT = ROOT / "kit" / "tiny-chess-01-kit" / "tiny-chess-01-kit"
OUT = ROOT / "config" / "openings.json"

LINE = re.compile(r'line\("([^"]+)", "([^"]+)", "([^"]+)"\)')


def main() -> int:
    server = KIT / "program" / "env" / "server.mjs"
    if not server.exists():
        raise SystemExit(f"kit env bundle not found: {server}")
    text = server.read_text(encoding="utf-8")
    rows = []
    for opening_id, name, moves in LINE.findall(text):
        rows.append({"id": opening_id, "name": name, "moves": moves.split(), "split": "main", "source": "kit:program/env/server.mjs"})
    if len(rows) < 40:
        raise SystemExit(f"expected the 40-line book, found {len(rows)}")
    # The book appears in several bundles; keep first occurrence of each id.
    seen = set()
    unique = []
    for row in rows:
        if row["id"] in seen:
            continue
        seen.add(row["id"])
        unique.append(row)
    OUT.write_text(json.dumps({"schema": "tiny-chess-lab/book/v1", "source": "kit:program/env/server.mjs", "openings": unique}, indent=1) + "\n", encoding="utf-8")
    print(f"wrote {len(unique)} openings to {OUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
