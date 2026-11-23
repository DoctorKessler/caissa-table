"""Contest limits as executable constants, from the kit's RULES.txt.

Every number here has a citation in ``config/contest-2026-11-22.yaml``. When
the kit disagrees, the kit wins and this file is wrong.
"""

from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path
from typing import Any

import yaml

ROOT = Path(__file__).resolve().parents[1]
SNAPSHOT = ROOT / "config" / "contest-2026-11-22.yaml"


@dataclass(frozen=True)
class Limits:
    main_bytes: int = 4096
    snapshot_bytes: int = 8192
    file_bytes: int = 4096
    move_limit_ms: int = 10_000
    trial_seconds: int = 1_800
    max_plies: int = 200
    adjudication_margin: int = 5
    practice_floor: int = 1154
    elo_cap: int = 2112


LIMITS = Limits()


def load_snapshot(path: Path | str | None = None) -> dict[str, Any]:
    p = Path(path) if path else SNAPSHOT
    return yaml.safe_load(p.read_text(encoding="utf-8")) or {}


def validate_rule_snapshot(snapshot: dict[str, Any]) -> list[str]:
    """Fail closed on the fields the forge's gates depend on."""
    problems: list[str] = []
    size = snapshot.get("size") or {}
    for key, expected in (
        ("main_py_max_bytes", LIMITS.main_bytes),
        ("snapshot_max_bytes", LIMITS.snapshot_bytes),
        ("file_max_bytes", LIMITS.file_bytes),
    ):
        if size.get(key) != expected:
            problems.append(f"size.{key} is {size.get(key)!r}, expected {expected}")
    runtime = snapshot.get("runtime") or {}
    if runtime.get("move_limit_ms") != LIMITS.move_limit_ms:
        problems.append("runtime.move_limit_ms does not match RULES.txt")
    if runtime.get("wall_budget_s") != LIMITS.trial_seconds:
        problems.append("runtime.wall_budget_s does not match RULES.txt")
    if (snapshot.get("protocol_routes") or {}).get("game", {}).get("request") != "POST /game {}":
        problems.append("protocol route /game does not match RULES.txt")
    if snapshot.get("UNVERIFIED"):
        problems.append(f"snapshot still lists UNVERIFIED: {snapshot['UNVERIFIED']}")
    return problems


def require_valid_snapshot() -> dict[str, Any]:
    snapshot = load_snapshot()
    problems = validate_rule_snapshot(snapshot)
    if problems:
        raise SystemExit("rule snapshot is not release-valid:\n  " + "\n  ".join(problems))
    return snapshot


__all__ = [
    "LIMITS",
    "Limits",
    "ROOT",
    "SNAPSHOT",
    "load_snapshot",
    "require_valid_snapshot",
    "validate_rule_snapshot",
]
