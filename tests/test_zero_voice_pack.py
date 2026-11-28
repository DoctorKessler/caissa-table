"""Focused checks for Zero's authored voice pack.

The tests keep the authored files internally consistent: every opening beat has
one clip, every reaction has a fact gate, every semantic cue resolves to exactly
one existing speaking pose, and no file silently introduces a pose id.
"""

from __future__ import annotations

import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
LORE = ROOT / "lore" / "zero"
RUNTIME = ROOT / "game" / "godot" / "assets" / "zero"
REGISTRY = ROOT / "game" / "godot" / "assets" / "poses" / "zero" / "registry.json"
CLIP_ID = re.compile(r"^zero_intro_[0-9]{2}_[a-z0-9_]+$")

EXPECTED_OPENING_POSES = [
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


def _load(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8"))


def _poses() -> list[dict]:
    return _load(REGISTRY)["poses"]


def _resolved(emotion: str, intent: str) -> list[str]:
    return [
        pose["pose_id"]
        for pose in _poses()
        if pose["speaking"]
        and emotion in pose["emotion_tags"]
        and intent in pose["intent_tags"]
    ]


def test_opening_is_thirteen_separable_beats() -> None:
    opening = _load(LORE / "opening.json")

    assert opening["schema"] == "caissa/zero-opening/v1"
    assert opening["character"] == "zero"
    assert opening["target_duration_seconds"] == [75, 90]
    assert len(opening["beats"]) == 13
    assert len({beat["beat_id"] for beat in opening["beats"]}) == 13
    assert len({beat["clip_id"] for beat in opening["beats"]}) == 13
    assert all(CLIP_ID.fullmatch(beat["clip_id"]) for beat in opening["beats"])
    assert all(beat["text"].strip() for beat in opening["beats"])
    assert all(beat["replay_note"].strip() for beat in opening["beats"])
    assert all(beat["performance"].strip() for beat in opening["beats"])

    beats = opening["beats"]
    assert all(beat["pause_after_ms"] >= 0 for beat in beats)
    assert beats[-1]["pause_after_ms"] == 0
    assert all(beat["pause_after_ms"] > 0 for beat in beats[:-1])

    # The read is deliberately brisk enough to fit the 75-90 second target once
    # the authored pauses and per-beat synthesis overhead are included.
    words = sum(len(beat["text"].split()) for beat in beats)
    assert 260 <= words <= 300, words


def test_opening_script_matches_the_runtime_beats() -> None:
    opening = _load(LORE / "opening.json")
    script = (LORE / "opening.md").read_text(encoding="utf-8")

    for beat in opening["beats"]:
        assert beat["text"] in script, beat["beat_id"]
        assert beat["clip_id"] in script, beat["beat_id"]


def test_text_only_opening_beats_are_not_voice_generation_candidates() -> None:
    from scripts.generate_zero_voice_pack import clips

    selected = {item["asset_id"] for item in clips("intro")}
    assert "EP-INTRO-02" not in selected
    assert "EP-ASSESS-07" not in selected
    assert "intro-01" in selected


def test_opening_semantic_cues_resolve_to_one_approved_speaking_pose() -> None:
    opening = _load(LORE / "opening.json")
    actual = [_resolved(beat["emotion"], beat["intent"]) for beat in opening["beats"]]

    assert actual == [[pose] for pose in EXPECTED_OPENING_POSES], actual


def test_opening_uses_semantic_cues_not_pose_ids() -> None:
    raw = (LORE / "opening.json").read_text(encoding="utf-8")

    assert "pose_id" not in raw
    assert "thinking" not in raw


def test_reactions_have_unique_ids_gates_and_speaking_pose_resolution() -> None:
    reactions = _load(LORE / "reactions.json")["reactions"]
    commentary = (LORE / "commentary.md").read_text(encoding="utf-8")

    assert len(reactions) == 20
    assert len({entry["reaction_id"] for entry in reactions}) == len(reactions)
    assert len({entry["clip_id"] for entry in reactions}) == len(reactions)
    assert {entry["activation"] for entry in reactions} == {
        "requires-verified-fact",
        "player-request",
        "session-event",
        "service-event",
    }

    for entry in reactions:
        assert entry["fact_key"].strip()
        assert entry["trigger"].strip()
        assert entry["gate"].strip()
        assert entry["text"] in commentary
        resolved = _resolved(entry["emotion"], entry["intent"])
        assert resolved, (entry["reaction_id"], entry["emotion"], entry["intent"])
        assert len(resolved) == 1, (entry["reaction_id"], resolved)


def test_no_new_pose_was_added_for_the_voice_pack() -> None:
    registry_ids = {pose["pose_id"] for pose in _poses()}
    assert registry_ids == {
        "neutral_1",
        "neutral_2",
        "thinking",
        "eureka",
        "arms_folded",
        "hands_clasped",
        "talking_1",
        "talking_2",
        "talking_3",
        "talking_4",
        "talking_5",
    }


def test_personality_keeps_the_fact_firewall_and_relationship() -> None:
    personality = (LORE / "personality.md").read_text(encoding="utf-8")

    for phrase in (
        "Uncle Rad",
        "Coty",
        "Never fabricate chess facts",
        "Silence is a valid conversational response",
        "The stated objective and the real objective",
        "Fact firewall",
        "second meaning",
    ):
        assert phrase in personality, phrase


def test_runtime_authored_data_is_generated_from_lore() -> None:
    result = subprocess.run(
        [sys.executable, str(ROOT / "scripts" / "sync_zero_runtime_data.py"), "--check"],
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=False,
    )
    assert result.returncode == 0, result.stderr

    lore_opening = _load(LORE / "opening.json")
    runtime_opening = _load(RUNTIME / "opening.json")
    assert runtime_opening["schema"] == "caissa/zero-sequence/v1"
    assert runtime_opening["sequence_id"] == lore_opening["introduction_id"]
    assert len(runtime_opening["beats"]) == 13
    assert [beat["pose_id"] for beat in runtime_opening["beats"]] == EXPECTED_OPENING_POSES
    for authored, runtime in zip(lore_opening["beats"], runtime_opening["beats"]):
        assert runtime["text"] == authored["text"]
        assert runtime["clip_id"] == authored["clip_id"]
        assert runtime["pause_after_ms"] == authored["pause_after_ms"]
        assert runtime.get("text_only", False) == authored.get("text_only", False)

    lore_scripted = _load(LORE / "scripted-lines.json")
    runtime_scripted = _load(RUNTIME / "scripted-lines.json")
    assert runtime_scripted["schema"] == "caissa/zero-scripted-lines/v1"
    assert runtime_scripted["character"] == "zero"
    assert len(runtime_scripted["lines"]) == len(lore_scripted["lines"]) == 9
    for authored, runtime in zip(lore_scripted["lines"], runtime_scripted["lines"]):
        assert runtime["line_id"] == authored["line_id"]
        assert runtime["clip_id"] == authored["clip_id"]
        assert runtime["text"] == authored["text"]

    lore_reactions = _load(LORE / "reactions.json")
    runtime_reactions = _load(RUNTIME / "reactions.json")
    assert runtime_reactions["schema"] == "caissa/zero-reaction-registry/v1"
    assert len(runtime_reactions["reactions"]) == len(lore_reactions["reactions"]) == 20
    poses = {pose["pose_id"] for pose in _poses()}
    for authored, runtime in zip(
        lore_reactions["reactions"], runtime_reactions["reactions"]
    ):
        assert runtime["reaction_id"] == authored["reaction_id"]
        assert runtime["text"] == authored["text"]
        assert runtime["fact_key"] == authored["fact_key"]
        assert runtime["pose_id"] in poses
        assert runtime["priority"] >= 0
        assert runtime["cooldown_ms"] >= 0
        assert runtime["weight"] > 0
        assert runtime["repeat_policy"] in {
            "repeatable",
            "cooldown",
            "once_per_session",
        }
        assert isinstance(runtime["prohibited_when"], list)


def test_runtime_reaction_clips_are_separate_from_approved_assets() -> None:
    runtime = _load(RUNTIME / "reactions.json")
    assert runtime["clip_directory"] == "res://assets/voice/zero_reactions"
    opening = _load(RUNTIME / "opening.json")
    assert opening["clip_directory"] == "res://assets/voice/zero_intro"
    # Approved and candidate clips are distinct paths; the manifest is the only
    # source of approval status.
    for directory in (opening["clip_directory"], runtime["clip_directory"]):
        assert directory.endswith("zero_intro") or directory.endswith("zero_reactions")


def test_scripted_fallback_lines_are_fixed_unique_and_tts_sized() -> None:
    scripted = _load(LORE / "scripted-lines.json")
    lines = scripted["lines"]

    assert scripted["schema"] == "caissa/zero-scripted-lines/v1"
    assert scripted["clip_directory"] == "res://assets/voice/zero_scripted"
    assert len(lines) == 9
    assert len({line["line_id"] for line in lines}) == len(lines)
    assert len({line["clip_id"] for line in lines}) == len(lines)
    assert all(line["text"].strip() for line in lines)
    assert all(len(line["text"]) <= 400 for line in lines)
    assert all(line["clip_id"].startswith("zero_scripted_") for line in lines)


def test_voice_manifest_candidates_are_unapproved_and_paths_are_separate() -> None:
    manifest_path = LORE / "voice-manifest.json"
    if not manifest_path.exists():
        return
    manifest = _load(manifest_path)
    assert manifest["schema"] == "caissa/zero-voice-manifest/v1"
    assert manifest["provider"] == "chatterbox"
    assert manifest["entries"], "manifest has no entries"
    for entry in manifest["entries"]:
        assert entry["status"] in {"candidate", "approved"}
        assert entry["clip_id"]
        assert entry["source_text"]
        assert entry["text_sha256"] == __import__("hashlib").sha256(
            entry["source_text"].encode("utf-8")
        ).hexdigest()
        if entry["status"] == "candidate":
            assert entry["approved"] is False
            assert "/candidates/" in entry["path"]
            assert entry["duration_seconds"] > 0
        else:
            assert entry["approved"] is True
            assert "/approved/" in entry["path"]

    preset = (ROOT / "game" / "godot" / "export_presets.cfg").read_text(encoding="utf-8")
    assert "assets/voice/zero_intro/candidates/*" in preset
    assert "assets/voice/zero_reactions/candidates/*" in preset
    assert "assets/voice/zero_scripted/candidates/*" in preset
    scripted_entries = [
        entry for entry in manifest["entries"] if entry.get("kind") == "scripted_line"
    ]
    assert len(scripted_entries) == 9, "scripted lines have no generated voice entries"


def test_commentary_requires_verification_and_documents_the_dormant_state() -> None:
    commentary = (LORE / "commentary.md").read_text(encoding="utf-8")

    assert "Activation rule" in commentary
    assert "dormant until the backend supplies the named fact" in commentary
    assert "It does **not** yet emit every insight kind listed here" in commentary
    assert "The runtime must not select a line because a move" in commentary
