"""The replay gate: same input, fresh process, different hash seed, same moves."""

from __future__ import annotations

import json
import os
import subprocess
import sys
from pathlib import Path
from typing import Any, Sequence

ROOT = Path(__file__).resolve().parents[1]


MODULES = {
    "compact": "engines.compact.engine",
    "defensive": "engines.defensive_adversarial.engine",
}


def _trace(
    fens: Sequence[str], limits: dict[str, Any], hashseed: str, engine: str = "compact"
) -> list[dict[str, Any]]:
    code = (
        "import json,sys;"
        f"from {MODULES[engine]} import choose;"
        "fens=json.loads(sys.argv[1]);limits=json.loads(sys.argv[2]);"
        "print(json.dumps([choose(f,(),limits) for f in fens]))"
    )
    env = dict(os.environ)
    env["PYTHONHASHSEED"] = hashseed
    proc = subprocess.run(
        [sys.executable, "-c", code, json.dumps(list(fens)), json.dumps(limits)],
        cwd=str(ROOT),
        env=env,
        capture_output=True,
        text=True,
        timeout=600,
    )
    if proc.returncode != 0:
        raise RuntimeError(proc.stderr.strip()[:1000])
    return json.loads(proc.stdout)


def replay_same_seed(
    fens: Sequence[str],
    limits: dict[str, Any],
    hashseeds: Sequence[str] = ("0", "1", "12345"),
    engine: str = "compact",
) -> dict[str, Any]:
    traces = {seed: _trace(fens, limits, seed, engine) for seed in hashseeds}
    base_seed = hashseeds[0]
    base = traces[base_seed]
    problems = []
    for seed, trace in traces.items():
        if len(trace) != len(base):
            problems.append(f"hash seed {seed}: trace length differs")
            continue
        for i, (a, b) in enumerate(zip(base, trace)):
            if a.get("uci") != b.get("uci") or a.get("score_cp") != b.get("score_cp"):
                problems.append(f"hash seed {seed}: position {i} differs ({a.get('uci')} vs {b.get('uci')})")
    return {
        "ok": not problems,
        "problems": problems,
        "positions": len(fens),
        "hashseeds": list(hashseeds),
        "moves": [row.get("uci") for row in base],
    }


def compare_uci_trace(a: Sequence[dict[str, Any]], b: Sequence[dict[str, Any]]) -> dict[str, Any]:
    if len(a) != len(b):
        return {"ok": False, "reason": "different lengths"}
    diffs = [
        {"index": i, "a": x.get("uci"), "b": y.get("uci")}
        for i, (x, y) in enumerate(zip(a, b))
        if x.get("uci") != y.get("uci")
    ]
    return {"ok": not diffs, "differences": diffs}


__all__ = ["compare_uci_trace", "replay_same_seed"]
