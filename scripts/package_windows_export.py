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
    --hardlink-model     link instead of copy (local smoke only; not a portable
                         distribution layout)
    --json               emit one JSON object

Outputs
    build/windows/ATTRIBUTION.md
    build/windows/config/game-bots.json
    build/windows/engines/caissa/caissa.exe
    build/windows/models/qwen3.5-4b-q4_k_m.gguf
    build/windows/models/manifest.json
    build/windows/llama/llama-server.exe and DLLs
    build/windows/llama/cpu/llama-server.exe and DLLs
    build/windows/COPY_MANIFEST.json

Failure modes
    Missing exported executable, engine, config, model, either llama.cpp
    server, or the scene attribution notice; a failed copy; a read/write error.
    Exits non-zero and does not claim a complete layout.

Not copied by this script
    Chatterbox/TTS environment and weights, Python and the rating ledger,
    Stockfish, voice references. Those need separate shipping decisions; the
    receipt lists them so a release cannot silently omit them.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_BUILD = ROOT / "build" / "windows"
DEFAULT_MODEL = ROOT / "models" / "qwen3.5-4b-q4_k_m.gguf"
DEFAULT_RUNTIME = ROOT / "tools" / "llama.cpp"
MODEL_SIZE = 3_032_091_584
MODEL_SHA256 = "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14"
ATTRIBUTION = ROOT / "game" / "ATTRIBUTION.md"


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
            return "existing"
        if (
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
    parser.add_argument("--hardlink-model", action="store_true")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()

    build = _resolve(args.build_dir)
    model = _resolve(args.model)
    runtime = _resolve(args.runtime)
    executable = build / "CaissaGame.exe"
    engine = ROOT / "engines" / "caissa" / "caissa.exe"
    config = ROOT / "config" / "game-bots.json"
    gpu_server = runtime / "llama-server.exe"
    cpu_server = runtime / "cpu" / "llama-server.exe"
    attribution = ATTRIBUTION

    required = {
        "exported executable": executable,
        "engine": engine,
        "config": config,
        "model": model,
        "GPU llama-server": gpu_server,
        "CPU llama-server": cpu_server,
        "scene attribution": attribution,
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

    if model.stat().st_size != MODEL_SIZE:
        print(
            f"warning: model size is {model.stat().st_size:,}, expected {MODEL_SIZE:,}",
            file=sys.stderr,
        )

    files = [_copy_attribution(build)]
    for source, relative in (
        (config, Path("config") / "game-bots.json"),
        (engine, Path("engines") / "caissa" / "caissa.exe"),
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
            "Chatterbox Turbo Python 3.11 environment and weights (services/tts, models/hf)",
            "Python rating runtime and data/rating.sqlite3",
            "Stockfish (optional GPLv3 separate executable)",
            "licensed voice reference clips",
            "scene source .blend files (the shipped notice covers the exported assets)",
        ],
        "rating_runtime": "decision-required: bundle CPython or port Glicko-2 to C#",
        "required_beside_executable": [
            "ATTRIBUTION.md",
            "config/game-bots.json",
            "engines/caissa/caissa.exe",
            "models/qwen3.5-4b-q4_k_m.gguf",
            "llama/llama-server.exe (and DLLs)",
            "llama/cpu/llama-server.exe (and DLLs)",
        ],
        "embedded_in_executable": [
            "Godot runtime and project PCK",
            "C# assemblies and .NET runtime",
        ],
        "runtime_cache_note": "first launch may materialize %LOCALAPPDATA%/data_CaissaGame_windows_x86_64; it is a generated cache, not a file to copy",
        "external_services": {
            "llama_url": "http://127.0.0.1:8080",
            "tts_url": "http://127.0.0.1:8765",
            "note": "llama.cpp is bundled and supervised by CaissaGame; Chatterbox remains external and the game degrades to text-only if absent",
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
