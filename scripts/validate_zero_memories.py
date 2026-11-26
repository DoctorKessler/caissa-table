"""Validate ``lore/zero/memories/memory-log.json``.

The memory log is append-only gameplay state, not canon. This validator checks
its archival shape and the rules the narrative backend can enforce without
reading telemetry: a stable schema and owner, memory ids that never repeat,
UTC timestamps, evidence references, confidence labels, retention/supersedes
rules, and disclosure/source fields. It does not verify that evidence ids exist
in a particular observation, and it never creates or edits a memory.

Inputs
    --log PATH  memory log to validate, default ``lore/zero/memories/memory-log.json``
    --json      emit one machine-readable result instead of human lines

Outputs
    Human-readable errors on stderr, or one JSON object on stdout. Exit 0 only
    when the log parses and every check passes; exit 1 for a missing or malformed
    file and for every contract violation.

Failure modes
    Missing file, invalid JSON, a non-object log, an unknown schema or status, a
    missing policy reference, an invalid memory id or timestamp, duplicate or
    out-of-order memory ids, malformed evidence ids, an empty evidence list on a
    non-promise observed/inferred memory, an unknown confidence or retention
    value, compression without ``supersedes``, a superseded id that is not an
    earlier memory or was discarded, a discarded memory marked audible, or a
    model-owned source.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from datetime import datetime
from pathlib import Path
from typing import Sequence

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_LOG = ROOT / "lore" / "zero" / "memories" / "memory-log.json"

SCHEMA = "caissa/zero-memories/v1"
POLICY_REF = "lore/zero/memories/README.md"
LOG_STATUSES = frozenset({"empty", "active"})
PHASES = (
    "contact",
    "baseline",
    "coaching",
    "pressure",
    "final_assessment",
)
KINDS = frozenset(
    {
        "match",
        "training",
        "player_habit",
        "conversation",
        "promise",
        "discovery",
        "anomaly",
        "failure",
        "success",
    }
)
CONFIDENCES = frozenset({"observed", "inferred", "uncertain"})
RETENTIONS = frozenset({"keep", "compress", "discard"})

ENTRY_FIELDS = (
    "memory_id",
    "recorded_at",
    "game_id",
    "narrative_phase",
    "kind",
    "summary",
    "evidence_ids",
    "position_version",
    "confidence",
    "retention",
    "player_may_hear",
    "source",
    "supersedes",
    "notes",
)

STABLE_ID = re.compile(r"^[a-z0-9][a-z0-9_-]{0,63}$")
MEMORY_ID = re.compile(r"^memory-(\d{4,})$")
UTC_TIMESTAMP = re.compile(
    r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z$"
)
MODEL_SOURCE = re.compile(
    r"^(?:the\s+)?(?:ai|assistant|language model|llm|model)$"
)


def _is_nonempty_string(value: object) -> bool:
    return isinstance(value, str) and bool(value.strip())


def _is_stable_id(value: object) -> bool:
    return _is_nonempty_string(value) and bool(STABLE_ID.fullmatch(value))


def _is_memory_id(value: object) -> bool:
    return _is_nonempty_string(value) and bool(MEMORY_ID.fullmatch(value))


def _is_utc_timestamp(value: object) -> bool:
    if not isinstance(value, str) or not UTC_TIMESTAMP.fullmatch(value):
        return False
    try:
        datetime.fromisoformat(value[:-1])
    except ValueError:
        return False
    return True


def _is_nonnegative_int(value: object) -> bool:
    return isinstance(value, int) and not isinstance(value, bool) and value >= 0


def _source_problem(value: object) -> str | None:
    if not _is_nonempty_string(value):
        return "must be a non-empty string"
    assert isinstance(value, str)
    if MODEL_SOURCE.fullmatch(value.strip().lower()):
        return "must name a game-owned producer, not a model"
    return None


def validate_log(data: object) -> list[str]:
    """Return every memory-log violation in stable order, or an empty list.

    ``data`` is already-parsed JSON. The function does not read telemetry, the
    filesystem, or create/mutate entries.
    """
    errors: list[str] = []
    if not isinstance(data, dict):
        return ["memory log must be a JSON object"]

    if data.get("schema") != SCHEMA:
        errors.append(f"schema must be '{SCHEMA}'")

    revision = data.get("revision")
    if not _is_nonnegative_int(revision):
        errors.append("revision must be a non-negative integer")

    status = data.get("status")
    if status not in LOG_STATUSES:
        errors.append("status must be 'empty' or 'active'")

    owner = data.get("owner")
    if owner != "game-owned narrative backend":
        errors.append("owner must be 'game-owned narrative backend'")

    if data.get("policy_ref") != POLICY_REF:
        errors.append(f"policy_ref must be '{POLICY_REF}'")

    entries = data.get("entries")
    if not isinstance(entries, list):
        errors.append("entries must be an array")
        return errors

    if status == "empty":
        if entries:
            errors.append("entries must be empty while status is 'empty'")
        if revision != 0:
            errors.append("revision must be 0 while status is 'empty'")
    elif status == "active":
        if not entries:
            errors.append(
                "entries must contain at least one memory while status is 'active'"
            )
        if _is_nonnegative_int(revision) and revision == 0:
            errors.append("revision must be at least 1 while status is 'active'")

    seen_memory_ids: set[str] = set()
    last_memory_number = 0
    prior_retentions: dict[str, str] = {}

    for index, entry in enumerate(entries):
        label = f"entries[{index}]"
        if not isinstance(entry, dict):
            errors.append(f"{label} must be an object")
            continue

        missing = [field for field in ENTRY_FIELDS if field not in entry]
        if missing:
            errors.extend(f"{label}.{field} is required" for field in missing)
            continue

        memory_id = entry["memory_id"]
        prior_ids = set(seen_memory_ids)
        memory_number: int | None = None
        if not _is_memory_id(memory_id):
            errors.append(
                f"{label}.memory_id must look like 'memory-0001'"
            )
        else:
            match = MEMORY_ID.fullmatch(memory_id)
            assert match is not None
            memory_number = int(match.group(1))
            if memory_number < 1:
                errors.append(f"{label}.memory_id must start at memory-0001")
                memory_number = None
            elif memory_id in seen_memory_ids:
                errors.append(f"{label}.memory_id duplicates '{memory_id}'")
            else:
                if memory_number <= last_memory_number:
                    errors.append(
                        f"{label}.memory_id must increase; '{memory_id}' follows "
                        f"memory-{last_memory_number:04d}"
                    )
                seen_memory_ids.add(memory_id)
                last_memory_number = max(last_memory_number, memory_number)

        recorded_at = entry["recorded_at"]
        if not _is_utc_timestamp(recorded_at):
            errors.append(
                f"{label}.recorded_at must be a UTC ISO-8601 timestamp ending in Z"
            )

        if not _is_stable_id(entry["game_id"]):
            errors.append(f"{label}.game_id must be a stable id")

        if entry["narrative_phase"] not in PHASES:
            errors.append(
                f"{label}.narrative_phase must be one of: " + ", ".join(PHASES)
            )

        kind = entry["kind"]
        if kind not in KINDS:
            errors.append(f"{label}.kind is not a known memory kind")

        if not _is_nonempty_string(entry["summary"]):
            errors.append(f"{label}.summary must be a non-empty string")

        evidence = entry["evidence_ids"]
        if not isinstance(evidence, list):
            errors.append(f"{label}.evidence_ids must be an array")
        else:
            seen_evidence: set[str] = set()
            for evidence_index, evidence_id in enumerate(evidence):
                evidence_label = f"{label}.evidence_ids[{evidence_index}]"
                if not _is_stable_id(evidence_id):
                    errors.append(f"{evidence_label} must be a stable id")
                elif evidence_id in seen_evidence:
                    errors.append(
                        f"{evidence_label} duplicates '{evidence_id}'"
                    )
                else:
                    seen_evidence.add(evidence_id)

        position_version = entry["position_version"]
        if position_version is not None and not _is_nonnegative_int(position_version):
            errors.append(
                f"{label}.position_version must be null or a non-negative integer"
            )

        confidence = entry["confidence"]
        if confidence not in CONFIDENCES:
            errors.append(
                f"{label}.confidence must be 'observed', 'inferred' or 'uncertain'"
            )

        retention = entry["retention"]
        if retention not in RETENTIONS:
            errors.append(
                f"{label}.retention must be 'keep', 'compress' or 'discard'"
            )

        may_hear = entry["player_may_hear"]
        if not isinstance(may_hear, bool):
            errors.append(f"{label}.player_may_hear must be a boolean")
        elif retention == "discard" and may_hear:
            errors.append(
                f"{label}.player_may_hear must be false when retention is 'discard'"
            )

        source_problem = _source_problem(entry["source"])
        if source_problem is not None:
            errors.append(f"{label}.source {source_problem}")

        if not isinstance(entry["notes"], str):
            errors.append(f"{label}.notes must be a string")

        supersedes = entry["supersedes"]
        if not isinstance(supersedes, list):
            errors.append(f"{label}.supersedes must be an array")
        else:
            seen_supersedes: set[str] = set()
            for supersede_index, superseded_id in enumerate(supersedes):
                supersede_label = f"{label}.supersedes[{supersede_index}]"
                if not _is_memory_id(superseded_id):
                    errors.append(
                        f"{supersede_label} must look like 'memory-0001'"
                    )
                elif superseded_id == memory_id:
                    errors.append(f"{supersede_label} cannot supersede itself")
                elif superseded_id not in prior_ids:
                    errors.append(
                        f"{supersede_label} must reference an earlier memory"
                    )
                elif prior_retentions.get(superseded_id) == "discard":
                    errors.append(
                        f"{supersede_label} cannot supersede a discarded memory"
                    )
                elif superseded_id in seen_supersedes:
                    errors.append(
                        f"{supersede_label} duplicates '{superseded_id}'"
                    )
                else:
                    seen_supersedes.add(superseded_id)

            if retention == "compress" and not supersedes:
                errors.append(
                    f"{label}.supersedes must not be empty when retention is 'compress'"
                )
            elif retention in {"keep", "discard"} and supersedes:
                errors.append(
                    f"{label}.supersedes must be empty unless retention is 'compress'"
                )

        if (
            isinstance(evidence, list)
            and not evidence
            and kind != "promise"
            and confidence != "uncertain"
        ):
            errors.append(
                f"{label}.evidence_ids may be empty only for a promise or an "
                "uncertain memory"
            )

        if memory_number is not None and retention in RETENTIONS:
            prior_retentions.setdefault(memory_id, retention)

    return errors


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--log",
        default=str(DEFAULT_LOG),
        help="memory log to validate (default: lore/zero/memories/memory-log.json)",
    )
    parser.add_argument("--json", action="store_true", help="emit one JSON object")
    args = parser.parse_args(argv)

    log_path = Path(args.log).expanduser()
    if not log_path.is_absolute():
        log_path = ROOT / log_path

    data: object = None
    errors: list[str] = []
    try:
        data = json.loads(log_path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        errors = [f"memory log file does not exist: {log_path}"]
    except OSError as error:
        errors = [f"cannot read memory log: {error}"]
    except json.JSONDecodeError as error:
        errors = [f"memory log is not valid JSON: {error}"]

    if data is not None:
        errors = validate_log(data)

    revision = data.get("revision") if isinstance(data, dict) else None
    entries = data.get("entries") if isinstance(data, dict) else None
    entry_count = len(entries) if isinstance(entries, list) else 0
    result = {
        "ok": not errors,
        "log": str(log_path),
        "schema": data.get("schema") if isinstance(data, dict) else None,
        "revision": revision,
        "entries": entry_count,
        "errors": errors,
    }

    if args.json:
        print(json.dumps(result, indent=2))
    elif errors:
        print(f"Zero memory log INVALID: {log_path}", file=sys.stderr)
        for error in errors:
            print(f"  - {error}", file=sys.stderr)
    else:
        print(
            f"Zero memory log OK: {entry_count} entries, revision {revision}."
        )

    return 0 if not errors else 1


if __name__ == "__main__":
    raise SystemExit(main())
