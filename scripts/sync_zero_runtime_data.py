"""Build the runtime authored-dialogue data from the authored lore sources.

The lore files remain the authoring source. This script adds only the fields the
runtime needs (resolved pose id, priority, cooldown, weight, repeat and
prohibition rules) and writes deterministic JSON under the Godot project so an
export includes it. It never rewrites dialogue text. Fixed scripted fallback
lines are copied so the game can match them to pre-generated voice clips.

    ./.venv/Scripts/python.exe scripts/sync_zero_runtime_data.py
    ./.venv/Scripts/python.exe scripts/sync_zero_runtime_data.py --check
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
LORE = ROOT / "lore" / "zero"
RUNTIME = ROOT / "game" / "godot" / "assets" / "zero"
POSE_REGISTRY = ROOT / "game" / "godot" / "assets" / "poses" / "zero" / "registry.json"

INTRO_POSES = [
    "eureka",
    "talking_2",
    "talking_5",
    "talking_2",
    "talking_1",
    "talking_1",
    "talking_5",
    "talking_1",
    "arms_folded",
    "hands_clasped",
    "neutral_1",
    "talking_2",
    "talking_2",
]

# reaction_id: (pose_id, priority, cooldown_ms, weight, repeat_policy,
#               max_per_session, require_current_revision, prohibited_when)
REACTIONS = {
    "excellent_move": (
        "eureka", 60, 25_000, 1.0, "cooldown", 0, True, ["game.over"]),
    "good_move": (
        "talking_2", 40, 45_000, 1.0, "cooldown", 0, True, ["game.over"]),
    "unusual_move": (
        "talking_5", 45, 60_000, 0.9, "cooldown", 0, True, ["game.over"]),
    "inaccuracy": (
        "arms_folded", 50, 30_000, 1.0, "cooldown", 0, True, ["game.over"]),
    "major_blunder": (
        "hands_clasped", 65, 30_000, 1.0, "cooldown", 0, True, ["game.over"]),
    "repeated_mistake": (
        "arms_folded", 70, 120_000, 0.8, "cooldown", 2, True, ["game.over"]),
    "particularly_poor_move": (
        "talking_5", 55, 60_000, 0.9, "cooldown", 0, True, ["game.over"]),
    "evaluation_request": (
        "talking_1", 30, 0, 1.0, "cooldown", 0, False, ["analysis.stale"]),
    "hint_request": (
        "talking_2", 30, 0, 1.0, "cooldown", 0, False, []),
    "unexpected_question": (
        "eureka", 35, 0, 1.0, "cooldown", 1, False, []),
    "challenge": (
        "talking_3", 35, 0, 1.0, "cooldown", 0, False, []),
    "correction": (
        "neutral_1", 80, 0, 1.0, "cooldown", 0, False, []),
    "insufficient_analysis": (
        "neutral_1", 76, 15_000, 1.0, "cooldown", 0, True, []),
    "player_hesitates": (
        "talking_5", 20, 180_000, 0.7, "cooldown", 0, True,
        ["game.over", "player.moved"]),
    "player_improves": (
        "eureka", 75, 300_000, 0.8, "cooldown", 0, False, []),
    "player_catches_trap": (
        "eureka", 72, 60_000, 0.9, "cooldown", 0, True, ["game.over"]),
    "player_sets_trap": (
        "talking_5", 72, 60_000, 0.9, "cooldown", 0, True, ["game.over"]),
    "new_game": (
        "talking_1", 10, 0, 1.0, "once_per_session", 1, False, ["game.over"]),
    "processing_failure": (
        "arms_folded", 85, 30_000, 1.0, "cooldown", 0, False, []),
    "player_returns": (
        "talking_2", 15, 0, 1.0, "once_per_session", 1, False, []),
}


def load(path: Path) -> dict:
    with path.open(encoding="utf-8") as handle:
        return json.load(handle)


def pose_tags() -> tuple[set[str], set[str], set[str]]:
    registry = load(POSE_REGISTRY)
    poses = {pose["pose_id"] for pose in registry["poses"]}
    emotions = {tag for pose in registry["poses"] for tag in pose["emotion_tags"]}
    intents = {tag for pose in registry["poses"] for tag in pose["intent_tags"]}
    return poses, emotions, intents


def build_sequence() -> dict:
    source = load(LORE / "opening.json")
    beats = source["beats"]
    if len(beats) != len(INTRO_POSES):
        raise SystemExit(
            f"opening has {len(beats)} beats; {len(INTRO_POSES)} pose mappings are defined")
    sequence = {
        "schema": "caissa/zero-sequence/v1",
        "sequence_id": source["introduction_id"],
        "character": source["character"],
        "revision": source["revision"],
        "clip_directory": source["voice"]["clip_directory"],
        "beats": [
            {
                "beat_id": beat["beat_id"],
                "clip_id": beat["clip_id"],
                "text": beat["text"],
                "emotion": beat["emotion"],
                "intent": beat["intent"],
                "pose_id": pose_id,
                "pause_after_ms": beat["pause_after_ms"],
                **({"text_only": True} if beat.get("text_only", False) else {}),
            }
            for beat, pose_id in zip(beats, INTRO_POSES)
        ],
    }
    return sequence


def build_scripted_lines() -> dict:
    source = load(LORE / "scripted-lines.json")
    return {
        "schema": source["schema"],
        "character": source["character"],
        "revision": source["revision"],
        "clip_directory": source["clip_directory"],
        "note": source["note"],
        "lines": [
            {
                "line_id": line["line_id"],
                "clip_id": line["clip_id"],
                "text": line["text"],
            }
            for line in source["lines"]
        ],
    }


def build_reactions() -> dict:
    source = load(LORE / "reactions.json")
    reactions = []
    for reaction in source["reactions"]:
        reaction_id = reaction["reaction_id"]
        if reaction_id not in REACTIONS:
            raise SystemExit(f"no runtime mapping for reaction '{reaction_id}'")
        (pose_id, priority, cooldown_ms, weight, repeat_policy,
         max_per_session, require_current_revision, prohibited_when) = REACTIONS[reaction_id]
        reactions.append({
            "reaction_id": reaction_id,
            "trigger": reaction["trigger"],
            "fact_key": reaction["fact_key"],
            "activation": reaction["activation"],
            "text": reaction["text"],
            "emotion": reaction["emotion"],
            "intent": reaction["intent"],
            "pose_id": pose_id,
            "clip_id": reaction["clip_id"],
            "priority": priority,
            "cooldown_ms": cooldown_ms,
            "weight": weight,
            "repeat_policy": repeat_policy,
            "max_per_session": max_per_session,
            "prohibited_when": prohibited_when,
            "require_current_revision": require_current_revision,
        })
    return {
        "schema": "caissa/zero-reaction-registry/v1",
        "character": source["character"],
        "revision": source["revision"],
        "clip_directory": "res://assets/voice/zero_reactions",
        "reactions": reactions,
    }


def validate(sequence: dict, reactions: dict, scripted: dict) -> list[str]:
    poses, emotions, intents = pose_tags()
    errors: list[str] = []
    for beat in sequence["beats"]:
        if beat["pose_id"] not in poses:
            errors.append(f"{beat['beat_id']}: unknown pose {beat['pose_id']}")
        if beat["emotion"] not in emotions:
            errors.append(f"{beat['beat_id']}: unknown emotion {beat['emotion']}")
        if beat["intent"] not in intents:
            errors.append(f"{beat['beat_id']}: unknown intent {beat['intent']}")
        if not beat["text"].strip():
            errors.append(f"{beat['beat_id']}: empty text")
    ids = [beat["beat_id"] for beat in sequence["beats"]]
    clips = [beat["clip_id"] for beat in sequence["beats"]]
    if len(set(ids)) != len(ids):
        errors.append("duplicate beat ids")
    if len(set(clips)) != len(clips):
        errors.append("duplicate clip ids")
    for reaction in reactions["reactions"]:
        if reaction["pose_id"] not in poses:
            errors.append(
                f"{reaction['reaction_id']}: unknown pose {reaction['pose_id']}")
        if reaction["emotion"] not in emotions:
            errors.append(
                f"{reaction['reaction_id']}: unknown emotion {reaction['emotion']}")
        if reaction["intent"] not in intents:
            errors.append(
                f"{reaction['reaction_id']}: unknown intent {reaction['intent']}")
        if not reaction["text"].strip():
            errors.append(f"{reaction['reaction_id']}: empty text")

    line_ids = [line["line_id"] for line in scripted["lines"]]
    clip_ids = [line["clip_id"] for line in scripted["lines"]]
    if not line_ids:
        errors.append("scripted lines are empty")
    if len(set(line_ids)) != len(line_ids):
        errors.append("scripted line_id values are not unique")
    if len(set(clip_ids)) != len(clip_ids):
        errors.append("scripted clip_id values are not unique")
    for line in scripted["lines"]:
        if not line["text"].strip():
            errors.append(f"{line['line_id']}: empty text")
        if len(line["text"]) > 400:
            errors.append(f"{line['line_id']}: text exceeds the 400-character TTS limit")
    if not scripted["clip_directory"].startswith("res://assets/voice/zero_scripted"):
        errors.append("scripted clip_directory must stay under assets/voice/zero_scripted")
    return errors


def serialise(value: dict) -> str:
    return json.dumps(value, ensure_ascii=False, indent=2) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--check", action="store_true",
        help="verify the runtime files are current without writing")
    args = parser.parse_args()

    sequence = build_sequence()
    reactions = build_reactions()
    scripted = build_scripted_lines()
    errors = validate(sequence, reactions, scripted)
    if errors:
        for error in errors:
            print(f"error: {error}", file=sys.stderr)
        return 1

    RUNTIME.mkdir(parents=True, exist_ok=True)
    outputs = {
        RUNTIME / "opening.json": serialise(sequence),
        RUNTIME / "reactions.json": serialise(reactions),
        RUNTIME / "scripted-lines.json": serialise(scripted),
    }
    if args.check:
        stale = [
            str(path.relative_to(ROOT))
            for path, text in outputs.items()
            if not path.exists() or path.read_text(encoding="utf-8") != text
        ]
        if stale:
            print("stale runtime authored data: " + ", ".join(stale), file=sys.stderr)
            return 1
        print("runtime authored data is current")
        return 0

    for path, text in outputs.items():
        path.write_text(text, encoding="utf-8", newline="\n")
        print(f"wrote {path.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
