"""Packing: only the kit's compressor produces anything called an entry.

``official_compress`` runs the real command from the entry repository's
working directory, as RULES.txt requires. ``estimate`` is a fast local guess
and is never labelled a release artifact.
"""

from __future__ import annotations

import hashlib
import json
import lzma
import subprocess
from pathlib import Path
from typing import Any

from .spec import LIMITS, ROOT

DEFAULT_KIT = ROOT / "kit" / "tiny-chess-01-kit" / "tiny-chess-01-kit"


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def measure(path: Path | str) -> dict[str, Any]:
    p = Path(path)
    data = p.read_bytes()
    return {"path": str(p), "bytes": len(data), "sha256": sha256_bytes(data), "over_cap": len(data) > LIMITS.main_bytes}


def official_compress(
    source: Path | str,
    out: Path | str,
    repo: Path | str,
    kit: Path | str | None = None,
    node: str = "node",
) -> dict[str, Any]:
    """Run the kit's ``compress`` exactly as the agent guide describes.

    The command is executed with ``cwd`` at the entry repository; the source
    may be untracked, but the output is the only thing that may be committed.
    """
    kit_root = Path(kit) if kit else DEFAULT_KIT
    cli = kit_root / "cli" / "makefun.mjs"
    if not cli.exists():
        raise FileNotFoundError(f"kit CLI not found: {cli}")
    src = Path(source).resolve()
    dst = Path(out).resolve()
    repo_path = Path(repo).resolve()
    repo_path.mkdir(parents=True, exist_ok=True)
    command = [node, str(cli), "compress", str(src), "--out", str(dst)]
    proc = subprocess.run(command, cwd=str(repo_path), capture_output=True, text=True, timeout=300)
    if proc.returncode != 0:
        raise RuntimeError(f"official compress failed ({proc.returncode}): {proc.stderr.strip()[:1000]}")
    if not dst.exists():
        raise RuntimeError("official compress reported success but wrote no file")
    return {
        "command": command,
        "cwd": str(repo_path),
        "stdout": proc.stdout.strip(),
        "source": measure(src),
        "entry": measure(dst),
        "official": True,
    }


def estimate(source: str | bytes) -> dict[str, Any]:
    """A local size guess: LZMA alone, with no stub. UNOFFICIAL, for iteration."""
    data = source.encode("utf-8") if isinstance(source, str) else source
    packed = lzma.compress(data, preset=9 | lzma.PRESET_EXTREME)
    return {
        "official": False,
        "source_bytes": len(data),
        "lzma_bytes": len(packed),
        "stub_allowance": 320,
        "estimated_entry_bytes": len(packed) + 320,
        "fits": len(packed) + 320 <= LIMITS.main_bytes,
        "note": "UNOFFICIAL estimate only; release size comes from kit compress",
    }


def compare_packing(official: dict[str, Any], local: dict[str, Any]) -> dict[str, Any]:
    return {
        "official_bytes": official.get("entry", {}).get("bytes"),
        "estimated_bytes": local.get("estimated_entry_bytes"),
        "delta": (official.get("entry", {}).get("bytes") or 0) - (local.get("estimated_entry_bytes") or 0),
        "official_sha256": official.get("entry", {}).get("sha256"),
    }


def write_build_record(path: Path, record: dict[str, Any]) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(record, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return path


__all__ = [
    "DEFAULT_KIT",
    "compare_packing",
    "estimate",
    "measure",
    "official_compress",
    "sha256_bytes",
    "write_build_record",
]
