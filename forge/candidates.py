"""Candidates are immutable once pinned: id + source hash + packed hash."""

from __future__ import annotations

import shutil
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

from .pack import sha256_bytes


@dataclass
class Candidate:
    id: str
    source_path: Path
    source_sha256: str
    packed_path: Path | None = None
    packed_sha256: str | None = None
    source_bytes: int = 0
    packed_bytes: int | None = None
    notes: list[str] = field(default_factory=list)
    created_utc: str = ""

    def to_dict(self) -> dict[str, Any]:
        return {
            "id": self.id,
            "source_path": str(self.source_path),
            "source_sha256": self.source_sha256,
            "source_bytes": self.source_bytes,
            "packed_path": str(self.packed_path) if self.packed_path else None,
            "packed_sha256": self.packed_sha256,
            "packed_bytes": self.packed_bytes,
            "notes": list(self.notes),
            "created_utc": self.created_utc,
        }


def create_candidate(candidate_id: str, source_path: Path | str) -> Candidate:
    src = Path(source_path)
    data = src.read_bytes()
    return Candidate(
        id=candidate_id,
        source_path=src,
        source_sha256=sha256_bytes(data),
        source_bytes=len(data),
        created_utc=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    )


def clone_candidate(candidate: Candidate, new_id: str, target: Path | str) -> Candidate:
    dst = Path(target)
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(candidate.source_path, dst)
    return create_candidate(new_id, dst)


def pin_candidate(candidate: Candidate, packed_path: Path | str) -> Candidate:
    """Attach the official packed bytes; refuses if the source changed."""
    packed = Path(packed_path)
    data = packed.read_bytes()
    if sha256_bytes(candidate.source_path.read_bytes()) != candidate.source_sha256:
        raise RuntimeError("source changed since the candidate was created; re-create it")
    candidate.packed_path = packed
    candidate.packed_sha256 = sha256_bytes(data)
    candidate.packed_bytes = len(data)
    return candidate


__all__ = ["Candidate", "clone_candidate", "create_candidate", "pin_candidate"]
