"""Load .env and report which variables are set, without printing secrets.

Stdlib only, so the lab works before any dependency install. The Godot client
reads real OS environment variables; this file is for the Python lab and CLIs.

    python scripts/check_env.py
    from scripts.check_env import load_env   # dict of the .env values
"""

from __future__ import annotations

import os
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ENV_FILE = ROOT / ".env"

GROUPS: dict[str, list[str]] = {
    "engines": ["CAISSA_ENGINE_PATH", "CAISSA_NET_PATH", "STOCKFISH_PATH"],
    "game": ["GODOT_PATH", "GODOT_CONSOLE_PATH", "GODOT_PROJECT_DIR", "GODOT_MCP_URL"],
    "blender": ["BLENDER_PATH", "BLENDER_HOST", "BLENDER_PORT"],
    "llm": [
        "LLAMA_SERVER_URL",
        "LLAMA_SERVER_PATH",
        "LLAMA_MODEL_PATH",
        "LLAMA_CTX_SIZE",
        "LLAMA_MAX_TOKENS",
    ],
    "tts": [
        "CHATTERBOX_DIR",
        "TTS_HOST",
        "TTS_PORT",
        "TTS_DEVICE",
        "TTS_VOICE_DIR",
        "TTS_OUTPUT_DIR",
        "TTS_MOCK",
    ],
    "online": ["LICHESS_BOT_TOKEN", "LICHESS_BOT_USERNAME"],
    "data": ["CHESSBOT_DB_PATH", "CAISSA_RATING_DB"],
}
SECRETS = {"LICHESS_BOT_TOKEN", "HF_TOKEN"}
# Checked for existence when they carry a path; missing ones are reported as pending.
FILE_PATHS = {
    "CAISSA_ENGINE_PATH",
    "CAISSA_NET_PATH",
    "STOCKFISH_PATH",
    "GODOT_PATH",
    "GODOT_CONSOLE_PATH",
    "GODOT_PROJECT_DIR",
    "BLENDER_PATH",
    "LLAMA_SERVER_PATH",
    "LLAMA_MODEL_PATH",
    "CHATTERBOX_DIR",
    "TTS_VOICE_DIR",
    "TTS_OUTPUT_DIR",
}
# Everything else may be empty while a component is still to be installed.
REQUIRED_NOW = {"BLENDER_PATH"}


def load_env(path: Path = ENV_FILE) -> dict[str, str]:
    """Parse KEY=VALUE lines; comments, blanks and simple quoting are handled."""
    values: dict[str, str] = {}
    if not path.is_file():
        return values
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, _, value = line.partition("=")
        value = value.strip()
        if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
            value = value[1:-1]
        values[key.strip()] = value
    return values


def resolve(value: str) -> Path:
    p = Path(value)
    return p if p.is_absolute() else ROOT / p


def main() -> int:
    env = load_env()
    if not env:
        print(f"no readable {ENV_FILE.name}: copy .env.example and fill it in")
        return 1
    if not (ROOT / ".git").exists():
        print(f"warning: {ROOT} is not a git repository, so the .gitignore here has no effect")
        print("         (the new .env, models/ and data/audio/ entries do nothing until it is one)")
        print()
    missing_required: list[str] = []
    pending: list[str] = []
    secrets_set = 0
    for group, names in GROUPS.items():
        print(f"[{group}]")
        for name in names:
            value = env.get(name, "")
            if not value:
                state = "unset (secret)" if name in SECRETS else "unset"
                print(f"  {name:<22} {state}")
                if name in REQUIRED_NOW:
                    missing_required.append(name)
                continue
            if name in SECRETS:
                secrets_set += 1
                print(f"  {name:<22} set ({len(value)} chars, not shown)")
            elif name in FILE_PATHS:
                path = resolve(value)
                if path.exists():
                    print(f"  {name:<22} {value} (exists)")
                else:
                    print(f"  {name:<22} {value} (not downloaded/installed yet)")
                    if name in ("LLAMA_MODEL_PATH", "CHATTERBOX_DIR"):
                        pending.append(name)
                    if name in REQUIRED_NOW:
                        missing_required.append(name)
            else:
                print(f"  {name:<22} {value}")
        print()
    print(f"secrets configured: {secrets_set}; pending downloads: {len(pending)}")
    if missing_required:
        print("required now but missing: " + ", ".join(missing_required))
        return 1
    print("required-now variables are in place")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
