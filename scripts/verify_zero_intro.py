"""Verify the authored introduction's headless completion, skip and resume paths.

This is the repeatable version of the three manual Phase 4.5 headless runs. It
builds the game, then runs three real Godot sessions against ``Main.tscn``:

* completion: the full 11-beat introduction ends ``Completed`` at 11/11;
* skip: the development auto-skip ends ``Skipped`` at 1/11 with no further beats;
* interrupt: a free-form auto-ask interrupts the intro, and the same session
  resumes and ends ``Completed`` at 11/11.

The script uses the existing development hooks, with scripted dialogue and the
silent voice provider so no LLM or Chatterbox service is needed. Candidate
authored audio is auditioned when present, but the checks assert the sequence
outcomes rather than requiring a particular voice asset.

Inputs
    --godot PATH        Godot console executable. Defaults to
                        ``GODOT_CONSOLE_PATH``, ``GODOT_PATH``, or the installed
                        4.7.2 mono console build on the current user's Desktop.
    --scenario NAME     ``all`` (default), ``completion``, ``skip``, or
                        ``interrupt``.
    --timeout SECONDS   Per-scenario timeout, default 180.
    --log-dir DIR       Directory for the build and scenario logs. Defaults to
                        ``tmp/zero-intro-verification``.
    --no-build          Reuse the existing ``CaissaGame.dll``.
    --json              Emit one JSON object instead of human-readable lines.

Outputs
    Exit 0 only when every selected scenario passes. Each scenario writes a full
    Godot log under the log directory; failures include the log path and the last
    relevant lines. ``--json`` includes a machine-readable ``results`` object.

Failure modes
    Missing Godot executable, failed C# build, Godot exiting before a terminal
    outcome, a scenario timeout, or an assertion failure such as the wrong beat
    count, a missing interruption/resume marker, or a second terminal outcome.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
GODOT_PROJECT = ROOT / "game" / "godot"
MAIN_SCENE = "res://scenes/Main.tscn"
DEFAULT_LOG_DIR = ROOT / "tmp" / "zero-intro-verification"
EXPECTED_BEATS = tuple(f"intro-{index:02d}" for index in range(1, 12))
SCENARIOS = ("completion", "skip", "interrupt")
AUTO_ASK_QUESTION = "What should I focus on now?"

BEAT_RE = re.compile(
    r"^authored-sequence: beat=(?P<beat_id>intro-\d+) "
    r"clip=(?P<clip_id>\S+) clip_status=(?P<clip_status>\w+) "
    r"pose=(?P<pose>\S+) pause_after_ms=(?P<pause_after_ms>\d+) "
    r"session=(?P<session>\S+)$"
)
OUTCOME_RE = re.compile(
    r"^authored-sequence: outcome=(?P<outcome>\w+) "
    r"beats=(?P<completed>\d+)/(?P<total>\d+) session=(?P<session>\S+)$"
)
MARKERS = {
    "skipped": "authored-sequence: skipped by player",
    "interrupted": "authored-sequence: interrupted; remaining beats are resumable",
    "resuming": "authored-sequence: resuming after interruption",
}


@dataclass(frozen=True)
class BeatEvent:
    line_index: int
    beat_id: str
    clip_id: str
    clip_status: str
    pose: str
    pause_after_ms: int
    session: str


@dataclass(frozen=True)
class OutcomeEvent:
    line_index: int
    outcome: str
    completed: int
    total: int
    session: str


@dataclass(frozen=True)
class IntroTrace:
    beats: tuple[BeatEvent, ...]
    outcomes: tuple[OutcomeEvent, ...]
    markers: dict[str, tuple[int, ...]]


def parse_intro_log(text: str) -> IntroTrace:
    """Parse the authored-sequence lines from a Godot log."""
    beats: list[BeatEvent] = []
    outcomes: list[OutcomeEvent] = []
    marker_lines: dict[str, list[int]] = {name: [] for name in MARKERS}

    for line_index, raw in enumerate(text.splitlines()):
        line = raw.rstrip("\r")
        beat_match = BEAT_RE.match(line)
        if beat_match:
            beats.append(
                BeatEvent(
                    line_index=line_index,
                    beat_id=beat_match.group("beat_id"),
                    clip_id=beat_match.group("clip_id"),
                    clip_status=beat_match.group("clip_status"),
                    pose=beat_match.group("pose"),
                    pause_after_ms=int(beat_match.group("pause_after_ms")),
                    session=beat_match.group("session"),
                )
            )
            continue

        outcome_match = OUTCOME_RE.match(line)
        if outcome_match:
            outcomes.append(
                OutcomeEvent(
                    line_index=line_index,
                    outcome=outcome_match.group("outcome"),
                    completed=int(outcome_match.group("completed")),
                    total=int(outcome_match.group("total")),
                    session=outcome_match.group("session"),
                )
            )
            continue

        for name, marker in MARKERS.items():
            if line == marker:
                marker_lines[name].append(line_index)

    return IntroTrace(
        beats=tuple(beats),
        outcomes=tuple(outcomes),
        markers={name: tuple(lines) for name, lines in marker_lines.items()},
    )


def _session_errors(trace: IntroTrace) -> list[str]:
    sessions = {beat.session for beat in trace.beats}
    sessions.update(outcome.session for outcome in trace.outcomes)
    if len(sessions) > 1:
        return [f"events span multiple sessions: {sorted(sessions)}"]
    return []


def _outcome_text(outcome: OutcomeEvent) -> str:
    return f"{outcome.outcome} {outcome.completed}/{outcome.total}"


def check_completion(trace: IntroTrace) -> list[str]:
    """Return the reasons a completion trace does not match 11/11 Completed."""
    errors: list[str] = []
    beat_ids = [beat.beat_id for beat in trace.beats]
    if beat_ids != list(EXPECTED_BEATS):
        errors.append(f"completion beats: expected {list(EXPECTED_BEATS)}, got {beat_ids}")

    completed = [outcome for outcome in trace.outcomes if outcome.outcome == "Completed"]
    other = [outcome for outcome in trace.outcomes if outcome.outcome != "Completed"]
    if len(completed) != 1:
        errors.append(f"completion outcomes: expected one Completed, got {len(completed)}")
    elif (completed[0].completed, completed[0].total) != (11, 11):
        errors.append(f"completion result: expected Completed 11/11, got {_outcome_text(completed[0])}")
    if other:
        errors.append(f"completion had unexpected outcomes: {[_outcome_text(item) for item in other]}")
    for marker_name in ("skipped", "interrupted", "resuming"):
        if trace.markers[marker_name]:
            errors.append(f"completion emitted the {marker_name} marker")
    errors.extend(_session_errors(trace))
    return errors


def check_skip(trace: IntroTrace) -> list[str]:
    """Return the reasons a skip trace does not match 1/11 Skipped."""
    errors: list[str] = []
    beat_ids = [beat.beat_id for beat in trace.beats]
    if beat_ids != ["intro-01"]:
        errors.append(f"skip beats: expected ['intro-01'], got {beat_ids}")

    skipped = [outcome for outcome in trace.outcomes if outcome.outcome == "Skipped"]
    other = [outcome for outcome in trace.outcomes if outcome.outcome != "Skipped"]
    if len(skipped) != 1:
        errors.append(f"skip outcomes: expected one Skipped, got {len(skipped)}")
    elif (skipped[0].completed, skipped[0].total) != (1, 11):
        errors.append(f"skip result: expected Skipped 1/11, got {_outcome_text(skipped[0])}")
    if other:
        errors.append(f"skip had unexpected outcomes: {[_outcome_text(item) for item in other]}")
    if not trace.markers["skipped"]:
        errors.append("skip did not log 'skipped by player'")
    for marker_name in ("interrupted", "resuming"):
        if trace.markers[marker_name]:
            errors.append(f"skip emitted the {marker_name} marker")
    errors.extend(_session_errors(trace))
    return errors


def check_interrupt(trace: IntroTrace) -> list[str]:
    """Return the reasons an interrupt trace does not match resume-to-11/11."""
    errors: list[str] = []
    interrupted = [outcome for outcome in trace.outcomes if outcome.outcome == "Interrupted"]
    completed = [outcome for outcome in trace.outcomes if outcome.outcome == "Completed"]
    other = [
        outcome
        for outcome in trace.outcomes
        if outcome.outcome not in {"Interrupted", "Completed"}
    ]

    if len(interrupted) != 1:
        errors.append(f"interrupt outcomes: expected one Interrupted, got {len(interrupted)}")
    if len(completed) != 1:
        errors.append(f"interrupt outcomes: expected one Completed, got {len(completed)}")
    if other:
        errors.append(f"interrupt had unexpected outcomes: {[_outcome_text(item) for item in other]}")
    if trace.markers["skipped"]:
        errors.append("interrupt emitted the skipped marker")
    if len(trace.markers["resuming"]) != 1:
        errors.append(
            f"interrupt resume markers: expected one, got {len(trace.markers['resuming'])}"
        )

    if len(interrupted) == 1:
        if interrupted[0].total != 11:
            errors.append(
                "interrupt total: expected 11 beats, "
                f"got {interrupted[0].total}"
            )
        elif interrupted[0].completed >= interrupted[0].total:
            errors.append(
                "interrupt result: expected an incomplete sequence, "
                f"got {_outcome_text(interrupted[0])}"
            )
        if not trace.markers["interrupted"]:
            errors.append("interrupt did not log 'remaining beats are resumable'")

    if len(interrupted) == 1 and len(completed) == 1 and len(trace.markers["resuming"]) == 1:
        interrupted_line = interrupted[0].line_index
        resume_line = trace.markers["resuming"][0]
        completed_line = completed[0].line_index
        if not interrupted_line < resume_line < completed_line:
            errors.append("interrupt order: expected Interrupted, resuming, then Completed")
        resumed_beats = [
            beat
            for beat in trace.beats
            if resume_line < beat.line_index < completed_line
        ]
        resumed_ids = [beat.beat_id for beat in resumed_beats]
        if resumed_ids != list(EXPECTED_BEATS):
            errors.append(
                "interrupt resumed beats: "
                f"expected {list(EXPECTED_BEATS)}, got {resumed_ids}"
            )
        if (completed[0].completed, completed[0].total) != (11, 11):
            errors.append(
                "interrupt completion: "
                f"expected Completed 11/11, got {_outcome_text(completed[0])}"
            )

    errors.extend(_session_errors(trace))
    return errors


CHECKS = {
    "completion": check_completion,
    "skip": check_skip,
    "interrupt": check_interrupt,
}


def _base_environment(name: str) -> dict[str, str]:
    environment = os.environ.copy()
    for key in (
        "CAISSA_ZERO_AUTO_ASK",
        "CAISSA_ZERO_AUTO_QUIT",
        "CAISSA_ZERO_AUTO_SKIP_INTRO",
        "CAISSA_ZERO_AUTO_MOVE",
        "CAISSA_ZERO_REPLAY_INTRO",
    ):
        environment.pop(key, None)

    environment.update(
        {
            "CAISSA_ZERO_DIALOGUE": "scripted",
            "CAISSA_ZERO_VOICE": "silent",
            "CAISSA_ZERO_INTRO": "1",
            "CAISSA_ZERO_AUDITION": "1",
        }
    )
    if name == "skip":
        environment["CAISSA_ZERO_AUTO_SKIP_INTRO"] = "1"
    if name == "interrupt":
        environment["CAISSA_ZERO_AUTO_ASK"] = AUTO_ASK_QUESTION
    return environment


def _read_log(path: Path) -> str:
    try:
        return path.read_text(encoding="utf-8", errors="replace")
    except FileNotFoundError:
        return ""


def _terminal(name: str, trace: IntroTrace) -> bool:
    if any(outcome.outcome == "Failed" for outcome in trace.outcomes):
        return True
    if name == "completion":
        return any(
            outcome.outcome == "Completed" and outcome.completed == outcome.total == 11
            for outcome in trace.outcomes
        )
    if name == "skip":
        return any(outcome.outcome == "Skipped" for outcome in trace.outcomes)
    return any(
        outcome.outcome == "Completed" and outcome.completed == outcome.total == 11
        for outcome in trace.outcomes
    )


def _stop(process: subprocess.Popen) -> None:
    if process.poll() is not None:
        return
    process.terminate()
    try:
        process.wait(timeout=10)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait(timeout=10)


def _summary(name: str, trace: IntroTrace) -> str:
    if name == "skip":
        outcome = next((item for item in trace.outcomes if item.outcome == "Skipped"), None)
        return f"Skipped {outcome.completed}/{outcome.total}" if outcome else "no skip outcome"
    completed = next((item for item in trace.outcomes if item.outcome == "Completed"), None)
    interrupted = next((item for item in trace.outcomes if item.outcome == "Interrupted"), None)
    if name == "interrupt" and interrupted is not None and completed is not None:
        return (
            f"Interrupted {interrupted.completed}/{interrupted.total}; "
            f"resumed to Completed {completed.completed}/{completed.total}"
        )
    return (
        f"Completed {completed.completed}/{completed.total}"
        if completed
        else "no completion outcome"
    )


def run_scenario(
    name: str,
    godot: Path,
    log_dir: Path,
    timeout: float,
) -> dict[str, object]:
    """Run one scenario and return its parsed assertion result."""
    log_dir.mkdir(parents=True, exist_ok=True)
    log_path = log_dir / f"{name}.log"
    args = [
        str(godot),
        "--headless",
        "--path",
        str(GODOT_PROJECT),
        "--resolution",
        "1280x820",
        MAIN_SCENE,
    ]

    timed_out = False
    with log_path.open("w", encoding="utf-8", errors="replace") as log:
        process = subprocess.Popen(
            args,
            cwd=str(ROOT),
            env=_base_environment(name),
            stdin=subprocess.DEVNULL,
            stdout=log,
            stderr=subprocess.STDOUT,
            text=True,
        )
        deadline = time.monotonic() + timeout
        while True:
            trace = parse_intro_log(_read_log(log_path))
            if _terminal(name, trace):
                break
            if process.poll() is not None:
                break
            if time.monotonic() >= deadline:
                timed_out = True
                break
            time.sleep(0.25)
        forced_stop = process.poll() is None
        _stop(process)
        exit_code = None if forced_stop else process.returncode

    text = _read_log(log_path)
    trace = parse_intro_log(text)
    errors = CHECKS[name](trace)
    if timed_out:
        errors.insert(0, f"timed out after {timeout:.0f}s waiting for {name} outcome")
    summary = _summary(name, trace)
    tail = "\n".join(text.splitlines()[-20:])
    return {
        "name": name,
        "ok": not errors,
        "summary": summary,
        "errors": errors,
        "log": str(log_path),
        "exit_code": exit_code,
        "forced_stop": forced_stop,
        "timed_out": timed_out,
        "output_tail": tail,
    }


def find_godot(explicit: Path | None) -> Path | None:
    """Resolve the console Godot executable without requiring a shell profile."""
    if explicit is not None:
        candidate = explicit.expanduser()
        return candidate.resolve() if candidate.is_file() else None

    for variable in ("GODOT_CONSOLE_PATH", "GODOT_PATH"):
        value = os.environ.get(variable)
        if value:
            candidate = Path(value).expanduser()
            if candidate.is_file():
                return candidate.resolve()

    desktop = Path.home() / "Desktop" / "Godot Stuff" / "Godot .Net"
    for candidate in (
        desktop / "Godot_v4.7.2-stable_mono_win64_console.exe",
        desktop / "Godot_v4.7.2-stable_mono_win64.exe",
    ):
        if candidate.is_file():
            return candidate.resolve()

    for command in ("godot4", "godot", "godot_console"):
        found = shutil.which(command)
        if found:
            return Path(found).resolve()
    return None


def build_solution(log_dir: Path) -> dict[str, object]:
    """Build the game assembly and return a bounded result summary."""
    dotnet = shutil.which("dotnet")
    if dotnet is None:
        return {
            "ok": False,
            "errors": ["dotnet not found on PATH"],
            "log": "",
            "skipped": False,
        }

    log_dir.mkdir(parents=True, exist_ok=True)
    log_path = log_dir / "build.log"
    result = subprocess.run(
        [dotnet, "build", "game/godot/CaissaGame.sln"],
        cwd=str(ROOT),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    output = (result.stdout or "") + (result.stderr or "")
    log_path.write_text(output, encoding="utf-8")
    lines = output.splitlines()
    return {
        "ok": result.returncode == 0,
        "errors": [] if result.returncode == 0 else [f"dotnet build exited {result.returncode}"],
        "log": str(log_path),
        "skipped": False,
        "output_tail": "\n".join(lines[-20:]),
    }


def _print_result(payload: dict[str, object], as_json: bool) -> None:
    if as_json:
        print(json.dumps(payload, indent=2, ensure_ascii=True))
        return

    print("zero intro headless verification")
    build = payload.get("build")
    if isinstance(build, dict):
        if build.get("skipped"):
            print("build: skipped")
        else:
            print(f"build: {'PASS' if build.get('ok') else 'FAIL'} ({build.get('log', '')})")
        if not build.get("ok"):
            for error in build.get("errors", []):
                print(f"  error: {error}")
            if build.get("output_tail"):
                print(build["output_tail"])
            return

    for result in payload.get("results", []):
        if not isinstance(result, dict):
            continue
        state = "PASS" if result.get("ok") else "FAIL"
        print(f"{result['name']}: {state} - {result.get('summary', '')}")
        for error in result.get("errors", []):
            print(f"  error: {error}")
        print(f"  log: {result.get('log', '')}")
        if not result.get("ok") and result.get("output_tail"):
            print("  log tail:")
            for line in str(result["output_tail"]).splitlines():
                print(f"    {line}")
    print(f"overall: {'PASS' if payload.get('ok') else 'FAIL'}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description=__doc__,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--godot", type=Path, help="Godot console executable")
    parser.add_argument(
        "--scenario",
        choices=("all", *SCENARIOS),
        default="all",
        help="scenario to run (default: all)",
    )
    parser.add_argument("--timeout", type=float, default=180.0, help="seconds per scenario")
    parser.add_argument(
        "--log-dir",
        type=Path,
        default=DEFAULT_LOG_DIR,
        help="directory for build and scenario logs",
    )
    parser.add_argument(
        "--no-build",
        action="store_true",
        help="use the existing CaissaGame.dll instead of rebuilding",
    )
    parser.add_argument("--json", action="store_true", help="emit one JSON object")
    args = parser.parse_args(argv)

    log_dir = args.log_dir if args.log_dir.is_absolute() else ROOT / args.log_dir
    godot = find_godot(args.godot)
    if godot is None:
        missing = (
            "Godot console executable not found; pass --godot PATH or set "
            "GODOT_CONSOLE_PATH (use the console executable so logs are captured)"
        )
        payload: dict[str, object] = {
            "ok": False,
            "godot": None,
            "build": {"ok": False, "errors": [missing]},
            "results": [],
            "errors": [missing],
        }
        _print_result(payload, args.json)
        return 2

    build = (
        {"ok": True, "errors": [], "log": "", "skipped": True}
        if args.no_build
        else build_solution(log_dir)
    )
    if not build.get("ok"):
        payload = {
            "ok": False,
            "godot": str(godot),
            "build": build,
            "results": [],
            "errors": build.get("errors", []),
        }
        _print_result(payload, args.json)
        return 1

    selected = SCENARIOS if args.scenario == "all" else (args.scenario,)
    results = [
        run_scenario(name, godot, log_dir, args.timeout)
        for name in selected
    ]
    payload = {
        "ok": all(bool(result["ok"]) for result in results),
        "godot": str(godot),
        "build": build,
        "results": results,
        "errors": [],
    }
    _print_result(payload, args.json)
    return 0 if payload["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
