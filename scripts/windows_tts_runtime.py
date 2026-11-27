"""Prepare the pinned, offline Chatterbox runtime for a Windows export.

The release uses the project-locked Python 3.13 environment, a fixed
Hugging Face commit and the voice ID selected by Zero's voice manifest.

Inputs
    ``resolve_environment(root)`` reads services/tts/.venv-shipping and its
    requirements lock; ``prepare`` reads the resolved interpreter, installed
    site-packages, service sources, voice reference and models/hf cache.
Outputs
    ``prepare`` writes tts/python, tts/models/hf, services/tts, notices and
    hash manifests under the given export directory; returns a JSON-safe
    receipt with file sizes and SHA-256 hashes.
Failure modes
    Missing/mismatched Python, package lock, model revision, required model
    file, voice reference, service source or licence; unreadable files; or a
    copied file whose hash differs from its source.
"""

from __future__ import annotations

import hashlib
import json
import re
import shutil
import subprocess
from email.parser import BytesParser
from pathlib import Path

from packaging.markers import Marker, default_environment

TTS_PYTHON_VERSION = "3.13.12"
TTS_MODEL_REPO = "ResembleAI/chatterbox-turbo"
TTS_MODEL_REVISION = "749d1c1a46eb10492095d68fbcf55691ccf137cd"
TTS_MODEL_FILES = (
    "added_tokens.json",
    "conds.pt",
    "merges.txt",
    "s3gen.safetensors",
    "s3gen_meanflow.safetensors",
    "special_tokens_map.json",
    "t3_turbo_v1.safetensors",
    "tokenizer_config.json",
    "ve.safetensors",
    "vocab.json",
)
TTS_SERVICE_FILES = (
    Path("app.py"),
    Path("README.md"),
    Path("pyproject.toml"),
    Path("requirements.txt"),
    Path("requirements.lock.txt"),
    Path("WEIGHTS_LICENSE.txt"),
    Path("voices") / "README.md",
)
LOCK_LINE = re.compile(r"^([A-Za-z0-9][A-Za-z0-9_.-]*)==([^\s;\\]+)")


def sha256(path: Path) -> str:
    """Hash one file without loading its full contents into memory."""
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def _canonical_name(name: str) -> str:
    return re.sub(r"[-_.]+", "-", name).lower()


def _locked_versions(lock_file: Path) -> dict[str, str]:
    versions: dict[str, str] = {}
    for line in lock_file.read_text(encoding="utf-8").splitlines():
        requirement = line.strip().removesuffix("\\").strip()
        if not requirement or requirement.startswith("#") or requirement.startswith("--"):
            continue
        marker_at = requirement.find(";")
        if marker_at >= 0:
            marker = Marker(requirement[marker_at + 1 :].strip())
            if not marker.evaluate(default_environment()):
                continue
            requirement = requirement[:marker_at].strip()
        match = LOCK_LINE.match(requirement)
        if match:
            name, version = match.groups()
            versions[_canonical_name(name)] = version
    return versions


def _installed_versions(site_packages: Path) -> dict[str, str]:
    versions: dict[str, str] = {}
    for metadata_file in sorted(site_packages.glob("*.dist-info/METADATA")):
        metadata = BytesParser().parsebytes(metadata_file.read_bytes())
        name = metadata.get("Name")
        version = metadata.get("Version")
        if name and version:
            versions[_canonical_name(name)] = version
    return versions


def resolve_environment(root: Path) -> tuple[Path, Path]:
    """Validate the Windows TTS build environment and return its runtime paths.

    Inputs are the repository root and the checked-in service lock. Outputs are
    the CPython base directory and installed site-packages directory. Raises
    ``FileNotFoundError`` for an absent environment and ``ValueError`` for
    version or lock drift.
    """
    service = root / "services" / "tts"
    environment = service / ".venv-shipping"
    python_exe = environment / "Scripts" / "python.exe"
    lock_file = service / "requirements.lock.txt"
    if not python_exe.is_file():
        raise FileNotFoundError(
            f"TTS build interpreter is missing: {python_exe}; run the locked uv sync from services/tts/README.md"
        )
    if not lock_file.is_file():
        raise FileNotFoundError(f"TTS dependency lock is missing: {lock_file}")

    probe = subprocess.run(
        [
            str(python_exe),
            "-c",
            "import json,sys; print(json.dumps({'version':'.'.join(map(str,sys.version_info[:3])), 'base_prefix':sys.base_prefix}))",
        ],
        check=False,
        capture_output=True,
        text=True,
        timeout=15,
    )
    if probe.returncode != 0:
        raise ValueError(f"TTS Python probe failed: {probe.stderr.strip()}")
    try:
        info = json.loads(probe.stdout.splitlines()[-1])
    except (IndexError, json.JSONDecodeError) as error:
        raise ValueError("TTS Python probe returned invalid JSON") from error
    if info.get("version") != TTS_PYTHON_VERSION:
        raise ValueError(
            f"TTS Python is {info.get('version')!r}; expected CPython {TTS_PYTHON_VERSION}"
        )
    python_base = Path(info["base_prefix"]).resolve()
    site_packages = environment / "Lib" / "site-packages"
    if not (python_base / "python.exe").is_file() or not (python_base / "LICENSE.txt").is_file():
        raise FileNotFoundError(f"CPython runtime files are missing under {python_base}")
    if not site_packages.is_dir():
        raise FileNotFoundError(f"TTS site-packages are missing: {site_packages}")

    expected = _locked_versions(lock_file)
    actual = _installed_versions(site_packages)
    if expected != actual:
        missing = sorted(set(expected) - set(actual))
        extra = sorted(set(actual) - set(expected))
        changed = sorted(
            name for name in set(expected) & set(actual) if expected[name] != actual[name]
        )
        details = []
        if missing:
            details.append("missing=" + ",".join(missing))
        if extra:
            details.append("extra=" + ",".join(extra))
        if changed:
            details.append(
                "version_mismatch="
                + ",".join(f"{name}:{actual[name]}!={expected[name]}" for name in changed)
            )
        raise ValueError("TTS environment does not match requirements.lock.txt (" + "; ".join(details) + ")")
    return python_base, site_packages


