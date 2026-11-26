"""Focused tests for the Zero gameplay memory-log validator.

The committed log must stay empty. Synthetic entries exist only in memory so the
validator can prove its rules for ids, evidence, confidence, retention/supersedes
and disclosure without creating a gameplay memory.
"""

from __future__ import annotations

import copy
import json
from pathlib import Path

import pytest

from scripts import validate_zero_memories

ROOT = Path(__file__).resolve().parents[1]
LOG = ROOT / "lore" / "zero" / "memories" / "memory-log.json"


def _log() -> dict:
    return json.loads(LOG.read_text(encoding="utf-8"))


def _entry(**overrides: object) -> dict:
    entry = {
        "memory_id": "memory-0001",
        "recorded_at": "2026-11-26T12:00:00Z",
        "game_id": "game-001",
        "narrative_phase": "contact",
        "kind": "match",
        "summary": "A synthetic memory used only by this test.",
        "evidence_ids": ["ui-004"],
        "position_version": 3,
        "confidence": "observed",
        "retention": "keep",
        "player_may_hear": False,
        "source": "game-owned telemetry",
        "supersedes": [],
        "notes": "",
    }
    entry.update(overrides)
    return entry


def _log_with_entries(entries: list[dict]) -> dict:
    log = _log()
    log["status"] = "active"
    log["revision"] = len(entries)
    log["entries"] = entries
    return log


def _errors(log: dict) -> list[str]:
    return validate_zero_memories.validate_log(log)


def test_current_log_is_empty_and_valid() -> None:
    log = _log()

    assert log["status"] == "empty"
    assert log["entries"] == []
    assert log["revision"] == 0
    assert _errors(log) == []


def test_a_well_formed_memory_passes() -> None:
    assert _errors(_log_with_entries([_entry()])) == []


@pytest.mark.parametrize(
    ("overrides", "fragment"),
    [
        ({"memory_id": "memory-1"}, "memory_id must look like"),
        ({"recorded_at": "2026-11-26T12:00:00"}, "recorded_at"),
        ({"recorded_at": "2026-02-30T12:00:00Z"}, "recorded_at"),
        ({"game_id": "Game One"}, "game_id must be a stable id"),
        ({"narrative_phase": "epilogue"}, "narrative_phase"),
        ({"kind": "dream"}, "kind is not a known"),
        ({"summary": ""}, "summary must be a non-empty"),
        ({"evidence_ids": ["UI 4"]}, "evidence_ids[0] must be a stable id"),
        (
            {"evidence_ids": ["ui-004", "ui-004"]},
            "evidence_ids[1] duplicates",
        ),
        ({"position_version": -1}, "position_version"),
        ({"confidence": "certain"}, "confidence must be"),
        ({"retention": "forever"}, "retention must be"),
        ({"player_may_hear": "no"}, "player_may_hear must be a boolean"),
        ({"notes": 3}, "notes must be a string"),
    ],
)
def test_bad_memory_fields_are_rejected(
    overrides: dict[str, object], fragment: str
) -> None:
    errors = _errors(_log_with_entries([_entry(**overrides)]))

    assert any(fragment in error for error in errors), errors


def test_missing_disclosure_field_is_rejected() -> None:
    entry = _entry()
    del entry["player_may_hear"]

    errors = _errors(_log_with_entries([entry]))

    assert any("player_may_hear is required" in error for error in errors), errors


def test_memory_ids_must_be_unique_and_increase() -> None:
    first = _entry()
    second = _entry(memory_id="memory-0002")
    assert _errors(_log_with_entries([first, second])) == []

    duplicate = _errors(_log_with_entries([first, copy.deepcopy(first)]))
    assert any("duplicates 'memory-0001'" in error for error in duplicate), duplicate

    reversed_order = _errors(_log_with_entries([second, first]))
    assert any("must increase" in error for error in reversed_order), reversed_order


def test_compression_must_cite_an_earlier_memory() -> None:
    original = _entry()
    compressed = _entry(
        memory_id="memory-0002",
        retention="compress",
        supersedes=["memory-0001"],
    )

    assert _errors(_log_with_entries([original, compressed])) == []


def test_supersedes_must_reference_an_earlier_memory() -> None:
    forward = _entry(retention="compress", supersedes=["memory-0002"])

    errors = _errors(_log_with_entries([forward]))

    assert any("must reference an earlier memory" in error for error in errors), errors


def test_compression_requires_supersedes() -> None:
    errors = _errors(_log_with_entries([_entry(retention="compress")]))

    assert any("supersedes must not be empty" in error for error in errors), errors


@pytest.mark.parametrize("retention", ["keep", "discard"])
def test_non_compression_cannot_supersede(retention: str) -> None:
    original = _entry()
    replacement = _entry(
        memory_id="memory-0002",
        retention=retention,
        supersedes=["memory-0001"],
    )

    errors = _errors(_log_with_entries([original, replacement]))

    assert any("supersedes must be empty unless" in error for error in errors), errors


