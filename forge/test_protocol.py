"""Protocol gate: the candidate plays a real practice trial through the kit."""

from __future__ import annotations

from pathlib import Path
from typing import Any

from arena.adapters.official_env import OfficialKit, run_trial


def run_official_protocol_smoke(
    main_py: Path | str,
    trial: int = 0,
    timeout_s: float = 900.0,
    kit: OfficialKit | None = None,
    label: str | None = None,
) -> dict[str, Any]:
    """One real practice trial. ``ok`` means it completed and was scored."""
    k = kit or OfficialKit()
    if not k.is_complete():
        return {"ok": False, "blocked": True, "reason": f"official kit missing under {k.root}"}
    result = run_trial(main_py, trial=trial, kit=k, label=label, timeout_s=timeout_s, save_state=True)
    return {
        "ok": result.error is None and result.elo is not None,
        "blocked": False,
        "elo": result.elo,
        "wins": result.wins,
        "draws": result.draws,
        "losses": result.losses,
        "spare_plies": result.spare_plies,
        "games": len(result.games),
        "state_path": result.state_path,
        "error": result.error,
        "scores": dict(result.scores),
    }


__all__ = ["run_official_protocol_smoke"]
