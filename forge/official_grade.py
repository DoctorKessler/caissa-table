"""The official grader wrapper.

Only the kit's ``grade-local`` counts as a competition proxy. The Docker
driver is the server's sandbox; without Docker the gate is reported blocked,
never simulated.
"""

from __future__ import annotations

import json
import re
import shutil
import subprocess
from pathlib import Path
from typing import Any

from .pack import DEFAULT_KIT


def docker_available() -> bool:
    return shutil.which("docker") is not None


def grade_with_kit(
    repo: Path | str,
    kit: Path | str | None = None,
    driver: str = "docker",
    commit: str | None = None,
    timeout_s: float = 1800.0,
    node: str = "node",
) -> dict[str, Any]:
    kit_root = Path(kit) if kit else DEFAULT_KIT
    cli = kit_root / "cli" / "makefun.mjs"
    if not cli.exists():
        return {"ok": False, "blocked": True, "reason": f"kit CLI missing: {cli}"}
    if driver == "docker" and not docker_available():
        return {
            "ok": False,
            "blocked": True,
            "reason": "docker is not installed; grade-local --driver docker cannot run on this host",
            "next": "install Docker Desktop, or run --driver process for a weaker local signal",
        }
    command = [node, str(cli), "grade-local", "--kit", ".", "--bot", str(Path(repo).resolve()), "--driver", driver]
    if commit:
        command += ["--commit", commit]
    proc = subprocess.run(
        command,
        cwd=str(kit_root),
        capture_output=True,
        text=True,
        timeout=timeout_s,
    )
    text = proc.stdout + "\n" + proc.stderr
    receipt = parse_grade_receipt(text)
    return {
        "ok": proc.returncode == 0 and receipt.get("elo") is not None,
        "blocked": False,
        "returncode": proc.returncode,
        "command": command,
        "receipt": receipt,
        "stdout": proc.stdout[-6000:],
        "stderr": proc.stderr[-4000:],
    }


def parse_grade_receipt(text: str) -> dict[str, Any]:
    """Pull the numbers a grade-local report prints, without inventing any."""
    out: dict[str, Any] = {}
    elo = re.search(r"\belo\s+(\d+)", text, re.IGNORECASE)
    if elo:
        out["elo"] = int(elo.group(1))
    games = re.search(r"(\d+)\s+games:\s+(\d+)\s+won,\s+(\d+)\s+drawn,\s+(\d+)\s+lost", text, re.IGNORECASE)
    if games:
        out.update(
            {
                "games": int(games.group(1)),
                "wins": int(games.group(2)),
                "draws": int(games.group(3)),
                "losses": int(games.group(4)),
            }
        )
    score = re.search(r'"score"\s*:\s*(\{[^}]*\})', text)
    if score:
        try:
            out["score"] = json.loads(score.group(1))
        except json.JSONDecodeError:
            pass
    for key in ("result_sha256", "replay", "nondeterministic"):
        match = re.search(rf"{key}[^\n]*", text)
        if match:
            out[key] = match.group(0).strip()[:400]
    return out


__all__ = ["docker_available", "grade_with_kit", "parse_grade_receipt"]
