"""Generate Zero's authored voice clips as unapproved candidates.

Reads the authored intro, reaction, and fixed scripted-fallback text, calls the
local Chatterbox service once per clip, writes each WAV under ``candidates/``
and records the exact voice, model/configuration, source text hash, path and
duration in a manifest. Approved clips live under a separate ``approved/``
directory and are never overwritten by this script.

    ./.venv/Scripts/python.exe scripts/generate_zero_voice_pack.py --service http://127.0.0.1:8765
    ./.venv/Scripts/python.exe scripts/generate_zero_voice_pack.py --set scripted --dry-run
    ./.venv/Scripts/python.exe scripts/generate_zero_voice_pack.py --json

A candidate is not an approved performance. Human audition is still required.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import time
import urllib.error
import urllib.request
import wave
from datetime import datetime, timezone
from io import BytesIO
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
LORE = ROOT / "lore" / "zero"
RUNTIME = ROOT / "game" / "godot" / "assets" / "zero"
VOICE_ROOT = ROOT / "game" / "godot" / "assets" / "voice"
MANIFEST = LORE / "voice-manifest.json"
MODEL_ID = "chatterbox-turbo"
VOICE_CONFIG = "pcm16-24k-v1"
CLIP_RE = re.compile(r"^[a-z0-9][a-z0-9_]{2,63}$")
PROVIDER = "chatterbox"


def load(path: Path) -> dict:
    with path.open(encoding="utf-8") as handle:
        return json.load(handle)


def resolve_directory(resource_path: str) -> Path:
    prefix = "res://"
    if not resource_path.startswith(prefix):
        raise SystemExit(f"unsupported clip directory: {resource_path}")
    return ROOT / "game" / "godot" / resource_path[len(prefix):]


def wav_duration(payload: bytes) -> float:
    with wave.open(BytesIO(payload), "rb") as clip:
        frames = clip.getnframes()
        rate = clip.getframerate()
        if rate <= 0:
            raise ValueError("WAV has an invalid sample rate")
        return round(frames / rate, 3)


def clips(selection: str) -> list[dict]:
    items: list[dict] = []
    if selection in {"all", "intro"}:
        opening = load(RUNTIME / "opening.json")
        directory = resolve_directory(opening["clip_directory"])
        for beat in opening["beats"]:
            if beat.get("text_only", False):
                continue
            items.append({
                "asset_id": beat["beat_id"],
                "kind": "sequence_beat",
                "source_id": opening["sequence_id"],
                "clip_id": beat["clip_id"],
                "text": beat["text"],
                "directory": directory,
            })
    if selection in {"all", "reactions"}:
        reactions = load(RUNTIME / "reactions.json")
        directory = resolve_directory(reactions["clip_directory"])
        for reaction in reactions["reactions"]:
            items.append({
                "asset_id": reaction["reaction_id"],
                "kind": "reaction",
                "source_id": reactions["schema"],
                "clip_id": reaction["clip_id"],
                "text": reaction["text"],
                "directory": directory,
            })
    if selection in {"all", "scripted"}:
        scripted = load(RUNTIME / "scripted-lines.json")
        directory = resolve_directory(scripted["clip_directory"])
        for line in scripted["lines"]:
            items.append({
                "asset_id": line["line_id"],
                "kind": "scripted_line",
                "source_id": scripted["schema"],
                "clip_id": line["clip_id"],
                "text": line["text"],
                "directory": directory,
            })
    return items


def read_existing(path: Path) -> dict:
    if not path.exists():
        return {"schema": "caissa/zero-voice-manifest/v1", "entries": []}
    with path.open(encoding="utf-8") as handle:
        manifest = json.load(handle)
    if manifest.get("schema") != "caissa/zero-voice-manifest/v1":
        raise SystemExit(f"{path}: unexpected manifest schema")
    return manifest


def service_metadata(service: str, timeout: float) -> dict:
    try:
        with urllib.request.urlopen(f"{service.rstrip('/')}/health", timeout=timeout) as response:
            payload = json.loads(response.read().decode("utf-8"))
        return {
            "ready": bool(payload.get("ready")),
            "device": payload.get("device"),
            "model": payload.get("model") or MODEL_ID,
        }
    except (urllib.error.URLError, TimeoutError, ValueError) as exc:
        return {"ready": False, "error": str(exc), "model": MODEL_ID}


def synthesize(service: str, text: str, voice: str | None, timeout: float) -> bytes:
    body = json.dumps({"text": text, "voice": voice}).encode("utf-8")
    request = urllib.request.Request(
        f"{service.rstrip('/')}/speak",
        data=body,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(request, timeout=timeout) as response:
        payload = response.read()
    if len(payload) <= 44 or not payload.startswith(b"RIFF"):
        raise ValueError("service returned no usable WAV")
    return payload


def write_atomic(path: Path, payload: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_bytes(payload)
    temporary.replace(path)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--service", default="http://127.0.0.1:8765")
    parser.add_argument("--voice", default=None, help="voice name under services/tts/voices")
    parser.add_argument(
        "--set",
        choices=["all", "intro", "reactions", "scripted"],
        default="all",
    )
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    parser.add_argument("--timeout", type=float, default=180.0)
    parser.add_argument("--force", action="store_true", help="replace existing candidates")
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--json", action="store_true")
    parser.add_argument(
        "--allow-mock", action="store_true",
        help="permit a service that reports mock mode; off by default")
    args = parser.parse_args()

    opening = load(LORE / "opening.json")
    voice = args.voice or opening.get("voice", {}).get("voice")
    metadata = service_metadata(args.service, min(args.timeout, 10.0))
    if not args.dry_run and not metadata.get("ready"):
        print(
            f"TTS service is not ready at {args.service}: "
            f"{metadata.get('error', 'health did not report ready')}",
            file=sys.stderr,
        )
        return 2
    if metadata.get("mock") and not args.allow_mock and not args.dry_run:
        print("refusing a mock TTS service; candidates must be real speech", file=sys.stderr)
        return 2

    existing = read_existing(args.manifest)
    by_id = {entry.get("asset_id"): entry for entry in existing.get("entries", [])}
    selected = clips(args.set)
    selected_ids = {item["asset_id"] for item in selected}
    generated_at = datetime.now(timezone.utc).isoformat(timespec="seconds")
    # A subset run must not discard entries from the other voice sets.
    results: list[dict] = [
        entry
        for entry in existing.get("entries", [])
        if entry.get("asset_id") not in selected_ids
    ]
    failures: list[str] = []

    for item in selected:
        clip_id = item["clip_id"]
        if not CLIP_RE.fullmatch(clip_id):
            failures.append(f"{item['asset_id']}: unsafe clip id '{clip_id}'")
            continue

        approved_path = item["directory"] / "approved" / f"{clip_id}.wav"
        candidate_path = item["directory"] / "candidates" / f"{clip_id}.wav"
        previous = by_id.get(item["asset_id"], {})
        if approved_path.exists() or previous.get("status") == "approved":
            results.append({
                **previous,
                "asset_id": item["asset_id"],
                "kind": item["kind"],
                "source_id": item["source_id"],
                "clip_id": clip_id,
                "path": str(
                    approved_path.relative_to(ROOT)).replace("\\", "/"),
                "status": "approved",
                "approved": True,
                "source_text": previous.get("source_text") or item["text"],
            })
            continue

        entry = {
            "asset_id": item["asset_id"],
            "kind": item["kind"],
            "source_id": item["source_id"],
            "clip_id": clip_id,
            "source_text": item["text"],
            "text_sha256": hashlib.sha256(item["text"].encode("utf-8")).hexdigest(),
            "provider": PROVIDER,
            "model": metadata.get("model") or MODEL_ID,
            "config": VOICE_CONFIG,
            "voice": voice,
            "path": str(candidate_path.relative_to(ROOT)).replace("\\", "/"),
            "status": "candidate",
            "approved": False,
            "generated_at": generated_at,
        }
        if args.dry_run:
            results.append(entry)
            continue

        if candidate_path.exists() and not args.force:
            try:
                entry["duration_seconds"] = wav_duration(candidate_path.read_bytes())
            except (ValueError, wave.Error) as exc:
                failures.append(f"{item['asset_id']}: unreadable existing candidate: {exc}")
                continue
            results.append(entry)
            continue

        try:
            payload = synthesize(args.service, item["text"], voice, args.timeout)
            duration = wav_duration(payload)
            write_atomic(candidate_path, payload)
        except (urllib.error.URLError, TimeoutError, ValueError, wave.Error) as exc:
            failures.append(f"{item['asset_id']}: {exc}")
            continue

        entry["duration_seconds"] = duration
        results.append(entry)

    results.sort(key=lambda entry: (entry.get("kind", ""), entry.get("asset_id", "")))
    manifest = {
        "schema": "caissa/zero-voice-manifest/v1",
        "character": opening.get("character", "zero"),
        "provider": PROVIDER,
        "model": metadata.get("model") or MODEL_ID,
        "config": VOICE_CONFIG,
        "voice": voice,
        "generated_at": generated_at,
        "note": (
            "Candidate clips are unapproved. Human audition is required before "
            "moving a clip to approved/."
        ),
        "entries": results,
    }
    if not args.dry_run:
        write_atomic(
            args.manifest,
            (json.dumps(manifest, ensure_ascii=False, indent=2) + "\n").encode("utf-8"))
        # The game imports WAVs on load; touching the directory is enough for
        # the editor to refresh, and exported builds include *.wav via the
        # existing export filter.
    if args.json:
        print(json.dumps({
            "manifest": str(args.manifest.relative_to(ROOT)).replace("\\", "/"),
            "generated": len([entry for entry in results if entry.get("status") == "candidate"]),
            "approved": len([entry for entry in results if entry.get("status") == "approved"]),
            "failures": failures,
        }, indent=2))
    else:
        for entry in results:
            print(
                f"{entry['status']:9} {entry['asset_id']:24} "
                f"{entry.get('duration_seconds', '?'):>7}s {entry['clip_id']}")
        for failure in failures:
            print(f"error: {failure}", file=sys.stderr)
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
