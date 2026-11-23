"""Every build gets a manifest; every borrowed idea gets a ledger line."""

from __future__ import annotations

import json
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[1]


def empty_manifest(candidate_id: str) -> dict[str, Any]:
    """Unmeasured fields are null and tests are pending, on purpose."""
    return {
        "id": candidate_id,
        "created_utc": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "source_sha256": None,
        "packed_sha256": None,
        "source_bytes": None,
        "packed_bytes": None,
        "snapshot_bytes": None,
        "python_version": None,
        "search": {"kind": "fixed_nodes", "limit": None},
        "features": {},
        "tests": {
            "perft": "pending",
            "legal_moves": "pending",
            "determinism": "pending",
            "budget": "pending",
            "official_kit": "pending",
        },
        "promotable": False,
    }


def write_build_manifest(path: Path | str, manifest: dict[str, Any]) -> Path:
    p = Path(path)
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return p


def write_source_ledger(path: Path | str, entries: list[dict[str, Any]]) -> Path:
    p = Path(path)
    p.parent.mkdir(parents=True, exist_ok=True)
    lines = ["# Source ledger", "", "| id | origin | license | used | notes |", "|---|---|---|---|---|"]
    for e in entries:
        lines.append(
            f"| {e.get('id','')} | {e.get('origin','')} | {e.get('license','')} | {e.get('used','')} | {e.get('notes','')} |"
        )
    p.write_text("\n".join(lines) + "\n", encoding="utf-8")
    return p


def default_ledger() -> list[dict[str, Any]]:
    return [
        {
            "id": "kit",
            "origin": "make.fun tiny-chess-01 kit (RULES.txt, program/env/server.mjs, practice data)",
            "license": "competition kit, used as the executable specification",
            "used": "protocol, rules, anchors, opening book, official compressor and scorer",
            "notes": "never copied into the entry; the opening book is read as data",
        },
        {
            "id": "python-chess",
            "origin": "https://github.com/niklasf/python-chess",
            "license": "GPL-3.0",
            "used": "lab referee, perft oracle, legal-move differential, PGN",
            "notes": "workspace dependency only; no contest entry imports it",
        },
        {
            "id": "pst-values",
            "origin": "widely published simplified evaluation function (Michniewski)",
            "license": "public evaluation values, re-typed",
            "used": "piece-square tables in engines/defensive_adversarial/eval.py",
            "notes": "no engine source copied; values are arithmetic constants",
        },
        {
            "id": "house-engine",
            "origin": "kit program/env/server.mjs (make.fun team, MIT per RULES.txt)",
            "license": "MIT",
            "used": "behavioural reference for anchors and search limits only",
            "notes": "the arena plays the real env, not a copy of it",
        },
    ]


__all__ = ["default_ledger", "empty_manifest", "write_build_manifest", "write_source_ledger"]
