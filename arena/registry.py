"""Bot registry: named, pinned versions of everything the arena can host.

A bot's identity is its source digest plus its settings digest, so two bots
with the same name and different code can never be silently compared.
"""

from __future__ import annotations

import hashlib
import json
from pathlib import Path
from typing import Any, Iterable

import yaml

from .models import BotSpec
from .adapters.base import AdapterError
from .adapters.factory import build_adapter

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_REGISTRY = ROOT / "config" / "engine-registry.yaml"


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_path(path: Path) -> str:
    """Digest a file's bytes, or every source-like file under a directory."""
    if path.is_file():
        return sha256_bytes(path.read_bytes())
    if not path.is_dir():
        raise FileNotFoundError(path)
    h = hashlib.sha256()
    interesting = {".py", ".exe", ".bin", ".so", ".dll", ".js", ".mjs"}
    for child in sorted(p for p in path.rglob("*") if p.is_file()):
        if child.suffix.lower() not in interesting:
            continue
        if any(part in {"__pycache__", ".git", ".venv"} for part in child.parts):
            continue
        h.update(child.relative_to(path).as_posix().encode())
        h.update(b"\0")
        h.update(sha256_bytes(child.read_bytes()).encode())
        h.update(b"\n")
    return h.hexdigest()


def settings_sha256(settings: dict[str, Any]) -> str:
    return sha256_bytes(json.dumps(settings, sort_keys=True, separators=(",", ":")).encode())


class BotRegistry:
    def __init__(self, bots: Iterable[BotSpec], path: Path | None = None) -> None:
        self.path = path
        self._bots = {bot.id: bot for bot in bots}
        if len(self._bots) != len(list(bots)):
            raise ValueError("duplicate bot id in registry")

    # ------------------------------------------------------------------ loading
    @classmethod
    def from_yaml(cls, path: Path | str | None = None) -> "BotRegistry":
        p = Path(path) if path else DEFAULT_REGISTRY
        data = yaml.safe_load(p.read_text(encoding="utf-8")) or {}
        raw = data.get("bots") or []
        bots: list[BotSpec] = []
        for item in raw:
            bot = _bot_from_item(item)
            bots.append(bot)
        return cls(bots, p)

    # ------------------------------------------------------------------ access
    def get(self, bot_id: str) -> BotSpec:
        try:
            return self._bots[bot_id]
        except KeyError:
            known = ", ".join(sorted(self._bots))
            raise KeyError(f"unknown bot {bot_id!r}; registry has {known}") from None

    def all(self) -> list[BotSpec]:
        return sorted(self._bots.values(), key=lambda b: b.id)

    def expand(self, ids: Iterable[str]) -> list[BotSpec]:
        out: list[BotSpec] = []
        for raw in ids:
            if raw.endswith("*"):
                prefix = raw[:-1]
                out.extend(b for b in self.all() if b.id.startswith(prefix))
            else:
                out.append(self.get(raw))
        return out

    def adapter(self, bot_id: str) -> Any:
        return build_adapter(self.get(bot_id))


def _bot_from_item(item: dict[str, Any]) -> BotSpec:
    bot_id = str(item["id"])
    kind = str(item.get("kind", "python_callable"))
    settings = dict(item.get("settings") or {})
    entry = item.get("entry")
    path = item.get("path")
    digest = item.get("source_sha256")
    resolved: Path | None = None
    if path:
        candidate = Path(path)
        if candidate.is_absolute():
            resolved = candidate
        elif "/" in path or "\\" in path:
            resolved = (ROOT / path).resolve()
        # a bare name (e.g. "stockfish") stays unresolved for PATH lookup
    elif entry and ":" in entry:
        module = entry.split(":", 1)[0].replace(".", "/")
        candidate = ROOT / (module + ".py")
        resolved = candidate if candidate.exists() else None
    if digest is None and resolved is not None and resolved.exists():
        try:
            digest = sha256_path(resolved)
        except OSError:
            digest = None
    unavailable = None
    if kind == "uci":
        import shutil

        target = str(resolved) if resolved is not None else str(path or bot_id)
        if not (Path(target).exists() or shutil.which(target)):
            unavailable = f"no UCI binary for {target!r}"
    return BotSpec(
        id=bot_id,
        name=str(item.get("name", bot_id)),
        kind=kind,
        entry=entry,
        path=str(resolved) if resolved is not None else path,
        settings=settings,
        source_sha256=digest,
        commit_sha=item.get("commit_sha"),
        notes=str(item.get("notes", "")),
        unavailable=unavailable,
    )


def version_key(bot: BotSpec) -> str:
    return f"{bot.id}@{bot.source_sha256 or 'unhashed'}-{settings_sha256(dict(bot.settings))[:8]}"


__all__ = [
    "BotRegistry",
    "DEFAULT_REGISTRY",
    "ROOT",
    "settings_sha256",
    "sha256_bytes",
    "sha256_path",
    "version_key",
]
