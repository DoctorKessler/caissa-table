"""Run the complete character pose export pipeline.

The orchestrator launches Blender headlessly with the approved source library,
then runs the Pillow-based validation against the generated manifest and PNGs.
It exits nonzero if either stage fails.

Run from the repository root:

  ./.venv/Scripts/python.exe scripts/export_character_poses.py

Use --validate-only to check existing assets without re-rendering.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_CONFIG = ROOT / "config" / "character-pose-export.json"
EXPORT_SCRIPT = ROOT / "scripts" / "export_character_pose_sprites.py"
VALIDATE_SCRIPT = ROOT / "scripts" / "validate_character_pose_export.py"
BLENDER_CANDIDATES = (
    Path("C:/Program Files/Blender Foundation/Blender 5.2/blender.exe"),
    Path("C:/Program Files/Blender Foundation/Blender 5.2/blender"),
)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, default=DEFAULT_CONFIG)
    parser.add_argument("--blender", type=Path, default=None)
    parser.add_argument(
        "--validate-only",
        action="store_true",
        help="Skip Blender and validate the existing export.",
    )
    parser.add_argument(
        "--render-only",
        action="store_true",
        help="Run Blender without the validation stage.",
    )
    return parser.parse_args()


def find_blender(override: Path | None) -> Path:
    if override is not None:
        if override.is_file():
            return override
        raise FileNotFoundError(f"Blender executable not found: {override}")
    configured = os.environ.get("BLENDER_EXE")
    candidates = [Path(configured)] if configured else []
    candidates.extend(BLENDER_CANDIDATES)
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    raise FileNotFoundError(
        "Blender 5.2 was not found; set BLENDER_EXE or pass --blender."
    )


def find_validation_python() -> Path:
    candidates = [
        ROOT / ".venv" / "Scripts" / "python.exe",
        Path(sys.executable),
    ]
    for candidate in candidates:
        if not candidate.is_file():
            continue
        probe = subprocess.run(
            [str(candidate), "-c", "import PIL"],
            cwd=ROOT,
            capture_output=True,
            text=True,
        )
        if probe.returncode == 0:
            return candidate
    raise RuntimeError(
        "Pillow is unavailable; run the pipeline with .venv/Scripts/python.exe "
        "or install Pillow in the selected interpreter."
    )


def main() -> None:
    args = parse_args()
    config_path = args.config.resolve()
    config = json.loads(config_path.read_text(encoding="utf-8"))
    source_library = (ROOT / config["source_library"]).resolve()

    if not args.validate_only:
        blender = find_blender(args.blender)
        if not source_library.is_file():
            raise FileNotFoundError(f"Pose library not found: {source_library}")
        command = [
            str(blender),
            "--background",
            "--factory-startup",
            str(source_library),
            "--python",
            str(EXPORT_SCRIPT),
            "--",
            "--config",
            str(config_path),
        ]
        print("RUN", " ".join(command))
        result = subprocess.run(command, cwd=ROOT)
        if result.returncode != 0:
            raise SystemExit(result.returncode)

    if not args.render_only:
        python = find_validation_python()
        command = [
            str(python),
            str(VALIDATE_SCRIPT),
            "--config",
            str(config_path),
        ]
        print("RUN", " ".join(command))
        result = subprocess.run(command, cwd=ROOT)
        if result.returncode != 0:
            raise SystemExit(result.returncode)


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print(f"character-pose-export failed: {error}", file=sys.stderr)
        raise SystemExit(1)
