"""Focused tests for the Zero lore fact-ledger validator.

The committed ledger must stay valid while empty. Synthetic facts live only in
memory: these tests prove the validator rejects bad ids, phases, source
references and disclosure order without adding lore to the archive.
"""

from __future__ import annotations

import copy
import json
from pathlib import Path

import pytest

from scripts import validate_zero_lore

ROOT = Path(__file__).resolve().parents[1]
LEDGER = ROOT / "lore" / "zero" / "facts.json"


def _ledger() -> dict:
    return json.loads(LEDGER.read_text(encoding="utf-8"))


def _ledger_with_fact(**overrides: object) -> dict:
    ledger = _ledger()
    ledger["revision"] = 1
    ledger["status"] = "active"
    ledger["source"]["title"] = "Test story"
    ledger["source"]["received_at"] = "2026-11-26"
    fact = {
        "fact_id": "fact-001",
        "text": "A synthetic fact used only by this test.",
        "status": "draft",
        "zero_knows_from": "contact",
        "player_may_hear_from": "coaching",
        "reveal_milestone": None,
        "source_refs": ["lore/zero/story.md#story"],
        "notes": "",
    }
    fact.update(overrides)
    ledger["facts"] = [fact]
    return ledger


def _errors(ledger: dict) -> list[str]:
    return validate_zero_lore.validate_ledger(ledger, project_root=ROOT)


def test_current_ledger_is_valid_and_populated() -> None:
    ledger = _ledger()

    assert ledger["facts"]
    assert _errors(ledger) == []


def test_a_well_formed_fact_passes() -> None:
    assert _errors(_ledger_with_fact()) == []


def test_canon_header_is_required_and_player_safe() -> None:
    missing = _ledger()
    del missing["canon"]
    assert any("canon must be an object" in error for error in _errors(missing))

    blank = _ledger()
    blank["canon"]["identity"] = ""
    assert any("canon.identity" in error for error in _errors(blank))


@pytest.mark.parametrize(
    ("overrides", "fragment"),
    [
        ({"fact_id": "Fact One"}, "fact_id"),
        ({"zero_knows_from": "epilogue"}, "zero_knows_from"),
        (
            {"zero_knows_from": "coaching", "player_may_hear_from": "contact"},
            "cannot precede",
        ),
        ({"source_refs": []}, "source_refs"),
        (
            {"source_refs": ["lore/zero/missing.md"]},
            "missing file",
        ),
        (
            {"source_refs": ["lore/zero/story.md#no-such-heading"]},
            "unknown heading",
        ),
        (
            {"zero_knows_from": None, "player_may_hear_from": "contact"},
            "Zero never knows",
        ),
    ],
)
def test_bad_fact_fields_are_rejected(
    overrides: dict[str, object], fragment: str
) -> None:
    errors = _errors(_ledger_with_fact(**overrides))

    assert any(fragment in error for error in errors), errors


def test_a_milestone_requires_a_canon_fact_with_a_player_gate() -> None:
    draft = _errors(
        _ledger_with_fact(status="draft", reveal_milestone="first-lesson")
    )
    no_gate = _errors(
        _ledger_with_fact(
            status="canon",
            player_may_hear_from=None,
            reveal_milestone="first-lesson",
        )
    )

    assert any("requires status 'canon'" in error for error in draft), draft
    assert any("requires a player gate" in error for error in no_gate), no_gate


def test_duplicate_fact_ids_are_rejected() -> None:
    ledger = _ledger_with_fact()
    ledger["facts"].append(copy.deepcopy(ledger["facts"][0]))

    errors = _errors(ledger)

    assert any("duplicates 'fact-001'" in error for error in errors), errors


def test_phase_order_is_the_training_iteration() -> None:
    assert _ledger()["phase_order"] == [
        "contact",
        "baseline",
        "coaching",
        "pressure",
        "final_assessment",
    ]


def test_phase_order_is_fixed() -> None:
    ledger = _ledger()
    ledger["phase_order"] = ["contact", "final_assessment"]

    errors = _errors(ledger)

    assert any("phase_order" in error for error in errors), errors


def test_awaiting_story_ledger_cannot_hold_facts() -> None:
    ledger = _ledger_with_fact()
    ledger["status"] = "awaiting_story"

    errors = _errors(ledger)

    assert any("awaiting_story" in error for error in errors), errors
