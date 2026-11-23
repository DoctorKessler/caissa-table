"""The size gate, resolved against the committed Git tree.

RULES.txt counts every file at the submitted commit. Reading the working tree
would let an untracked or staged difference produce a false pass, so the
authoritative check reads the commit's tree with ``git ls-tree``.
"""

from __future__ import annotations

import subprocess
from pathlib import Path
from typing import Any

from .spec import LIMITS


def _git(repo: Path, *args: str) -> bytes:
    proc = subprocess.run(["git", *args], cwd=str(repo), capture_output=True)
    if proc.returncode != 0:
        raise RuntimeError(proc.stderr.decode(errors="replace").strip() or f"git {' '.join(args)} failed")
    return proc.stdout


def tree_entries(repo: Path | str, commit: str = "HEAD") -> list[dict[str, Any]]:
    """Every blob in the commit's tree: path, mode, object type, bytes."""
    root = Path(repo)
    raw = _git(root, "ls-tree", "-r", "-z", "-l", commit)
    out: list[dict[str, Any]] = []
    for chunk in raw.split(b"\0"):
        if not chunk:
            continue
        meta, _, name = chunk.partition(b"\t")
        fields = meta.decode().split()
        if len(fields) < 4:
            continue
        mode, kind, sha, size = fields[0], fields[1], fields[2], fields[3]
        out.append(
            {
                "path": name.decode(errors="replace"),
                "mode": mode,
                "type": kind,
                "sha": sha,
                "bytes": None if size == "-" else int(size),
            }
        )
    return out


def working_entries(repo: Path | str) -> list[dict[str, Any]]:
    """Tracked files as they are on disk (diagnostic only, never authoritative)."""
    root = Path(repo)
    raw = _git(root, "ls-files", "-z")
    out = []
    for chunk in raw.split(b"\0"):
        if not chunk:
            continue
        name = chunk.decode(errors="replace")
        path = root / name
        out.append({"path": name, "bytes": path.stat().st_size if path.exists() else None})
    return out


def audit_committed_snapshot(repo: Path | str, commit: str = "HEAD") -> dict[str, Any]:
    """The release gate. Returns a verdict, never raises for a size failure."""
    root = Path(repo)
    problems: list[str] = []
    try:
        entries = tree_entries(root, commit)
    except RuntimeError as err:
        return {"ok": False, "commit": commit, "problems": [f"cannot read the commit tree: {err}"], "entries": []}
    by_path = {e["path"]: e for e in entries}
    main = by_path.get("main.py")
    if main is None:
        problems.append("main.py is missing from the committed tree")
    elif main["bytes"] is None or main["bytes"] > LIMITS.main_bytes:
        problems.append(f"main.py is {main['bytes']} bytes, cap {LIMITS.main_bytes}")
    for entry in entries:
        if entry["mode"] == "120000":
            problems.append(f"symlink in snapshot: {entry['path']}")
        if entry["type"] != "blob":
            problems.append(f"non-blob entry in snapshot: {entry['path']} ({entry['type']})")
        if entry["bytes"] is not None and entry["bytes"] > LIMITS.file_bytes:
            problems.append(f"{entry['path']} is {entry['bytes']} bytes, per-file cap {LIMITS.file_bytes}")
    total = sum(e["bytes"] or 0 for e in entries)
    if total > LIMITS.snapshot_bytes:
        problems.append(f"snapshot is {total} bytes, cap {LIMITS.snapshot_bytes}")
    return {
        "ok": not problems,
        "commit": commit,
        "tree_sha": _git(root, "rev-parse", f"{commit}^{{tree}}").decode().strip(),
        "total_bytes": total,
        "main_bytes": main["bytes"] if main else None,
        "files": len(entries),
        "problems": problems,
        "entries": entries,
    }


def audit_working_tree(repo: Path | str) -> dict[str, Any]:
    root = Path(repo)
    try:
        entries = working_entries(root)
    except RuntimeError as err:
        return {"ok": False, "problems": [str(err)], "entries": []}
    problems = []
    total = 0
    for entry in entries:
        size = entry["bytes"] or 0
        total += size
        if size > LIMITS.file_bytes:
            problems.append(f"{entry['path']} is {size} bytes on disk")
    if "main.py" not in {e["path"] for e in entries}:
        problems.append("main.py is not tracked")
    if total > LIMITS.snapshot_bytes:
        problems.append(f"tracked working tree is {total} bytes")
    return {"ok": not problems, "total_bytes": total, "files": len(entries), "problems": problems, "entries": entries}


def untracked_source(repo: Path | str) -> list[str]:
    """Readable source that must never be committed (e.g. engine.py)."""
    root = Path(repo)
    raw = _git(root, "ls-files", "-o", "--exclude-standard", "-z")
    return [p.decode(errors="replace") for p in raw.split(b"\0") if p]


def audit_snapshot(repo: Path | str, commit: str = "HEAD") -> dict[str, Any]:
    committed = audit_committed_snapshot(repo, commit)
    working = audit_working_tree(repo)
    return {
        "ok": committed["ok"],
        "authoritative": committed,
        "working_tree": working,
        "note": "the committed tree is authoritative; the working tree is reported for drift",
    }


__all__ = [
    "audit_committed_snapshot",
    "audit_snapshot",
    "audit_working_tree",
    "tree_entries",
    "untracked_source",
    "working_entries",
]
