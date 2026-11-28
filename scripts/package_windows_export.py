"""Copy the external, non-embedded assets into a Windows export directory.

The Godot export contains the C# assemblies, PCK, scene and UI. It deliberately
cannot contain the GPL/MIT chess engine, the JSON catalog, the multi-gigabyte
LLM weights or the native llama.cpp runtime. This script puts those beside
``CaissaGame.exe`` and writes a machine-readable receipt of exactly what is
present.

Existing targets are reused only after their contents are proven identical to
the source; size and modification time alone are not trusted.

Inputs
    --build-dir DIR      export directory, default build/windows
    --model FILE         GGUF model, default models/qwen3.5-4b-q4_k_m.gguf
    --runtime DIR        llama.cpp runtime root, default tools/llama.cpp
    --runtime-cache DIR  pinned CPython and Stockfish cache, default tools/windows-runtime
    --hardlink-model     link instead of copy (local smoke only; not a portable
                         distribution layout)
    --json               emit one JSON object

Outputs
    build/windows/ATTRIBUTION.md
    build/windows/config/game-bots.json
    build/windows/config/zero-poses.json
    build/windows/engines/caissa/caissa.exe
    build/windows/engines/stockfish/stockfish.exe and source tree
    build/windows/python/ (isolated CPython, SQLite, rating module and license)
    build/windows/config/rating-pools.json (generated from the lab YAML)
    build/windows/lore/zero/facts.json
    build/windows/models/qwen3.5-4b-q4_k_m.gguf
    build/windows/models/all-MiniLM-L6-v2-ggml-model-f16.gguf
    build/windows/models/manifest.json
    build/windows/llama/llama-server.exe and DLLs
    build/windows/llama/cpu/llama-server.exe and DLLs
    build/windows/services/tts/ and voices/<selected voice>.wav
    build/windows/tts/python/ and models/hf/ (offline Chatterbox runtime)
    build/windows/tts/TTS_MANIFEST.json and licenses/
    build/windows/COPY_MANIFEST.json

Failure modes
    Missing exported executable, engine, config, model, either llama.cpp
    server, the Zero lore ledger, or the scene attribution notice; a failed
    copy; a read/write error.
    Exits non-zero and does not claim a complete layout.

Not copied by this script
    Player rating data (created in the per-user game directory) and scene source
    .blend files. The rating data is created at runtime; scene source is covered
    by the shipped asset attribution notice.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import sys
import tempfile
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
DEFAULT_MODEL = ROOT / "models" / "qwen3.5-4b-q4_k_m.gguf"
DEFAULT_RUNTIME = ROOT / "tools" / "llama.cpp"
MODEL_SIZE = 3_032_091_584
MODEL_SHA256 = "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14"
ATTRIBUTION = ROOT / "game" / "ATTRIBUTION.md"
PLAYER_README = ROOT / "game" / "WINDOWS_README.md"


def _resolve(value: str) -> Path:
    path = Path(value).expanduser()
    return path if path.is_absolute() else (ROOT / path)


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _copy(source: Path, target: Path, link: bool = False) -> str:
    target.parent.mkdir(parents=True, exist_ok=True)
    if target.exists():
        # Metadata is not proof of content: a stale DLL can preserve both
        # size and mtime. Reuse only when the bytes are the same.
        if os.path.samefile(source, target):
            if link or source.resolve() == target.resolve():
                return "existing"
            # Replace a previous local smoke hardlink with a standalone copy.
        elif (
            target.stat().st_size == source.stat().st_size
            and _sha256(source) == _sha256(target)
        ):
            return "existing"
        target.unlink()
    if link:
        try:
            os.link(source, target)
            return "hardlink"
        except OSError as error:
            print(f"hardlink failed ({error}); copying instead", file=sys.stderr)
    shutil.copy2(source, target)
    return "copy"


def _runtime_files(runtime: Path) -> list[tuple[Path, Path]]:
    """Return the redistributable GPU and CPU runtime files, excluding archives."""
    if not runtime.is_dir():
        return []

    pairs = [
        (source, Path("llama") / source.name)
        for source in sorted(runtime.iterdir())
        if source.is_file() and source.suffix.lower() != ".zip"
    ]
    cpu = runtime / "cpu"
    if cpu.is_dir():
        pairs.extend(
            (source, Path("llama") / "cpu" / source.relative_to(cpu))
            for source in sorted(cpu.rglob("*"))
            if source.is_file() and source.suffix.lower() != ".zip"
        )
    return pairs


def _copy_attribution(build: Path) -> dict:
    """Copy the scene attribution notice to the package root."""
    target = build / "ATTRIBUTION.md"
    mode = _copy(ATTRIBUTION, target)
    return {
        "path": target.name,
        "bytes": target.stat().st_size,
        "sha256": _sha256(target),
        "mode": mode,
        "role": "scene asset attribution",
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build-dir", default=str(DEFAULT_BUILD))
    parser.add_argument("--model", default=str(DEFAULT_MODEL))
    parser.add_argument("--runtime", default=str(DEFAULT_RUNTIME))
    parser.add_argument(
        "--runtime-cache", default=str(ROOT / "tools" / "windows-runtime"),
        help="cache for pinned CPython and Stockfish downloads",
    )
    parser.add_argument("--hardlink-model", action="store_true")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()

    build = _resolve(args.build_dir)
    model = _resolve(args.model)
    embedding_model = ROOT / "models" / semantic_memory.MODEL_NAME
    runtime = _resolve(args.runtime)
    executable = build / "CaissaGame.exe"
    engine = ROOT / "engines" / "caissa" / "caissa.exe"
    config = ROOT / "config" / "game-bots.json"
    pose_config = ROOT / "config" / "zero-poses.json"
    ledger = ROOT / "lore" / "zero" / "facts.json"
    chess_knowledge = ROOT / "lore" / "zero" / "chess-knowledge.json"
    voice_manifest = ROOT / "lore" / "zero" / "voice-manifest.json"
    gpu_server = runtime / "llama-server.exe"
    cpu_server = runtime / "cpu" / "llama-server.exe"
    attribution = ATTRIBUTION

    required = {
        "exported executable": executable,
        "engine": engine,
        "config": config,
        "Zero pose registry": pose_config,
        "Zero lore ledger": ledger,
        "Zero chess reference": chess_knowledge,
        "Zero voice manifest": voice_manifest,
        "model": model,
        "semantic memory model": embedding_model,
        "GPU llama-server": gpu_server,
        "CPU llama-server": cpu_server,
        "scene attribution": attribution,
        "player README": PLAYER_README,
        "model manifest": ROOT / "models" / "manifest.json",
    }
    missing = [f"{label}: {path}" for label, path in required.items() if not path.is_file()]
    if missing:
        print("cannot package:\n  " + "\n  ".join(missing), file=sys.stderr)
        if not executable.is_file():
            print(
                'Export first:\n  "C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/'
                'Godot_v4.7.2-stable_mono_win64_console.exe" --headless '
                '--path game/godot --export-release "Windows Desktop" '
                'build/windows/CaissaGame.exe',
                file=sys.stderr,
            )
        return 1

    if (embedding_model.stat().st_size != semantic_memory.MODEL_BYTES or
            _sha256(embedding_model) != semantic_memory.MODEL_SHA256):
        print("cannot package: semantic memory model does not match its pinned size and SHA-256", file=sys.stderr)
        return 1

    if model.stat().st_size != MODEL_SIZE:
        print(
            f"warning: model size is {model.stat().st_size:,}, expected {MODEL_SIZE:,}",
            file=sys.stderr,
        )

    files = [_copy_attribution(build)]
    for source, relative in (
        (PLAYER_README, Path("README.md")),
        (config, Path("config") / "game-bots.json"),
        (pose_config, Path("config") / "zero-poses.json"),
        (engine, Path("engines") / "caissa" / "caissa.exe"),
        (ledger, Path("lore") / "zero" / "facts.json"),
        (chess_knowledge, Path("lore") / "zero" / "chess-knowledge.json"),
        (voice_manifest, Path("lore") / "zero" / "voice-manifest.json"),
        (ROOT / "models" / "manifest.json", Path("models") / "manifest.json"),
    ):
        target = build / relative
        mode = _copy(source, target)
        files.append(
            {
                "path": relative.as_posix(),
                "bytes": target.stat().st_size,
                "sha256": _sha256(target),
                "mode": mode,
            }
        )

    runtime_pairs = _runtime_files(runtime)
    if not runtime_pairs:
        print(f"cannot package: no runtime files under {runtime}", file=sys.stderr)
        return 1
    for source, relative in runtime_pairs:
        target = build / relative
        mode = _copy(source, target)
        files.append(
            {
                "path": relative.as_posix(),
                "bytes": target.stat().st_size,
                "sha256": _sha256(target),
                "mode": mode,
                "role": "bundled llama.cpp runtime",
            }
        )

    try:
        with tempfile.TemporaryDirectory(prefix="caissa-runtime-") as prepared:
            payload = Path(prepared)
            game_runtime.prepare(ROOT, _resolve(args.runtime_cache), payload)
            for source in sorted(path for path in payload.rglob("*") if path.is_file()):
                relative = source.relative_to(payload)
                target = build / relative
                mode = _copy(source, target)
                files.append({
                    "path": relative.as_posix(),
                    "bytes": target.stat().st_size,
                    "sha256": _sha256(target),
                    "mode": mode,
                    "role": "packaged rating or analysis runtime",
                })
    except (OSError, ValueError) as error:
        print(f"cannot package rating and analysis runtime: {error}", file=sys.stderr)
        return 1

    try:
        python_base, site_packages = tts_runtime.resolve_environment(ROOT)
        tts_receipt = tts_runtime.prepare(
            ROOT,
            build,
            python_base=python_base,
            site_packages=site_packages,
        )
        files.extend(
            {
                **item,
                "mode": "package",
            }
            for item in tts_receipt["files"]
        )
    except (OSError, ValueError) as error:
        print(f"cannot package Chatterbox runtime: {error}", file=sys.stderr)
        return 1

    model_target = build / "models" / model.name
    model_mode = _copy(model, model_target, link=args.hardlink_model)
    files.append(
        {
            "path": model_target.relative_to(build).as_posix(),
            "bytes": model_target.stat().st_size,
            "sha256": _sha256(model_target),
            "mode": model_mode,
            "role": "bundled llama.cpp GGUF; started by CaissaGame",
        }
    )

    embedding_target = build / "models" / semantic_memory.MODEL_NAME
    embedding_mode = _copy(embedding_model, embedding_target, link=args.hardlink_model)
    files.append({"path": embedding_target.relative_to(build).as_posix(),
                  "bytes": embedding_target.stat().st_size, "sha256": _sha256(embedding_target),
                  "mode": embedding_mode, "role": "local conversation memory embedding model"})

    receipt = {
        "schema": "caissa/windows-layout/v1",
        "executable": "CaissaGame.exe",
        "files": files,
        "llama_runtime": {
            "source": str(runtime),
            "directory": "llama",
            "gpu_server": "llama/llama-server.exe",
            "cpu_server": "llama/cpu/llama-server.exe",
            "backend_selection": "GPU device probe, then CPU fallback",
        },
        "not_included": [
            "Player rating data (created in the per-user game directory)",
            "scene source .blend files (the shipped notice covers the exported assets)",
        ],
        "tts_runtime": {
            "python_version": tts_receipt["python"]["version"],
            "python_executable": tts_receipt["python"]["executable"],
            "service_script": tts_receipt["service"]["script"],
            "model": tts_receipt["model"],
            "voice": tts_receipt["voice"],
            "offline_model_loading": tts_receipt["offline_model_loading"],
            "licenses": tts_receipt["licenses"],
        },
        "rating_runtime": {
            "version": game_runtime.PYTHON_VERSION,
            "executable": game_runtime.PYTHON_EXE.as_posix(),
            "pools": game_runtime.RATING_POOLS.as_posix(),
            "archive_sha256": game_runtime.PYTHON_SHA256,
            "database": "user://rating.sqlite3",
        },
        "stockfish": {
            "version": game_runtime.STOCKFISH_VERSION,
            "executable": game_runtime.STOCKFISH_EXE.as_posix(),
            "source": game_runtime.STOCKFISH_SOURCE.as_posix(),
            "archive_sha256": game_runtime.STOCKFISH_SHA256,
        },
        "required_beside_executable": [
            "ATTRIBUTION.md",
            "config/game-bots.json",
            "config/zero-poses.json",
            "engines/caissa/caissa.exe",
            "engines/stockfish/stockfish.exe and source/",
            "python/ (embedded interpreter, rating module, license)",
            "config/rating-pools.json",
            "lore/zero/facts.json",
            "lore/zero/chess-knowledge.json",
            "models/qwen3.5-4b-q4_k_m.gguf",
            f"models/{semantic_memory.MODEL_NAME}",
            "llama/llama-server.exe (and DLLs)",
            "llama/cpu/llama-server.exe (and DLLs)",
            "services/tts/app.py and requirements.lock.txt",
            "tts/python/ (isolated Chatterbox runtime)",
            "tts/models/hf/ (pinned offline Chatterbox Turbo model)",
            "services/tts/voices/<voice>.wav (project-owner recording)",
            "tts/TTS_MANIFEST.json and licenses/ (runtime and notices)",
        ],
        "embedded_in_executable": [
            "Godot runtime and project PCK",
            "C# assemblies and .NET runtime",
        ],
        "runtime_cache_note": "first launch may materialize %LOCALAPPDATA%/data_CaissaGame_windows_x86_64; it is a generated cache, not a file to copy",
        "external_services": {
            "llama_url": "http://127.0.0.1:8080",
            "tts_url": "http://127.0.0.1:8765",
            "note": "llama.cpp and Chatterbox are bundled and supervised by CaissaGame; both bind to loopback, and Zero uses text-only dialogue when speech is unavailable",
        },
    }
    receipt_path = build / "COPY_MANIFEST.json"
    receipt_path.write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")

    if args.json:
        print(json.dumps({"ok": True, "build_dir": str(build), "receipt": str(receipt_path), **receipt}, indent=2))
    else:
        print(f"packaged {len(files)} external asset(s) into {build}")
        for item in files:
            print(f"  {item['path']}  {item['bytes']:,} bytes  ({item['mode']})")
        print(f"receipt: {receipt_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
