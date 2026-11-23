"""Recover engine source from a packed ``main.py`` or a build's source file.

The official compressor emits ``import lzma;exec(lzma.decompress('...'))``, so the
exact shipped source can be recovered. The env driver is cut off: importing it
would run its ``MAKEFUN_ENV_URL`` lookup.
"""

from __future__ import annotations

import argparse
import ast
import lzma
import re
from pathlib import Path

PACKED = re.compile(r"lzma\.decompress\(('(?:[^'\\]|\\.)*')", re.DOTALL)
DRIVER = "import json as _json"


def recover(path: Path) -> str:
    text = path.read_bytes().decode("latin-1")
    match = PACKED.search(text)
    if match:
        raw = ast.literal_eval(match.group(1)).encode("latin-1")
        text = lzma.decompress(raw).decode("utf-8")
    cut = text.find(DRIVER)
    if cut > 0:
        text = text[:cut]
    return text.rstrip() + "\n"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("source")
    parser.add_argument("out")
    args = parser.parse_args()
    src = recover(Path(args.source))
    out = Path(args.out)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(src, encoding="utf-8")
    compile(src, str(out), "exec")
    print(f"{out}: {len(src)} B readable")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
