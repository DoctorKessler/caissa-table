"""Verify a packaged Windows export starts with its runtime assets beside it.

This is deliberately not a test of the editor project. It copies the exported
directory to a temporary location *outside the repository*, unsets every
CAISSA_* override, then launches the exported executable headless. That makes
EngineLocator use the only remaining rule: ``<exe dir>/engines`` and
``<exe dir>/config``. The game prints the resolved root and config path, which
this script checks. It also runs TTS and LLM smoke modes on free loopback ports:
the exported game must synthesize a real WAV with the selected packaged voice,
run Stockfish analysis and a rating write/read through the packaged Python in
an isolated profile, start bundled llama.cpp, get one JSON-schema dialogue line,
stop both owned children, and leave both ports closed. With
``--restart-smoke`` it also kills that owned child, waits for its PID and port
to disappear, and requires the next dialogue to start and use a replacement.

Inputs
    --build-dir DIR    packaged layout, default build/windows
    --keep-stage       do not delete the temporary layout on success
    --skip-model-hash  skip the 3 GB SHA-256 check (size is still checked)
    --backend BACKEND  force the CPU/GPU llama.cpp backend (default auto)
    --restart-smoke    kill the first bundled child and require a replacement
    --json             emit one JSON object

Outputs
    A JSON summary on stdout (or human lines) and a staged smoke log on failure.
    Exit 0 only when:
      * CaissaGame.exe, config, engine, Zero lore ledger and ATTRIBUTION.md exist;
      * the engine answers UCI from the copied layout;
      * the bundled GPU and CPU llama.cpp runtimes and model are present;
      * the model is the pinned size (and hash unless skipped);
      * every Chatterbox model file and the selected voice match their manifests;
      * the game synthesizes mono 24 kHz PCM16 audio with the selected voice;
      * ATTRIBUTION.md names all four scene authors;
      * the exported game exits 0 and logs the staged root/config path;
      * the smoke dialogue comes from the model, not the fallback;
      * the owned child PID is gone and its loopback port is closed.
      * with --restart-smoke, the old PID and port are gone before a distinct
        replacement child starts and produces the second dialogue.

Failure modes
    Missing files, dependency/model/voice hash mismatch, an incomplete
    attribution notice, UCI timeout, model mismatch, process timeout, crash,
    missing layout log, or a config load failure. The staged directory is kept on failure
    and its path is printed for inspection.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from pathlib import Path

if __package__:
    from . import windows_rating_runtime as game_runtime
    from . import windows_tts_runtime as tts_runtime
    from . import windows_semantic_memory as semantic_memory
else:
    import windows_rating_runtime as game_runtime
    import windows_tts_runtime as tts_runtime
    import windows_semantic_memory as semantic_memory

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_BUILD = ROOT / "build" / "windows"
MODEL_NAME = "qwen3.5-4b-q4_k_m.gguf"
MODEL_SIZE = 3_032_091_584
MODEL_SHA256 = "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14"
ATTRIBUTION_NAME = "ATTRIBUTION.md"
SCENE_AUTHORS = ("Maxpath", "Phuong2647", "Kuimi3D.com", "QBX")
GPU_SERVER = Path("llama") / "llama-server.exe"
CPU_SERVER = Path("llama") / "cpu" / "llama-server.exe"
GPU_DLLS = ("llama-server-impl.dll", "llama-common.dll", "ggml.dll", "ggml-cuda.dll", "cudart64_12.dll")
CPU_DLLS = ("llama-common.dll", "ggml.dll", "ggml-cpu-x64.dll")
NORMAL_QUIT_AFTER_MS = 720_000
RESTART_QUIT_AFTER_MS = 900_000
NORMAL_GAME_TIMEOUT_SECONDS = 720
RESTART_GAME_TIMEOUT_SECONDS = 900
RESTART_MARKER_PREFIX = "llm-smoke: restart_"
RESTART_READY_PATTERN = (
    rf"{RESTART_MARKER_PREFIX}ready old_pid=(\d+) "
    r"child_gone=(true|false) port_closed=(true|false)"
)
RESTART_START_PATTERN = (
    rf"{RESTART_MARKER_PREFIX}start old_pid=(\d+) new_pid=(\d+) "
    r"owned=(true|false) backend=(\w+)"
)
RESTART_DIALOGUE_PATTERN = (
    rf"{RESTART_MARKER_PREFIX}dialogue from_model=(true|false) "
    r"source=(\w+) old_pid=(\d+) new_pid=(\d+)"
)
RESTART_READY_RE = re.compile(RESTART_READY_PATTERN, re.IGNORECASE)
RESTART_START_RE = re.compile(RESTART_START_PATTERN, re.IGNORECASE)
RESTART_DIALOGUE_RE = re.compile(RESTART_DIALOGUE_PATTERN, re.IGNORECASE)
RESTART_LINE_RE = re.compile(
    rf"(?:{RESTART_READY_PATTERN}|{RESTART_START_PATTERN}|{RESTART_DIALOGUE_PATTERN})\b",
    re.IGNORECASE,
)


def _resolve(value: str) -> Path:
    path = Path(value).expanduser()
    return path if path.is_absolute() else (ROOT / path)


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _missing_scene_authors(text: str) -> list[str]:
    """Return the required scene authors absent from an attribution notice."""
    return [author for author in SCENE_AUTHORS if author not in text]


def _stage(build: Path) -> Path:
    """Stage outside the repo, hardlinking read-only package files when possible."""
    staged = Path(tempfile.mkdtemp(prefix="caissa-export-smoke-"))
    for source in build.rglob("*"):
        relative = source.relative_to(build)
        target = staged / relative
        if source.is_dir():
            target.mkdir(parents=True, exist_ok=True)
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        try:
            os.link(source, target)
            continue
        except OSError:
            pass
        shutil.copy2(source, target)
    return staged


def _run_engine(engine: Path) -> tuple[bool, str]:
    try:
        result = subprocess.run(
            [str(engine)],
            input="uci\nquit\n",
            text=True,
            capture_output=True,
            timeout=20,
            cwd=str(engine.parent),
        )
    except (OSError, subprocess.TimeoutExpired) as error:
        return False, str(error)
    output = (result.stdout or "") + (result.stderr or "")
    return result.returncode == 0 and "uciok" in output.lower(), output.strip()[-800:]


def _free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


def _port_open(port: int) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.settimeout(1.0)
        return sock.connect_ex(("127.0.0.1", port)) == 0


def _process_alive(pid: int) -> bool:
    if os.name == "nt":
        try:
            result = subprocess.run(
                ["tasklist", "/FI", f"PID eq {pid}", "/FO", "CSV", "/NH"],
                capture_output=True,
                text=True,
                timeout=10,
            )
        except (OSError, subprocess.TimeoutExpired):
            return True
        return str(pid) in (result.stdout or "")
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False


def _wait_until(predicate, timeout: float = 5.0) -> bool:
    """Give the OS a short, bounded window to release a child or its port."""
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if predicate():
            return True
        time.sleep(0.1)
    return predicate()


def _run_game(
    exe: Path,
    staged: Path,
    smoke_port: int | None = None,
    tts_smoke_port: int | None = None,
    restart_smoke: bool = False,
    backend: str = "auto",
) -> tuple[int, str, str]:
    log = staged / "smoke.log"
    env = {
        key: value for key, value in os.environ.items()
        if not key.upper().startswith("CAISSA_")
        and key.upper() not in {"STOCKFISH_PATH", "PYTHONPATH", "PYTHONHOME", "VIRTUAL_ENV"}
    }
    if smoke_port is not None:
        profile = staged / "smoke-profile"
        profile.mkdir()
        env["APPDATA"] = str(profile)
        local_profile = staged / "smoke-local-profile"
        local_profile.mkdir()
        env["LOCALAPPDATA"] = str(local_profile)
        env["CAISSA_PACKAGE_SMOKE"] = "1"
        env["CAISSA_LLM_SMOKE"] = "1"
        env["CAISSA_LLM_SMOKE_PORT"] = str(smoke_port)
        env["CAISSA_LLAMA_BACKEND"] = backend
        if restart_smoke:
            env["CAISSA_LLM_RESTART_SMOKE"] = "1"
        if tts_smoke_port is not None:
            env["CAISSA_TTS_SMOKE"] = "1"
            env["CAISSA_TTS_SMOKE_PORT"] = str(tts_smoke_port)
    quit_after_ms = RESTART_QUIT_AFTER_MS if restart_smoke else NORMAL_QUIT_AFTER_MS
    timeout_seconds = (
        RESTART_GAME_TIMEOUT_SECONDS if restart_smoke else NORMAL_GAME_TIMEOUT_SECONDS
    )
    try:
        result = subprocess.run(
            [
                str(exe), "--headless", "--quit-after",
                str(quit_after_ms),
                "--log-file", str(log),
            ],
            cwd=str(staged),
            env=env,
            text=True,
            capture_output=True,
            timeout=timeout_seconds,
        )
        returncode = result.returncode
        output = (result.stdout or "") + (result.stderr or "")
    except (OSError, subprocess.TimeoutExpired) as error:
        # Keep the log even on timeout: its start/restart lines contain the
        # child PIDs needed for cleanup after the game was killed.
        returncode = -1
        output = str(error)
    log_text = log.read_text(encoding="utf-8", errors="replace") if log.is_file() else ""
    return returncode, output, log_text


def _assess_llm_smoke(
    log: str,
    requested_backend: str,
    restart_smoke: bool,
) -> tuple[dict, str | None]:
    """Parse the LLM smoke log and enforce backend/PID/port contracts.

    Returns the LLM result fragment and a structural error, or ``None`` when
    the log is internally consistent. Live PID existence and the final port
    probe are checked by the caller after the game exits.
    """
    start_match = re.search(r"llm-smoke: start backend=(\w+) pid=(\d+) owned=(\w+)", log)
    dialogue_ok = bool(re.search(r"llm-smoke: dialogue from_model=True", log))
    restart_ready = RESTART_READY_RE.search(log)
    restart_start = RESTART_START_RE.search(log)
    restart_dialogue = RESTART_DIALOGUE_RE.search(log)
    stop_match = re.search(
        r"llm-smoke: child_stopped=(true|false) pid=(\d+)", log, re.IGNORECASE
    )

    actual_backend = start_match.group(1) if start_match else None
    replacement_backend = restart_start.group(4) if restart_start else None
    child_pid = int(start_match.group(2)) if start_match else None
    stop_pid = int(stop_match.group(2)) if stop_match else None
    new_pid = int(restart_start.group(2)) if restart_start else None
    child_stopped = bool(stop_match and stop_match.group(1).lower() == "true")
    child_pids = sorted({
        pid for pid in (child_pid, stop_pid, new_pid) if pid is not None
    })
    single_child_ok = (
        not restart_smoke
        and child_pid is not None
        and stop_pid == child_pid
        and child_pids == [child_pid]
    )
    restart_lines = [
        line.strip()
        for line in log.splitlines()
        if line.strip().lower().startswith(RESTART_MARKER_PREFIX)
    ]
    unexpected_restart = not restart_smoke and bool(restart_lines)
    malformed_restart = any(
        not RESTART_LINE_RE.match(line)
        for line in restart_lines
    )

    restart_old_gone = bool(
        restart_ready and restart_ready.group(2).lower() == "true"
    )
    restart_old_port_closed = bool(
        restart_ready and restart_ready.group(3).lower() == "true"
    )
    restart_start_owned = bool(
        restart_start and restart_start.group(3).lower() == "true"
    )
    restart_dialogue_from_model = bool(
        restart_dialogue and restart_dialogue.group(1).lower() == "true"
    )
    ordered = False
    pids_match = False
    restart_ok = False
    restart_info: dict = {"requested": restart_smoke}
    if restart_smoke:
        ready_at = log.find("llm-smoke: restart_ready")
        start_at = log.find("llm-smoke: restart_start")
        dialogue_at = log.find("llm-smoke: restart_dialogue")
        stop_at = log.find("llm-smoke: child_stopped")
        ordered = 0 <= ready_at < start_at < dialogue_at < stop_at
        if restart_ready and restart_start and restart_dialogue:
            ready_old = int(restart_ready.group(1))
            start_old = int(restart_start.group(1))
            start_new = int(restart_start.group(2))
            dialogue_old = int(restart_dialogue.group(3))
            dialogue_new = int(restart_dialogue.group(4))
            pids_match = (
                ready_old == child_pid == start_old == dialogue_old
                and start_new == dialogue_new == stop_pid
                and start_new != start_old
                and child_pids == sorted({start_old, start_new})
            )
        restart_ok = bool(
            ordered
            and pids_match
            and restart_old_gone
            and restart_old_port_closed
            and restart_start_owned
            and restart_dialogue_from_model
        )
        restart_info.update(
            {
                "ordered": ordered,
                "old_child_gone_logged": restart_old_gone,
                "old_port_closed_logged": restart_old_port_closed,
                "replacement_dialogue_from_model": restart_dialogue_from_model,
                "old_pid": int(restart_ready.group(1)) if restart_ready else None,
                "new_pid": new_pid,
                "replacement_backend": replacement_backend,
            }
        )

    llm = {
        "started": start_match is not None,
        "backend": actual_backend,
        "owned": start_match.group(3) == "True" if start_match else False,
        "dialogue_from_model": dialogue_ok,
        "child_stopped_log": child_stopped,
        "child_pid": child_pid,
        "child_pids": child_pids,
        "restart": restart_info,
    }

    if not start_match:
        return llm, "exported game did not log the bundled LLM child"
    if not dialogue_ok:
        return llm, "exported game did not produce a model dialogue line"
    if not llm["owned"]:
        return llm, "exported game reused an external LLM instead of owning the bundled child"
    if requested_backend != "auto" and actual_backend != requested_backend:
        return llm, (
            f"requested {requested_backend} backend but exported game launched "
            f"{actual_backend or 'none'}"
        )
    if restart_smoke and not restart_ok:
        return llm, "restart smoke did not prove old child exit before replacement"
    if (
        restart_smoke
        and requested_backend != "auto"
        and replacement_backend != requested_backend
    ):
        return llm, (
            f"requested {requested_backend} backend but restart launched "
            f"{replacement_backend or 'none'}"
        )
    if not child_stopped:
        return llm, "owned llama.cpp child did not shut down"
    if not restart_smoke and not single_child_ok:
        return llm, "smoke child PID did not remain stable through shutdown"
    if unexpected_restart:
        return llm, "unexpected restart lifecycle in non-restart smoke"
    if malformed_restart:
        return llm, "malformed restart marker in smoke log"
    return llm, None


def _verify_tts_payload(build: Path) -> dict:
    """Validate the bundled Python, service, selected voice and pinned model.

    Reads the TTS manifests and every pinned model file from the package. Returns
    a compact receipt summary, or raises ``OSError``/``ValueError`` on missing,
    drifted or hash-mismatched content.
    """
    manifest_path = build / "tts" / "TTS_MANIFEST.json"
    model_manifest_path = build / "tts" / "model-manifest.json"
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        model_manifest = json.loads(model_manifest_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise ValueError(f"TTS package manifests are missing or invalid: {error}") from error

    if manifest.get("python_version") != tts_runtime.TTS_PYTHON_VERSION:
        raise ValueError("TTS Python version does not match the pinned runtime")
    required = (
        build / "tts" / "python" / "python.exe",
        build / "services" / "tts" / "app.py",
        build / "services" / "tts" / "pyproject.toml",
        build / "services" / "tts" / "requirements.txt",
        build / "services" / "tts" / "requirements.lock.txt",
        build / "services" / "tts" / "WEIGHTS_LICENSE.txt",
        build / "services" / "tts" / "voices" / "README.md",
        build / "licenses" / f"CPython-{tts_runtime.TTS_PYTHON_VERSION}.txt",
        build / "licenses" / "Chatterbox-Turbo-MIT.txt",
        build / "licenses" / "Chatterbox-Python-THIRD-PARTY.md",
    )
    missing = [str(path.relative_to(build)) for path in required if not path.is_file()]
    if missing:
        raise ValueError("TTS package is missing: " + ", ".join(missing))

    model = manifest.get("model")
    if not isinstance(model, dict) or model.get("repo_id") != tts_runtime.TTS_MODEL_REPO:
        raise ValueError("TTS manifest does not identify the pinned Chatterbox repository")
    if model.get("revision") != tts_runtime.TTS_MODEL_REVISION or model.get("license") != "MIT":
        raise ValueError("TTS manifest model revision or license does not match the pinned release")
    if model_manifest != model:
        raise ValueError("TTS model manifest disagrees with the runtime manifest")
    model_files = model.get("files")
    if not isinstance(model_files, list) or [item.get("name") for item in model_files] != list(
        tts_runtime.TTS_MODEL_FILES
    ):
        raise ValueError("TTS model manifest has an unexpected file list")
    reference = (
        build / "tts" / "models" / "hf" / "hub"
        / ("models--" + tts_runtime.TTS_MODEL_REPO.replace("/", "--"))
        / "refs" / "main"
    )
    if not reference.is_file() or reference.read_text(encoding="utf-8").strip() != tts_runtime.TTS_MODEL_REVISION:
        raise ValueError("offline TTS model cache has a missing or mismatched revision reference")
    snapshot = build / Path(model.get("snapshot_directory", ""))
    checked_model_bytes = 0
    for item in model_files:
        path = snapshot / item["name"]
        if not path.is_file():
            raise ValueError(f"TTS model file is missing: {path.relative_to(build)}")
        if path.stat().st_size != item.get("bytes") or _sha256(path) != item.get("sha256"):
            raise ValueError(f"TTS model file hash/size mismatch: {path.relative_to(build)}")
        checked_model_bytes += path.stat().st_size

    voice = manifest.get("voice")
    if not isinstance(voice, dict):
        raise ValueError("TTS manifest has no selected voice")
    voice_id = voice.get("id")
    if not isinstance(voice_id, str) or not re.fullmatch(r"[a-z0-9][a-z0-9_-]{0,31}", voice_id):
        raise ValueError(f"TTS manifest voice ID is invalid: {voice_id!r}")
    voice_path = build / voice.get("path", "")
    expected_voice_path = Path("services/tts/voices") / f"{voice_id}.wav"
    if voice.get("path") != expected_voice_path.as_posix() or not voice_path.is_file():
        raise ValueError("selected TTS voice path does not match its ID or is missing")
    if voice.get("origin") != "original recording by project owner; distribution cleared by owner":
        raise ValueError("selected TTS voice provenance is missing")
    if voice_path.stat().st_size != voice.get("bytes") or _sha256(voice_path) != voice.get("sha256"):
        raise ValueError("selected TTS voice hash/size mismatch")
    included_voices = sorted(path.name for path in voice_path.parent.glob("*.wav"))
    if included_voices != [voice_path.name]:
        raise ValueError("TTS package includes WAV references outside the selected voice")
    if manifest.get("offline_model_loading") is not True:
        raise ValueError("TTS package is not marked for offline model loading")

    return {
        "python_version": manifest["python_version"],
        "model_repo": model["repo_id"],
        "model_revision": model["revision"],
        "model_files": len(model_files),
        "model_bytes": checked_model_bytes,
        "voice_id": voice_id,
        "voice_bytes": voice_path.stat().st_size,
        "offline_model_loading": True,
    }


def _assess_tts_smoke(log: str, port: int, expected_voice: str) -> tuple[dict, str | None]:
    """Validate that staged smoke started, synthesized with, and stopped its TTS child."""
    start_re = re.compile(
        r"tts-smoke: start pid=(\d+) owned=(true|false) "
        r"url=http://127\.0\.0\.1:(\d+)", re.IGNORECASE
    )
    speech_re = re.compile(
        r"package-smoke: tts=ok voice=([a-z0-9_-]+) sample_rate=(\d+) bytes=(\d+)",
        re.IGNORECASE,
    )
    stop_re = re.compile(
        r"tts-smoke: child_stopped=(true|false) pid=(\d+)", re.IGNORECASE
    )
    starts = list(start_re.finditer(log))
    speeches = list(speech_re.finditer(log))
    stops = list(stop_re.finditer(log))
    start = starts[0] if starts else None
    speech = speeches[0] if speeches else None
    stop = stops[0] if stops else None
    start_pid = int(start.group(1)) if start else None
    stop_pid = int(stop.group(2)) if stop else None
    child_pids = sorted({pid for pid in (start_pid, stop_pid) if pid is not None})
    result = {
        "owned": bool(start and start.group(2).lower() == "true"),
        "port": int(start.group(3)) if start else None,
        "voice": speech.group(1) if speech else None,
        "sample_rate": int(speech.group(2)) if speech else None,
        "wav_bytes": int(speech.group(3)) if speech else None,
        "child_pids": child_pids,
    }

    error = None
    if len(starts) != 1 or len(speeches) != 1 or len(stops) != 1:
        error = "TTS smoke did not produce exactly one start, synthesis, and stop marker"
    elif not result["owned"] or start_pid is None:
        error = "TTS smoke did not start an owned Chatterbox child"
    elif result["port"] != port:
        error = f"TTS smoke used port {result['port']} instead of {port}"
    elif result["voice"] != expected_voice:
        error = f"TTS smoke used voice {result['voice']!r} instead of {expected_voice!r}"
    elif result["sample_rate"] != 24_000 or result["wav_bytes"] is None or result["wav_bytes"] <= 44:
        error = "TTS smoke did not produce mono 24 kHz WAV audio"
    elif stop.group(1).lower() != "true" or stop_pid != start_pid:
        error = "TTS smoke child PID did not remain stable through shutdown"
    return result, error


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build-dir", default=str(DEFAULT_BUILD))
    parser.add_argument("--keep-stage", action="store_true")
    parser.add_argument("--skip-model-hash", action="store_true")
    parser.add_argument(
        "--backend",
        choices=("auto", "gpu", "cpu"),
        default="auto",
        help="force the packaged llama.cpp backend (default: auto)",
    )
    parser.add_argument(
        "--restart-smoke",
        action="store_true",
        help="kill the first bundled child and require a replacement for the next dialogue",
    )
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()

    build = _resolve(args.build_dir)
    executable = build / "CaissaGame.exe"
    config = build / "config" / "game-bots.json"
    engine = build / "engines" / "caissa" / "caissa.exe"
    ledger = build / "lore" / "zero" / "facts.json"
    model = build / "models" / MODEL_NAME
    embedding_model = build / "models" / semantic_memory.MODEL_NAME
    gpu_server = build / GPU_SERVER
    cpu_server = build / CPU_SERVER
    attribution = build / ATTRIBUTION_NAME

    result: dict = {
        "ok": False,
        "build_dir": str(build),
        "requested_backend": args.backend,
        "actual_backend": None,
        "replacement_backend": None,
    }
    missing = [
        str(path)
        for path in (
            executable,
            config,
            engine,
            ledger,
            build / "lore" / "zero" / "chess-knowledge.json",
            model,
            embedding_model,
            gpu_server,
            cpu_server,
            attribution,
            build / "README.md",
            build / game_runtime.PYTHON_EXE,
            build / "python" / "LICENSE.txt",
            build / "python" / "rating" / "cli.py",
            build / game_runtime.RATING_POOLS,
            build / game_runtime.STOCKFISH_EXE,
            build / game_runtime.STOCKFISH_EXE.parent / "SOURCE.md",
            build / game_runtime.STOCKFISH_SOURCE / "Copying.txt",
            build / game_runtime.STOCKFISH_SOURCE / "src" / "Makefile",
            build / game_runtime.STOCKFISH_SOURCE / "src" / game_runtime.NETWORK_NAME,
            build / "tts" / "TTS_MANIFEST.json",
            build / "tts" / "model-manifest.json",
            build / "tts" / "python" / "python.exe",
            build / "services" / "tts" / "app.py",
            build / "services" / "tts" / "requirements.lock.txt",
            build / "services" / "tts" / "WEIGHTS_LICENSE.txt",
        )
        if not path.is_file()
    ]
    if missing:
        result["error"] = "missing files"
        result["missing"] = missing
        if args.json:
            print(json.dumps(result, indent=2))
        else:
            print("missing files:\n  " + "\n  ".join(missing), file=sys.stderr)
        return 1

    try:
        tts_bundle = _verify_tts_payload(build)
        result["tts_bundle"] = tts_bundle
    except (OSError, ValueError) as error:
        result["error"] = f"TTS package validation: {error}"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1

    try:
        notice_text = attribution.read_text(encoding="utf-8", errors="replace")
    except OSError as error:
        result["error"] = f"attribution notice: {error}"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1
    missing_authors = _missing_scene_authors(notice_text)
    result["attribution"] = {
        "path": str(attribution),
        "bytes": attribution.stat().st_size,
        "sha256": _sha256(attribution),
        "missing_authors": missing_authors,
    }
    if missing_authors:
        result["error"] = "attribution notice is missing author(s): " + ", ".join(missing_authors)
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1

    runtime_dir = build / "llama"
    missing_runtime = [
        name for name in GPU_DLLS if not (runtime_dir / name).is_file()
    ] + [name for name in CPU_DLLS if not (runtime_dir / "cpu" / name).is_file()]
    result["llama_runtime"] = {
        "directory": str(runtime_dir),
        "gpu_server": str(gpu_server),
        "cpu_server": str(cpu_server),
        "missing_dlls": missing_runtime,
    }
    if missing_runtime:
        result["error"] = "missing llama.cpp DLLs"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1

    try:
        catalog = json.loads(config.read_text(encoding="utf-8"))
        bots = catalog.get("bots", [])
        result["config"] = {"bots": len(bots), "pool_id": catalog.get("pool_id")}
        if len(bots) != 5:
            raise ValueError(f"expected 5 bots, found {len(bots)}")
    except (OSError, ValueError, json.JSONDecodeError) as error:
        result["error"] = f"config: {error}"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1

    engine_ok, engine_output = _run_engine(engine)
    result["engine"] = {"ok": engine_ok, "output_tail": engine_output}
    if not engine_ok:
        result["error"] = "engine did not answer UCI"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1

    model_size = model.stat().st_size
    result["model"] = {"path": str(model), "bytes": model_size, "size_ok": model_size == MODEL_SIZE}
    if model_size != MODEL_SIZE:
        result["error"] = f"model size {model_size:,} != {MODEL_SIZE:,}"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1
    if not args.skip_model_hash:
        model_hash = _sha256(model)
        result["model"]["sha256"] = model_hash
        if model_hash != MODEL_SHA256:
            result["error"] = "model SHA-256 mismatch"
            print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
            return 1

    if (embedding_model.stat().st_size != semantic_memory.MODEL_BYTES or
            _sha256(embedding_model) != semantic_memory.MODEL_SHA256):
        result["error"] = "semantic memory model size or SHA-256 mismatch"
        print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
        return 1
    result["embedding_model"] = {"path": str(embedding_model), "bytes": semantic_memory.MODEL_BYTES,
                                 "sha256": semantic_memory.MODEL_SHA256}

    for relative, expected in (
        (game_runtime.STOCKFISH_EXE, game_runtime.STOCKFISH_EXE_SHA256),
        (game_runtime.STOCKFISH_SOURCE / "src" / game_runtime.NETWORK_NAME,
         game_runtime.NETWORK_SHA256),
        *((Path("licenses") / name, digest) for name, _, digest in game_runtime.COMPONENT_NOTICES),
    ):
        if not (build / relative).is_file() or _sha256(build / relative) != expected:
            result["error"] = f"SHA-256 mismatch: {relative.as_posix()}"
            print(json.dumps(result, indent=2) if args.json else result["error"], file=sys.stderr)
            return 1

    staged = _stage(build)
    result["staged"] = str(staged)
    try:
        staged_model = staged / "models" / MODEL_NAME
        result["model_beside_executable"] = {
            "path": str(staged_model),
            "bytes": staged_model.stat().st_size if staged_model.is_file() else 0,
        }
        if not staged_model.is_file() or staged_model.stat().st_size != MODEL_SIZE:
            result["error"] = "model is missing or truncated in the staged layout"
            return 1

        staged_attribution = staged / ATTRIBUTION_NAME
        result["attribution_beside_executable"] = {
            "path": str(staged_attribution),
            "bytes": staged_attribution.stat().st_size if staged_attribution.is_file() else 0,
        }
        if not staged_attribution.is_file():
            result["error"] = "attribution notice is missing from the staged layout"
            return 1

        staged_engine_ok, staged_engine_output = _run_engine(
            staged / "engines" / "caissa" / "caissa.exe"
        )
        result["engine_beside_executable"] = {
            "ok": staged_engine_ok,
            "output_tail": staged_engine_output,
        }
        if not staged_engine_ok:
            result["error"] = "copied engine did not answer UCI from the staged layout"
            return 1

        smoke_port = _free_port()
        tts_smoke_port = _free_port()
        returncode, output, log = _run_game(
            staged / "CaissaGame.exe",
            staged,
            smoke_port,
            tts_smoke_port=tts_smoke_port,
            restart_smoke=args.restart_smoke,
            backend=args.backend,
        )
        result["game"] = {
            "returncode": returncode,
            "smoke_port": smoke_port,
            "tts_smoke_port": tts_smoke_port,
        }
        expected_root = f"root={staged}"
        expected_config = f"config={staged / 'config' / 'game-bots.json'}"
        layout_ok = expected_root in log and expected_config in log
        llm, smoke_error = _assess_llm_smoke(log, args.backend, args.restart_smoke)
        tts, tts_smoke_error = _assess_tts_smoke(
            log, tts_smoke_port, tts_bundle["voice_id"]
        )
        child_pids = [int(pid) for pid in llm["child_pids"]]
        tts_child_pids = [int(pid) for pid in tts["child_pids"]]
        result["actual_backend"] = llm["backend"]
        result["replacement_backend"] = llm["restart"].get("replacement_backend")
        result["game"]["layout_log"] = layout_ok
        result["game"]["stockfish"] = (
            f"package-smoke: stockfish=ok path={staged / game_runtime.STOCKFISH_EXE}" in log
        )
        result["game"]["rating"] = (
            f"package-smoke: rating=ok path={staged / game_runtime.PYTHON_EXE}" in log
        )
        port_closed = _wait_until(lambda: not _port_open(smoke_port))
        child_gone = bool(child_pids) and all(
            _wait_until(lambda pid=pid: not _process_alive(pid)) for pid in child_pids
        )
        llm["port_closed"] = port_closed
        llm["child_gone"] = child_gone
        result["game"]["llm"] = llm
        tts_port_closed = _wait_until(lambda: not _port_open(tts_smoke_port))
        tts_child_gone = bool(tts_child_pids) and all(
            _wait_until(lambda pid=pid: not _process_alive(pid)) for pid in tts_child_pids
        )
        tts["port_closed"] = tts_port_closed
        tts["child_gone"] = tts_child_gone
        result["game"]["tts"] = tts
        result["game"]["log_tail"] = (log or output)[-1500:]
        if returncode != 0:
            result["error"] = f"exported game exited {returncode}"
        elif not layout_ok:
            result["error"] = "exported game did not log the staged engine/config root"
        elif not result["game"]["stockfish"] or not result["game"]["rating"]:
            result["error"] = "exported game did not exercise the staged Stockfish and rating runtimes"
        elif smoke_error:
            result["error"] = smoke_error
        elif tts_smoke_error:
            result["error"] = tts_smoke_error
        elif not result["game"]["tts"]["child_gone"]:
            result["error"] = "owned Chatterbox child did not shut down"
        elif not result["game"]["tts"]["port_closed"]:
            result["error"] = "owned Chatterbox loopback port remained open"
        elif not result["game"]["llm"]["child_gone"]:
            result["error"] = "owned llama.cpp child did not shut down"
        elif result["game"]["llm"]["port_closed"] is False:
            result["error"] = "owned llama.cpp loopback port remained open"
        elif "Could not load config" in log:
            result["error"] = "exported game reported a config load failure"
        else:
            result["ok"] = True
        if not result["ok"]:
            for pid in sorted(set(child_pids + tts_child_pids)):
                if _process_alive(pid):
                    subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True)
    finally:
        if result["ok"] and not args.keep_stage:
            shutil.rmtree(staged, ignore_errors=True)

    if args.json:
        print(json.dumps(result, indent=2))
    else:
        print(f"export smoke: {'PASS' if result['ok'] else 'FAIL'}")
        print(f"  config: {result['config']}")
        print(f"  engine UCI: {'ok' if engine_ok else 'failed'}")
        print(f"  model: {model_size:,} bytes")
        attribution_result = result.get("attribution", {})
        print(
            f"  attribution: {attribution_result.get('bytes', 0):,} bytes "
            f"authors_ok={not attribution_result.get('missing_authors')}"
        )
        print(
            f"  backend: requested={result.get('requested_backend')} "
            f"actual={result.get('actual_backend')}"
        )
        llm = result.get("game", {}).get("llm", {})
        if llm:
            print(
                f"  llm: backend={llm.get('backend')} owned={llm.get('owned')} "
                f"dialogue={llm.get('dialogue_from_model')} "
                f"child_stopped={llm.get('child_gone')} "
                f"port_closed={llm.get('port_closed')}"
            )
            restart = llm.get("restart", {})
            if restart.get("requested"):
                print(
                    f"  restart: old_pid={restart.get('old_pid')} "
                    f"new_pid={restart.get('new_pid')} "
                    f"backend={restart.get('replacement_backend')} "
                    f"ordered={restart.get('ordered')} "
                    f"replacement_dialogue={restart.get('replacement_dialogue_from_model')}"
                )
        tts = result.get("game", {}).get("tts", {})
        if tts:
            print(
                f"  tts: voice={tts.get('voice')} sample_rate={tts.get('sample_rate')} "
                f"owned={tts.get('owned')} child_stopped={tts.get('child_gone')} "
                f"port_closed={tts.get('port_closed')}"
            )
        print(f"  staged: {staged}")
        if not result["ok"]:
            print(result.get("error", "unknown failure"), file=sys.stderr)
    return 0 if result["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