def _copy_file(source: Path, target: Path) -> str:
    target.parent.mkdir(parents=True, exist_ok=True)
    if target.is_file() and sha256(target) == sha256(source):
        return "existing"
    shutil.copy2(source, target)
    if sha256(target) != sha256(source):
        raise ValueError(f"copy hash mismatch: {source} -> {target}")
    return "copy"


def _copy_tree(source: Path, target: Path, *, skip_bytecode: bool) -> list[Path]:
    copied: list[Path] = []
    if not source.is_dir():
        raise FileNotFoundError(f"runtime directory is missing: {source}")
    target.mkdir(parents=True, exist_ok=True)
    for item in sorted(source.rglob("*")):
        relative = item.relative_to(source)
        if skip_bytecode and (
            "__pycache__" in relative.parts or item.suffix.lower() in {".pyc", ".pyo"}
        ):
            continue
        destination = target / relative
        if item.is_dir():
            destination.mkdir(parents=True, exist_ok=True)
        elif item.is_file():
            _copy_file(item, destination)
            copied.append(destination)
    return copied


def _record(path: Path, payload: Path, role: str) -> dict:
    return {
        "path": path.relative_to(payload).as_posix(),
        "bytes": path.stat().st_size,
        "sha256": sha256(path),
        "role": role,
    }


def _third_party_notice(site_packages: Path) -> str:
    lines = [
        "# Chatterbox Python runtime notices",
        "",
        "The bundled Python distributions and their license files are under",
        "`tts/python/Lib/site-packages/*.dist-info/`. This inventory lists the",
        "installed distribution versions and metadata license declarations.",
        "",
    ]
    rows = []
    for metadata_file in sorted(site_packages.glob("*.dist-info/METADATA")):
        metadata = BytesParser().parsebytes(metadata_file.read_bytes())
        name = metadata.get("Name", metadata_file.parent.name)
        version = metadata.get("Version", "unknown")
        license_name = metadata.get("License-Expression") or metadata.get("License") or "See bundled license files"
        rows.append((name, version, " ".join(license_name.split())))
    lines.extend(("| Distribution | Version | License metadata |", "| --- | --- | --- |"))
    lines.extend(f"| {name} | {version} | {license_name} |" for name, version, license_name in rows)
    lines.append("")
    return "\n".join(lines)


