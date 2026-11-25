"""Install the pinned Godot 4.7.2 .NET export templates reproducibly.

Purpose
    Download the exact mono export-template package, verify its size and SHA-256,
    and extract the Windows templates plus ``version.txt`` into the directory
    Godot 4.7.2 reads. No Godot UI or network installer is involved.

Inputs
    --dest DIR       install directory; defaults to the per-user Godot path for
                     4.7.2.stable.mono (or GODOT_EXPORT_TEMPLATES)
    --cache-dir DIR  archive cache; defaults to tmp/godot-templates
    --archive FILE   use a pre-downloaded .tpz instead of downloading
    --check          verify an existing install, download nothing
    --force          redownload and re-extract even when --check would pass
    --json           emit one machine-readable JSON object

Outputs
    The Windows release/debug templates and version.txt under --dest. Exit 0 when
    the install is complete and verified; exit 1 on download, size, hash, archive
    or extraction failure.

Pinned artifact
    https://github.com/godotengine/godot/releases/download/4.7.2-stable/
        Godot_v4.7.2-stable_mono_export_templates.tpz
    1,202,598,411 bytes
    sha256 92f8681e349ef1f90891b792da95e3b2b0bd1ed610b78018c58feb2d87e15a9d

This is a user-level install because Godot does not expose a CLI flag for a
project-local template directory. Use --dest to override it when testing the
installer itself. The downloaded archive and extracted templates are build
tooling; do not commit the 1.2 GB archive or the templates.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import sys
import urllib.error
import urllib.request
import zipfile
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
GODOT_TAG = "4.7.2-stable"
TEMPLATE_VERSION = "4.7.2.stable.mono"
ARCHIVE_NAME = "Godot_v4.7.2-stable_mono_export_templates.tpz"
URL = (
    "https://github.com/godotengine/godot/releases/download/"
    f"{GODOT_TAG}/{ARCHIVE_NAME}"
)
SIZE = 1_202_598_411
SHA256 = "92f8681e349ef1f90891b792da95e3b2b0bd1ed610b78018c58feb2d87e15a9d"
REQUIRED = ("version.txt", "windows_release_x86_64.exe")
OPTIONAL = ("windows_debug_x86_64.exe",)


def _resolve(value: str) -> Path:
    path = Path(value).expanduser()
    return path if path.is_absolute() else (ROOT / path)


def default_destination() -> Path:
    override = os.environ.get("GODOT_EXPORT_TEMPLATES")
    if override:
        return _resolve(override)
    if os.name == "nt":
        appdata = os.environ.get("APPDATA")
        base = Path(appdata) if appdata else Path.home() / "AppData" / "Roaming"
        return base / "Godot" / "export_templates" / TEMPLATE_VERSION
    if sys.platform == "darwin":
        return Path.home() / "Library" / "Application Support" / "Godot" / "export_templates" / TEMPLATE_VERSION
    return Path.home() / ".local" / "share" / "godot" / "export_templates" / TEMPLATE_VERSION


def _hash_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _check_install(destination: Path) -> dict:
    missing = [name for name in REQUIRED if not (destination / name).is_file()]
    empty = [name for name in REQUIRED if (destination / name).is_file() and (destination / name).stat().st_size == 0]
    version = None
    version_file = destination / "version.txt"
    if version_file.is_file():
        version = version_file.read_text(encoding="utf-8", errors="replace").strip()
    return {
        "ok": not missing and not empty and version == TEMPLATE_VERSION,
        "destination": str(destination),
        "version": version,
        "expected_version": TEMPLATE_VERSION,
        "missing": missing,
        "empty": empty,
        "release_template": str(destination / "windows_release_x86_64.exe"),
        "debug_template": str(destination / "windows_debug_x86_64.exe"),
    }


def _download(archive: Path, force: bool) -> None:
    if archive.exists() and not force:
        if archive.stat().st_size == SIZE and _hash_file(archive) == SHA256:
            print(f"using verified cached archive: {archive}", file=sys.stderr)
            return
        print("cached archive failed size/hash verification; redownloading", file=sys.stderr)
        archive.unlink()

    archive.parent.mkdir(parents=True, exist_ok=True)
    part = archive.with_suffix(archive.suffix + ".part")
    if part.exists():
        part.unlink()

    print(f"downloading {URL}", file=sys.stderr)
    request = urllib.request.Request(
        URL, headers={"User-Agent": "caissa-template-installer/1.0"}
    )
    try:
        with urllib.request.urlopen(request, timeout=60) as response, part.open("wb") as handle:
            total = int(response.headers.get("Content-Length") or SIZE)
            written = 0
            last_percent = -1
            while True:
                chunk = response.read(8 * 1024 * 1024)
                if not chunk:
                    break
                handle.write(chunk)
                written += len(chunk)
                percent = int(written * 100 / max(total, 1))
                if percent >= last_percent + 5:
                    print(f"  {percent}% ({written:,} bytes)", file=sys.stderr)
                    last_percent = percent
    except (urllib.error.URLError, OSError) as error:
        part.unlink(missing_ok=True)
        raise SystemExit(f"download failed: {error}") from error

    if part.stat().st_size != SIZE:
        part.unlink(missing_ok=True)
        raise SystemExit(f"download size mismatch: got {part.stat().st_size:,}, expected {SIZE:,}")
    digest = _hash_file(part)
    if digest != SHA256:
        part.unlink(missing_ok=True)
        raise SystemExit(f"download SHA-256 mismatch: got {digest}, expected {SHA256}")
    part.replace(archive)
    print(f"verified {archive} ({SIZE:,} bytes)", file=sys.stderr)


def _archive_members(archive: Path) -> tuple[zipfile.ZipFile, str]:
    package = zipfile.ZipFile(archive)
    names = package.namelist()
    version_members = [name for name in names if name.endswith("version.txt")]
    if len(version_members) != 1:
        package.close()
        raise SystemExit(f"expected one version.txt in {archive}, found {version_members}")
    version_member = version_members[0]
    prefix = version_member[: -len("version.txt")]
    return package, prefix


def _safe_target(destination: Path, relative: PurePosixPath) -> Path:
    if relative.is_absolute() or ".." in relative.parts:
        raise SystemExit(f"refusing unsafe archive path: {relative}")
    target = destination.joinpath(*relative.parts)
    resolved = target.resolve()
    base = destination.resolve()
    if resolved != base and base not in resolved.parents:
        raise SystemExit(f"refusing archive path outside destination: {relative}")
    return target


def _extract(archive: Path, destination: Path) -> list[str]:
    destination.mkdir(parents=True, exist_ok=True)
    package, prefix = _archive_members(archive)
    installed: list[str] = []
    try:
        for info in package.infolist():
            if info.is_dir():
                continue
            name = info.filename
            if not name.startswith(prefix):
                continue
            relative = PurePosixPath(name[len(prefix):])
            if relative.name != "version.txt" and not relative.name.startswith("windows_"):
                continue
            target = _safe_target(destination, relative)
            target.parent.mkdir(parents=True, exist_ok=True)
            with package.open(info) as source, target.open("wb") as output:
                shutil.copyfileobj(source, output, 8 * 1024 * 1024)
            installed.append(str(relative))
    finally:
        package.close()

    status = _check_install(destination)
    if not status["ok"]:
        raise SystemExit(f"extracted templates are incomplete: {json.dumps(status)}")
    return sorted(installed)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dest", default=str(default_destination()))
    parser.add_argument("--cache-dir", default=str(ROOT / "tmp" / "godot-templates"))
    parser.add_argument("--archive")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--force", action="store_true")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()

    destination = _resolve(args.dest)
    cache_dir = _resolve(args.cache_dir)
    archive = _resolve(args.archive) if args.archive else cache_dir / ARCHIVE_NAME

    if args.check:
        status = _check_install(destination)
        print(json.dumps(status, indent=2, sort_keys=True) if args.json else
              f"{'ok' if status['ok'] else 'incomplete'}: {destination}\n"
              f"version={status['version']} expected={status['expected_version']}\n"
              f"missing={status['missing']} empty={status['empty']}")
        return 0 if status["ok"] else 1

    existing = _check_install(destination)
    if existing["ok"] and not args.force:
        result = {**existing, "installed": [], "archive": str(archive), "cached": True}
        print(json.dumps(result, indent=2, sort_keys=True) if args.json else
              f"already installed: {destination} ({existing['version']})")
        return 0

    _download(archive, args.force)
    installed = _extract(archive, destination)
    status = _check_install(destination)
    result = {**status, "installed": installed, "archive": str(archive), "cached": False}
    print(json.dumps(result, indent=2, sort_keys=True) if args.json else
          f"installed {len(installed)} Windows template file(s) into {destination}\n"
          f"release={status['release_template']}\n"
          f"version={status['version']}")
    return 0 if status["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
