"""Readable modules -> one self-contained ``main.py`` source.

The contest entry may import nothing of the repository, so the renderer
concatenates the engine's modules and appends the env driver. It also provides
a conservative minifier used before the official compressor.
"""

from __future__ import annotations

import ast
import io
import json
import re
import tokenize
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_PACKAGE = ROOT / "engines" / "defensive_adversarial"
CORE_FILES = ("board.py", "eval.py", "search.py", "engine.py")

HEADER = '"""Tiny chess engine for make.fun tiny-chess-01. Standard library only."""\n\n'

DRIVER = '''

# ---------------------------------------------------------------- env driver
import json as _json
import os as _os
import sys as _sys
import urllib.error as _urlerror
import urllib.request as _url

_URL = _os.environ.get("MAKEFUN_ENV_URL") or _sys.exit("MAKEFUN_ENV_URL is not set")
_NODES = 60000
_DEPTH = 6


def _post(path, body):
    request = _url.Request(
        _URL + path,
        data=_json.dumps(body).encode(),
        headers={"content-type": "application/json"},
    )
    with _url.urlopen(request, timeout=30) as answer:
        return _json.load(answer)


def _main():
    while True:
        game = _post("/game", {})
        if game.get("status") == "done":
            return
        while game.get("status") == "your_move":
            reply = choose(game["fen"], tuple(game.get("moves") or ()), {"nodes": _NODES, "depth": _DEPTH})
            move = reply.get("uci") or ""
            try:
                game = _post("/move", {"game": game["game"], "move": move})
            except _urlerror.HTTPError:
                legal = sorted(game.get("legal_moves") or [])
                game = _post("/move", {"game": game["game"], "move": legal[0]})


if __name__ == "__main__":
    _main()
'''

_RELATIVE_IMPORT = re.compile(r"^from\s+\.+[\w.]*\s+import\s+\(?[^)]*\)?\s*$", re.MULTILINE)


def _strip_module_docstring(text: str) -> str:
    try:
        tree = ast.parse(text)
    except SyntaxError:
        return text
    if not tree.body:
        return text
    first = tree.body[0]
    if isinstance(first, ast.Expr) and isinstance(first.value, ast.Constant) and isinstance(first.value.value, str):
        lines = text.splitlines()
        start = (first.lineno or 1) - 1
        end = (first.end_lineno or first.lineno or 1)
        return "\n".join(lines[:start] + lines[end:])
    return text


def _drop_relative_imports(text: str) -> str:
    return _RELATIVE_IMPORT.sub("", text)


def _drop_future(text: str) -> str:
    return re.sub(r"^from __future__ import [^\n]*\n", "", text, flags=re.MULTILINE)


def _drop_all(text: str) -> str:
    return re.sub(r"^__all__\s*=\s*\[[^\]]*\]\s*$", "", text, flags=re.MULTILINE)


def render_source(package: Path | None = None, nodes: int = 60_000, depth: int = 6) -> str:
    """The full readable entry: core modules plus the HTTP driver."""
    pkg = package or DEFAULT_PACKAGE
    parts: list[str] = []
    for name in CORE_FILES:
        text = (pkg / name).read_text(encoding="utf-8")
        text = _drop_future(text)
        text = _strip_module_docstring(text)
        text = _drop_relative_imports(text)
        text = _drop_all(text)
        parts.append(text.strip())
    core = "\n\n".join(parts)
    driver = DRIVER.replace("_NODES = 60000", f"_NODES = {int(nodes)}").replace("_DEPTH = 6", f"_DEPTH = {int(depth)}")
    return HEADER + core + driver


COMPACT_ENGINE = ROOT / "engines" / "compact" / "engine.py"


def _compact_book_hex(path: Path | None = None) -> str:
    """Pack configured 8-ply opening moves as 24-bit hashes plus 16-bit moves."""
    book_path = path or ROOT / "config" / "openings.json"
    if not book_path.exists():
        return ""
    data = json.loads(book_path.read_text(encoding="utf-8"))
    rows = data.get("openings", data) if isinstance(data, dict) else data
    from engines.compact.engine import Board, START, uci

    entries: dict[int, int] = {}
    for row in rows:
        target = row.get("book_move")
        if not target:
            continue
        moves = row["moves"] if isinstance(row["moves"], list) else row["moves"].split()
        if len(moves) != 8:
            raise ValueError(f"opening {row.get('id', '?')} must have 8 plies for a compact book")
        board = Board(START)
        for move in moves:
            board.apply(move)
        match = next((m for m in board.legal() if uci(m) == target), None)
        if match is None or (match >> 14) & 7:
            raise ValueError(f"invalid compact book move {target!r} for {row.get('id', '?')}")
        key = board.h & 0xFFFFFF
        packed_move = (match & 0x3FFF) | (((match >> 17) & 3) << 14)
        if key in entries and entries[key] != packed_move:
            raise ValueError(f"24-bit opening hash collision at {row.get('id', '?')}")
        entries[key] = packed_move
    payload = bytearray()
    for key, move in sorted(entries.items()):
        payload.extend(key.to_bytes(3, "little"))
        payload.extend(move.to_bytes(2, "little"))
    return payload.hex()


