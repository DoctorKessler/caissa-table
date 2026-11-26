"""Validate ``lore/zero/facts.json`` before its facts can become runtime canon.

The validator checks archival integrity, not lore truth: schema and revision,
stable fact ids, known narrative phases, resolvable source references, and the
rule that a fact cannot become audible to the player before Zero knows it. It
does not decide whether a fact is supported by the story; that remains an author
review.

Inputs
    --ledger PATH  ledger to validate, default ``lore/zero/facts.json``
    --json         emit one machine-readable result instead of human lines

Outputs
    Human-readable errors on stderr, or one JSON object on stdout. Exit 0 only
    when the ledger parses and every check passes; exit 1 for a missing or
    malformed file and for every contract violation.

Failure modes
    Missing file, invalid JSON, a non-object ledger, an unknown schema or
    phase order, an invalid date, a malformed or duplicate fact id, an unknown
    phase, a source reference that escapes ``lore/zero`` or points at a missing
    file/heading, and a player disclosure phase earlier than Zero's knowledge
    phase.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from datetime import date
from pathlib import Path, PurePosixPath
from typing import Sequence

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_LEDGER = ROOT / "lore" / "zero" / "facts.json"
ARCHIVE_DIR = ROOT / "lore" / "zero"

SCHEMA = "caissa/zero-lore/v1"
PHASES = (
    "contact",
    "baseline",
    "coaching",
    "pressure",
    "final_assessment",
)
LEDGER_STATUSES = frozenset({"awaiting_story", "active"})
FACT_STATUSES = frozenset({"draft", "canon", "retired"})

STABLE_ID = re.compile(r"^[a-z0-9][a-z0-9_-]{0,63}$")
SOURCE_REF = re.compile(
    r"^(?P<path>[A-Za-z0-9][A-Za-z0-9._/-]*\.md)"
    r"(?:#(?P<anchor>[a-z0-9][a-z0-9-]{0,99}))?$"
)
HEADING = re.compile(r"^ {0,3}#{1,6}[ \t]+(.+?)[ \t]*#*[ \t]*$")
DATE_TEXT = re.compile(r"^\d{4}-\d{2}-\d{2}$")


def _is_nonempty_string(value: object) -> bool:
    return isinstance(value, str) and bool(value.strip())


def _is_date(value: object) -> bool:
    if not isinstance(value, str) or not DATE_TEXT.fullmatch(value):
        return False
    try:
        date.fromisoformat(value)
    except ValueError:
        return False
    return True


def _slug(text: str) -> str:
    """Approximate a GitHub-style heading anchor for reference checking."""
    text = text.replace("`", "").strip().lower()
    text = re.sub(r"[^\w\s-]", "", text, flags=re.UNICODE)
    text = re.sub(r"\s+", "-", text)
    return text.strip("-")


def _heading_anchors(path: Path) -> set[str]:
    """Return the anchors of Markdown headings outside fenced code blocks."""
    anchors: set[str] = set()
    fence: str | None = None
    for line in path.read_text(encoding="utf-8").splitlines():
        stripped = line.lstrip()
        marker = stripped[:3]
        if marker in {"```", "~~~"}:
            if fence is None:
                fence = marker
            elif fence == marker:
                fence = None
            continue
        if fence is not None:
            continue
        match = HEADING.match(line)
        if match:
            anchor = _slug(match.group(1))
            if anchor:
                anchors.add(anchor)
    return anchors


def _reference_problem(
    reference: object,
    *,
    project_root: Path,
    archive_dir: Path,
    anchor_cache: dict[Path, set[str]],
    allow_anchor: bool,
) -> str | None:
    """Explain why a source reference is unusable, or return None."""
    if not _is_nonempty_string(reference):
        return "must be a non-empty string"
    assert isinstance(reference, str)
    if reference != reference.strip():
        return "must not have leading or trailing whitespace"
    if not allow_anchor and "#" in reference:
        return "must be a Markdown path without an anchor"
    match = SOURCE_REF.fullmatch(reference)
    if not match:
        return (
            "must look like 'lore/zero/story.md' or "
            "'lore/zero/story.md#section'"
        )

    path_text = match.group("path")
    anchor = match.group("anchor")
    relative = PurePosixPath(path_text)
    if relative.is_absolute() or ".." in relative.parts:
        return "must stay inside lore/zero"

    resolved = (project_root / relative).resolve()
    archive = archive_dir.resolve()
    if not resolved.is_relative_to(archive):
        return "must stay inside lore/zero"
    if not resolved.is_file():
        return f"references a missing file: {path_text}"

    if anchor is not None:
        if resolved not in anchor_cache:
            try:
                anchor_cache[resolved] = _heading_anchors(resolved)
            except OSError:
                return f"cannot be read: {path_text}"
        if anchor not in anchor_cache[resolved]:
            return (
                f"references unknown heading '#{anchor}' in {path_text}; "
                "anchors are lowercase and hyphenated"
            )
    return None


def validate_ledger(data: object, *, project_root: Path = ROOT) -> list[str]:
    """Return every ledger violation in stable order, or an empty list.

    ``data`` is already-parsed JSON. ``project_root`` anchors repository-relative
    story references and must contain ``lore/zero``. The function never mutates
    the ledger and does not read the story's prose beyond Markdown headings.
    """
    errors: list[str] = []
    if not isinstance(data, dict):
        return ["ledger must be a JSON object"]

    if data.get("schema") != SCHEMA:
        errors.append(f"schema must be '{SCHEMA}'")

    revision = data.get("revision")
    if not isinstance(revision, int) or isinstance(revision, bool) or revision < 0:
        errors.append("revision must be a non-negative integer")

    status = data.get("status")
    if status not in LEDGER_STATUSES:
        errors.append("status must be 'awaiting_story' or 'active'")

    updated_at = data.get("updated_at")
    if not _is_date(updated_at):
        errors.append("updated_at must be an ISO date (YYYY-MM-DD)")

    archive_dir = project_root / "lore" / "zero"
    anchor_cache: dict[Path, set[str]] = {}

    source = data.get("source")
    if not isinstance(source, dict):
        errors.append("source must be an object")
    else:
        story_ref = source.get("story_ref")
        problem = _reference_problem(
            story_ref,
            project_root=project_root,
            archive_dir=archive_dir,
            anchor_cache=anchor_cache,
            allow_anchor=False,
        )
        if problem is not None:
            errors.append(f"source.story_ref {problem}")

        if "title" not in source:
            errors.append("source.title is required (use null before intake)")
        elif source["title"] is not None and not _is_nonempty_string(source["title"]):
            errors.append("source.title must be null or a non-empty string")

        if "received_at" not in source:
            errors.append(
                "source.received_at is required (use null before intake)"
            )
        elif source["received_at"] is not None and not _is_date(source["received_at"]):
            errors.append(
                "source.received_at must be null or an ISO date (YYYY-MM-DD)"
            )

    canon = data.get("canon")
    if not isinstance(canon, dict):
        errors.append("canon must be an object")
    else:
        for field in ("identity", "role", "motivation"):
            if not _is_nonempty_string(canon.get(field)):
                errors.append(f"canon.{field} must be a non-empty string")

        canon_refs = canon.get("source_refs")
        if not isinstance(canon_refs, list) or not canon_refs:
            errors.append("canon.source_refs must be a non-empty array")
        else:
            seen_canon_refs: set[str] = set()
            for ref_index, reference in enumerate(canon_refs):
                ref_label = f"canon.source_refs[{ref_index}]"
                problem = _reference_problem(
                    reference,
                    project_root=project_root,
                    archive_dir=archive_dir,
                    anchor_cache=anchor_cache,
                    allow_anchor=True,
                )
                if problem is not None:
                    errors.append(f"{ref_label} {problem}")
                    continue
                assert isinstance(reference, str)
                if reference in seen_canon_refs:
                    errors.append(f"{ref_label} duplicates '{reference}'")
                else:
                    seen_canon_refs.add(reference)

    phase_order = data.get("phase_order")
    if phase_order != list(PHASES):
        errors.append("phase_order must be exactly " + " -> ".join(PHASES))

    facts = data.get("facts")
    if not isinstance(facts, list):
        errors.append("facts must be an array (use an empty array)")
        return errors

    if status == "awaiting_story" and facts:
        errors.append("facts must be empty while status is 'awaiting_story'")

    seen_ids: set[str] = set()
    for index, fact in enumerate(facts):
        label = f"facts[{index}]"
        if not isinstance(fact, dict):
            errors.append(f"{label} must be an object")
            continue

        fact_id = fact.get("fact_id")
        if not _is_nonempty_string(fact_id) or not STABLE_ID.fullmatch(fact_id):
            errors.append(
                f"{label}.fact_id must match [a-z0-9][a-z0-9_-]{{0,63}}"
            )
        elif fact_id in seen_ids:
            errors.append(f"{label}.fact_id duplicates '{fact_id}'")
        else:
            seen_ids.add(fact_id)

        if not _is_nonempty_string(fact.get("text")):
            errors.append(f"{label}.text must be a non-empty string")

        if fact.get("status") not in FACT_STATUSES:
            errors.append(
                f"{label}.status must be 'draft', 'canon' or 'retired'"
            )

        zero_phase = fact.get("zero_knows_from")
        if "zero_knows_from" not in fact:
            errors.append(
                f"{label}.zero_knows_from is required (use null for never)"
            )
        elif zero_phase is not None and zero_phase not in PHASES:
            errors.append(
                f"{label}.zero_knows_from must be null or one of: "
                + ", ".join(PHASES)
            )

        player_phase = fact.get("player_may_hear_from")
        if "player_may_hear_from" not in fact:
            errors.append(
                f"{label}.player_may_hear_from is required (use null for never)"
            )
        elif player_phase is not None and player_phase not in PHASES:
            errors.append(
                f"{label}.player_may_hear_from must be null or one of: "
                + ", ".join(PHASES)
            )

        zero_valid = zero_phase is None or zero_phase in PHASES
        player_valid = player_phase is None or player_phase in PHASES
        if zero_valid and player_valid:
            if zero_phase is None and player_phase is not None:
                errors.append(
                    f"{label}.player_may_hear_from must be null when "
                    "zero_knows_from is null (Zero never knows this fact)"
                )
            elif zero_phase is not None and player_phase is not None:
                if PHASES.index(player_phase) < PHASES.index(zero_phase):
                    errors.append(
                        f"{label}.player_may_hear_from cannot precede "
                        "zero_knows_from"
                    )

        if "reveal_milestone" in fact:
            milestone = fact["reveal_milestone"]
            if milestone is not None and (
                not _is_nonempty_string(milestone)
                or not STABLE_ID.fullmatch(milestone)
            ):
                errors.append(
                    f"{label}.reveal_milestone must be null or a stable id"
                )
            elif milestone is not None:
                if fact.get("status") != "canon":
                    errors.append(
                        f"{label}.reveal_milestone requires status 'canon'"
                    )
                if fact.get("player_may_hear_from") is None:
                    errors.append(
                        f"{label}.reveal_milestone requires a player gate"
                    )

        if "notes" in fact and not isinstance(fact["notes"], str):
            errors.append(f"{label}.notes must be a string when present")

        source_refs = fact.get("source_refs")
        if not isinstance(source_refs, list) or not source_refs:
            errors.append(f"{label}.source_refs must be a non-empty array")
            continue

        seen_refs: set[str] = set()
        for ref_index, reference in enumerate(source_refs):
            ref_label = f"{label}.source_refs[{ref_index}]"
            problem = _reference_problem(
                reference,
                project_root=project_root,
                archive_dir=archive_dir,
                anchor_cache=anchor_cache,
                allow_anchor=True,
            )
            if problem is not None:
                errors.append(f"{ref_label} {problem}")
                continue
            assert isinstance(reference, str)
            if reference in seen_refs:
                errors.append(f"{ref_label} duplicates '{reference}'")
            else:
                seen_refs.add(reference)

    return errors


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--ledger",
        default=str(DEFAULT_LEDGER),
        help="ledger to validate (default: lore/zero/facts.json)",
    )
    parser.add_argument("--json", action="store_true", help="emit one JSON object")
    args = parser.parse_args(argv)

    ledger_path = Path(args.ledger).expanduser()
    if not ledger_path.is_absolute():
        ledger_path = ROOT / ledger_path

    data: object = None
    errors: list[str] = []
    try:
        data = json.loads(ledger_path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        errors = [f"ledger file does not exist: {ledger_path}"]
    except OSError as error:
        errors = [f"cannot read ledger: {error}"]
    except json.JSONDecodeError as error:
        errors = [f"ledger is not valid JSON: {error}"]

    if data is not None:
        errors = validate_ledger(data, project_root=ROOT)

    revision = data.get("revision") if isinstance(data, dict) else None
    facts = data.get("facts") if isinstance(data, dict) else None
    fact_count = len(facts) if isinstance(facts, list) else 0
    result = {
        "ok": not errors,
        "ledger": str(ledger_path),
        "schema": data.get("schema") if isinstance(data, dict) else None,
        "revision": revision,
        "facts": fact_count,
        "errors": errors,
    }

    if args.json:
        print(json.dumps(result, indent=2))
    elif errors:
        print(f"Zero lore ledger INVALID: {ledger_path}", file=sys.stderr)
        for error in errors:
            print(f"  - {error}", file=sys.stderr)
    else:
        print(
            f"Zero lore ledger OK: {fact_count} facts, revision {revision}."
        )

    return 0 if not errors else 1


if __name__ == "__main__":
    raise SystemExit(main())