def test_compression_cannot_supersede_a_discarded_memory() -> None:
    discarded = _entry(retention="discard")
    compressed = _entry(
        memory_id="memory-0002",
        retention="compress",
        supersedes=["memory-0001"],
    )

    errors = _errors(_log_with_entries([discarded, compressed]))

    assert any(
        "cannot supersede a discarded memory" in error for error in errors
    ), errors


def test_memory_cannot_supersede_itself() -> None:
    errors = _errors(
        _log_with_entries(
            [
                _entry(
                    retention="compress",
                    supersedes=["memory-0001"],
                )
            ]
        )
    )

    assert any("cannot supersede itself" in error for error in errors), errors


def test_compression_may_chain_through_an_earlier_compression() -> None:
    first = _entry()
    second = _entry(
        memory_id="memory-0002",
        retention="compress",
        supersedes=["memory-0001"],
    )
    third = _entry(
        memory_id="memory-0003",
        retention="compress",
        supersedes=["memory-0002"],
    )

    assert _errors(_log_with_entries([first, second, third])) == []


def test_supersedes_cannot_repeat_an_earlier_memory() -> None:
    original = _entry()
    compressed = _entry(
        memory_id="memory-0002",
        retention="compress",
        supersedes=["memory-0001", "memory-0001"],
    )

    errors = _errors(_log_with_entries([original, compressed]))

    assert any(
        "supersedes[1] duplicates 'memory-0001'" in error for error in errors
    ), errors


def test_compression_may_supersede_multiple_earlier_memories() -> None:
    first = _entry()
    second = _entry(memory_id="memory-0002")
    compressed = _entry(
        memory_id="memory-0003",
        retention="compress",
        supersedes=["memory-0001", "memory-0002"],
    )

    assert _errors(_log_with_entries([first, second, compressed])) == []


def test_a_discarded_memory_is_valid_when_silent_and_unsuperseded() -> None:
    assert _errors(_log_with_entries([_entry(retention="discard")])) == []


def test_discarded_memory_cannot_be_audible() -> None:
    errors = _errors(
        _log_with_entries(
            [_entry(retention="discard", player_may_hear=True)]
        )
    )

    assert any("retention is 'discard'" in error for error in errors), errors


def test_a_compressed_memory_may_be_player_audible() -> None:
    original = _entry()
    compressed = _entry(
        memory_id="memory-0002",
        retention="compress",
        supersedes=["memory-0001"],
        player_may_hear=True,
    )

    assert _errors(_log_with_entries([original, compressed])) == []


def test_empty_evidence_is_limited_to_commitments_and_uncertainty() -> None:
    match = _errors(_log_with_entries([_entry(evidence_ids=[])]))
    assert any("evidence_ids may be empty only" in error for error in match), match

    promise = _log_with_entries([_entry(kind="promise", evidence_ids=[])])
    assert _errors(promise) == []

    uncertain = _log_with_entries(
        [_entry(kind="anomaly", confidence="uncertain", evidence_ids=[])]
    )
    assert _errors(uncertain) == []

    compressed = _errors(
        _log_with_entries(
            [
                _entry(),
                _entry(
                    memory_id="memory-0002",
                    retention="compress",
                    evidence_ids=[],
                    supersedes=["memory-0001"],
                ),
            ]
        )
    )
    assert any(
        "evidence_ids may be empty only" in error for error in compressed
    ), compressed


def test_disclosure_is_independent_of_confidence() -> None:
    entry = _entry(confidence="uncertain", player_may_hear=True, evidence_ids=[])

    assert _errors(_log_with_entries([entry])) == []


@pytest.mark.parametrize(
    "source",
    ["the model", "The Language Model", "LLM", "the assistant", "AI"],
)
def test_model_sources_are_rejected(source: str) -> None:
    errors = _errors(_log_with_entries([_entry(source=source)]))

    assert any("game-owned producer" in error for error in errors), errors


def test_status_and_revision_must_match_entries() -> None:
    active_without_entries = _log()
    active_without_entries["status"] = "active"
    active_without_entries["revision"] = 1
    active_without_entries["entries"] = []
    errors = _errors(active_without_entries)
    assert any("at least one memory" in error for error in errors), errors

    empty_with_entry = _log()
    empty_with_entry["entries"] = [_entry()]
    errors = _errors(empty_with_entry)
    assert any("entries must be empty" in error for error in errors), errors

    active_at_zero = _log_with_entries([_entry()])
    active_at_zero["revision"] = 0
    errors = _errors(active_at_zero)
    assert any("revision must be at least 1" in error for error in errors), errors

    empty_at_one = _log()
    empty_at_one["revision"] = 1
    errors = _errors(empty_at_one)
    assert any("revision must be 0" in error for error in errors), errors