def render_compact(
    path: Path | None = None,
    nodes: int = 50_000,
    depth: int = 6,
    book_path: Path | None = None,
) -> str:
    """The already single-file compact engine, plus the env driver."""
    core = render_compact_engine(path=path, book_path=book_path)
    driver = DRIVER.replace("_NODES = 60000", f"_NODES = {int(nodes)}").replace("_DEPTH = 6", f"_DEPTH = {int(depth)}")
    return HEADER + core + driver


def render_compact_engine(
    path: Path | None = None,
    book_path: Path | None = None,
) -> str:
    """The compact engine callable without the contest HTTP driver."""
    src = (path or COMPACT_ENGINE).read_text(encoding="utf-8")
    src = _strip_module_docstring(src)
    book_hex = _compact_book_hex(book_path)
    if "BOOK = b''" not in src:
        if book_hex:
            raise ValueError("compact engine is missing the BOOK placeholder")
    else:
        src = src.replace("BOOK = b''", f"BOOK = bytes.fromhex('{book_hex}')", 1)
    return "\n".join(line for line in src.splitlines() if not line.startswith("__all__"))


def strip_docstrings(source: str) -> str:
    """Remove every whole-line docstring, keeping one-line bodies intact."""
    try:
        tree = ast.parse(source)
    except SyntaxError:
        return source
    drop: set[int] = set()
    for node in ast.walk(tree):
        if not isinstance(node, (ast.Module, ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            continue
        body = getattr(node, "body", None)
        if not body:
            continue
        first = body[0]
        if isinstance(first, ast.Expr) and isinstance(first.value, ast.Constant) and isinstance(first.value.value, str):
            if first.end_lineno and first.lineno and first.end_lineno >= first.lineno:
                for line in range(first.lineno, first.end_lineno + 1):
                    drop.add(line)
    lines = source.splitlines()
    kept = [line for i, line in enumerate(lines, start=1) if i not in drop]
    out = "\n".join(kept)
    try:
        ast.parse(out)
    except SyntaxError:
        return source
    return out


def strip_comments(source: str) -> str:
    """Remove comments without touching string contents."""
    lines = source.splitlines()
    remove: dict[int, tuple[int, int]] = {}
    try:
        tokens = list(tokenize.generate_tokens(io.StringIO(source).readline))
    except (tokenize.TokenError, IndentationError):
        return source
    for tok in tokens:
        if tok.type == tokenize.COMMENT:
            row, col = tok.start
            remove[row] = (col, tok.end[1])
    out = []
    for i, line in enumerate(lines, start=1):
        if i in remove:
            col, _ = remove[i]
            line = line[:col].rstrip()
        out.append(line)
    return "\n".join(out)


def minify(source: str) -> str:
    """Docstrings, comments and blank lines out; syntax preserved."""
    text = strip_docstrings(source)
    text = strip_comments(text)
    lines = [line.rstrip() for line in text.splitlines() if line.strip()]
    out = "\n".join(lines) + "\n"
    try:
        ast.parse(out)
    except SyntaxError:
        return source
    return out


def assert_stdlib_only(source: str) -> list[str]:
    """Imports that are not the standard library (the forge's static gate)."""
    import sys

    allowed = set(sys.stdlib_module_names)
    try:
        tree = ast.parse(source)
    except SyntaxError as err:
        return [f"syntax error: {err}"]
    bad = []
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                root = alias.name.split(".")[0]
                if root not in allowed:
                    bad.append(alias.name)
        elif isinstance(node, ast.ImportFrom):
            if node.level:
                bad.append("." * node.level + (node.module or ""))
            elif node.module:
                root = node.module.split(".")[0]
                if root not in allowed:
                    bad.append(node.module)
    return sorted(set(bad))


__all__ = [
    "CORE_FILES",
    "DEFAULT_PACKAGE",
    "DRIVER",
    "assert_stdlib_only",
    "minify",
    "render_compact_engine",
    "render_source",
    "strip_comments",
    "strip_docstrings",
]