def prepare(
    root: Path,
    payload: Path,
    *,
    python_base: Path,
    site_packages: Path,
    model_cache: Path | None = None,
) -> dict:
    """Copy the locked Chatterbox runtime into an export directory.

    ``root`` supplies the service source, recorded voice manifest and model
    cache. ``python_base`` and ``site_packages`` come from
    :func:`resolve_environment`. ``payload`` is the Windows export directory.
    Returns a receipt and raises ``OSError`` or ``ValueError`` when a pinned
    input is missing or a copy fails its SHA-256 check.
    """
    service_source = root / "services" / "tts"
    voices_source = service_source / "voices"
    manifest_path = root / "lore" / "zero" / "voice-manifest.json"
    model_cache = model_cache or root / "models" / "hf"
    if not (python_base / "python.exe").is_file():
        raise FileNotFoundError(f"CPython python.exe is missing from {python_base}")
    if not (python_base / "LICENSE.txt").is_file():
        raise FileNotFoundError(f"CPython LICENSE.txt is missing from {python_base}")
    if not site_packages.is_dir():
        raise FileNotFoundError(f"TTS site-packages are missing: {site_packages}")

    try:
        voice_id = json.loads(manifest_path.read_text(encoding="utf-8"))["voice"]
    except (OSError, json.JSONDecodeError, KeyError, TypeError) as error:
        raise ValueError(f"Zero voice manifest is invalid: {manifest_path}") from error
    if not isinstance(voice_id, str) or not re.fullmatch(r"[a-z0-9][a-z0-9_-]{0,31}", voice_id):
        raise ValueError(f"Zero voice ID is not a safe Chatterbox name: {voice_id!r}")
    voice_source = voices_source / f"{voice_id}.wav"
    if not voice_source.is_file():
        raise FileNotFoundError(
            f"Zero voice reference {voice_id!r} is missing: {voice_source}"
        )

    repository = model_cache / "hub" / ("models--" + TTS_MODEL_REPO.replace("/", "--"))
    reference = repository / "refs" / "main"
    if not reference.is_file() or reference.read_text(encoding="utf-8").strip() != TTS_MODEL_REVISION:
        raise ValueError(
            f"Chatterbox cache is not pinned to {TTS_MODEL_REVISION}: {reference}"
        )
    snapshot = repository / "snapshots" / TTS_MODEL_REVISION
    missing_model_files = [name for name in TTS_MODEL_FILES if not (snapshot / name).is_file()]
    if missing_model_files:
        raise FileNotFoundError(
            "Chatterbox model snapshot is incomplete; missing: " + ", ".join(missing_model_files)
        )

    tts_root = payload / "tts"
    python_target = tts_root / "python"
    _copy_tree(python_base, python_target, skip_bytecode=True)
    package_target = python_target / "Lib" / "site-packages"
    package_target.mkdir(parents=True, exist_ok=True)
    _copy_tree(site_packages, package_target, skip_bytecode=True)

    service_target = payload / "services" / "tts"
    for relative in TTS_SERVICE_FILES:
        source = service_source / relative
        if not source.is_file():
            raise FileNotFoundError(f"TTS service source is missing: {source}")
        _copy_file(source, service_target / relative)
    voice_target = service_target / "voices" / f"{voice_id}.wav"
    _copy_file(voice_source, voice_target)

    cache_target = tts_root / "models" / "hf"
    target_repository = cache_target / "hub" / repository.name
    target_snapshot = target_repository / "snapshots" / TTS_MODEL_REVISION
    model_files = []
    for name in TTS_MODEL_FILES:
        source = snapshot / name
        target = target_snapshot / name
        _copy_file(source, target)
        model_files.append({
            "name": name,
            "bytes": target.stat().st_size,
            "sha256": sha256(target),
        })
    (target_repository / "refs").mkdir(parents=True, exist_ok=True)
    target_reference = target_repository / "refs" / "main"
    target_reference.write_text(TTS_MODEL_REVISION + "\n", encoding="utf-8")

    model_info = {
        "repo_id": TTS_MODEL_REPO,
        "revision": TTS_MODEL_REVISION,
        "license": "MIT",
        "cache_root": "tts/models/hf",
        "snapshot_directory": (
            f"tts/models/hf/hub/{repository.name}/snapshots/{TTS_MODEL_REVISION}"
        ),
        "files": model_files,
    }
    model_manifest_path = tts_root / "model-manifest.json"
    model_manifest_path.write_text(json.dumps(model_info, indent=2) + "\n", encoding="utf-8")

    license_target = payload / "licenses"
    license_target.mkdir(parents=True, exist_ok=True)
    python_license = license_target / f"CPython-{TTS_PYTHON_VERSION}.txt"
    model_license = license_target / "Chatterbox-Turbo-MIT.txt"
    notices = license_target / "Chatterbox-Python-THIRD-PARTY.md"
    _copy_file(python_base / "LICENSE.txt", python_license)
    _copy_file(service_source / "WEIGHTS_LICENSE.txt", model_license)
    notices.write_text(_third_party_notice(site_packages), encoding="utf-8")

    voice_info = {
        "id": voice_id,
        "path": f"services/tts/voices/{voice_id}.wav",
        "bytes": voice_target.stat().st_size,
        "sha256": sha256(voice_target),
        "origin": "original recording by project owner; distribution cleared by owner",
    }
    runtime_info = {
        "python_version": TTS_PYTHON_VERSION,
        "executable": "tts/python/python.exe",
        "service_script": "services/tts/app.py",
        "site_packages": "tts/python/Lib/site-packages",
        "dependency_lock": "services/tts/requirements.lock.txt",
        "model": model_info,
        "voice": voice_info,
        "offline_model_loading": True,
        "licenses": [
            "licenses/CPython-3.13.12.txt",
            "licenses/Chatterbox-Turbo-MIT.txt",
            "licenses/Chatterbox-Python-THIRD-PARTY.md",
        ],
    }
    tts_manifest = tts_root / "TTS_MANIFEST.json"
    tts_manifest.write_text(json.dumps(runtime_info, indent=2) + "\n", encoding="utf-8")

    files = []
    for folder, role in (
        (tts_root, "bundled Chatterbox Python runtime and offline model"),
        (service_target, "Chatterbox service and owner-recorded voice"),
    ):
        for path in sorted(item for item in folder.rglob("*") if item.is_file()):
            files.append(_record(path, payload, role))
    for path in (python_license, model_license, notices):
        files.append(_record(path, payload, "Chatterbox and Python license notice"))

    return {
        "python": {"version": TTS_PYTHON_VERSION, "executable": "tts/python/python.exe"},
        "service": {"script": "services/tts/app.py", "listen": "127.0.0.1"},
        "model": model_info,
        "voice": voice_info,
        "offline_model_loading": True,
        "licenses": runtime_info["licenses"],
        "files": files,
    }
