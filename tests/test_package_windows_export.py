"""Regression tests for the Windows export asset packager.

The package step must not trust size and modification time when deciding that
an existing runtime file is current; a stale DLL can match both.
"""

from __future__ import annotations

import os

from scripts import package_windows_export
from rating.pools import load_pools


def test_same_size_same_mtime_stale_runtime_dll_is_replaced(tmp_path):
    source = tmp_path / "source" / "ggml-cuda.dll"
    target = tmp_path / "build" / "llama" / "ggml-cuda.dll"
    source.parent.mkdir(parents=True)
    target.parent.mkdir(parents=True)

    source.write_bytes(b"fresh-dll-v1")
    target.write_bytes(b"stale-dll-v1")
    stamp = 1_700_000_000_123_456_700
    os.utime(source, ns=(stamp, stamp))
    os.utime(target, ns=(stamp, stamp))

    assert source.stat().st_size == target.stat().st_size
    assert source.stat().st_mtime_ns == target.stat().st_mtime_ns

    mode = package_windows_export._copy(source, target)

    assert mode == "copy"
    assert target.read_bytes() == source.read_bytes()


def test_attribution_notice_is_copied_to_the_package_root(tmp_path) -> None:
    """The package step must put the scene notice beside the executable."""
    entry = package_windows_export._copy_attribution(tmp_path)

    target = tmp_path / "ATTRIBUTION.md"
    assert target.read_bytes() == package_windows_export.ATTRIBUTION.read_bytes()
    assert entry["path"] == "ATTRIBUTION.md"
    assert entry["bytes"] == target.stat().st_size
    assert entry["role"] == "scene asset attribution"
    assert len(entry["sha256"]) == 64


def test_attribution_notice_names_the_scene_authors_and_terms() -> None:
    text = package_windows_export.ATTRIBUTION.read_text(encoding="utf-8")

    for author in ("Maxpath", "Phuong2647", "Kuimi3D.com", "QBX"):
        assert author in text
    assert "QBX-LIC-PIN-01" in text
    assert "Permission (`QBX-LIC-PIN-01`): **closed**" in text
    assert "Yeah, man, you can use it however you'd like." in text
    assert "qbx.gumroad.com/l/qbxpap" in text
    assert "blendswap.com/blend/10986" in text
    assert "blendswap.com/blend/6958" not in text


def test_shipping_copy_detaches_a_previous_smoke_hardlink(tmp_path) -> None:
    source = tmp_path / "model.gguf"
    source.write_bytes(b"pinned")
    target = tmp_path / "export" / "model.gguf"
    target.parent.mkdir()
    os.link(source, target)

    assert package_windows_export._copy(source, target) == "copy"
    assert not os.path.samefile(source, target)
    assert target.read_bytes() == source.read_bytes()


def test_packaged_json_describes_the_same_measured_rating_pools(tmp_path) -> None:
    import json
    import yaml

    source = package_windows_export.ROOT / "config" / "rating-pools.yaml"
    target = tmp_path / "rating-pools.json"
    target.write_text(json.dumps(yaml.safe_load(source.read_text(encoding="utf-8"))),
                      encoding="utf-8")

    assert load_pools(target) == load_pools(source)


def test_zero_chatterbox_provider_uses_the_voice_from_its_manifest() -> None:
    import json
    import re

    root = package_windows_export.ROOT
    manifest = json.loads(
        (root / "lore" / "zero" / "voice-manifest.json").read_text(encoding="utf-8")
    )
    source = (root / "game" / "godot" / "src" / "GameRoot.Interaction.cs").read_text(
        encoding="utf-8"
    )
    match = re.search(r"new ChatterboxVoiceProvider\(_tts,\s*_zeroVoiceId", source)

    assert match is not None
    game_root = (root / "game" / "godot" / "src" / "GameRoot.cs").read_text(
        encoding="utf-8"
    )
    assert "_zeroVoiceId = ResolveZeroVoiceId(EngineLocator.RepositoryRoot);" in game_root
    assert 'GetProperty("voice").GetProperty("id")' in game_root
    assert manifest["voice"] == "sam"


def test_tts_payload_builder_packages_an_offline_runtime_model_and_recorded_voice(
    tmp_path,
) -> None:
    import importlib.util
    import json

    root = tmp_path / "repo"
    payload = tmp_path / "export"
    python_base = tmp_path / "cpython"
    site_packages = tmp_path / "site-packages"
    model_cache = root / "models" / "hf"
    service = root / "services" / "tts"
    voices = service / "voices"
    for directory in (python_base / "Lib", site_packages, voices):
        directory.mkdir(parents=True)
    (python_base / "python.exe").write_bytes(b"python-runtime")
    (python_base / "python313.dll").write_bytes(b"python-dll")
    (python_base / "LICENSE.txt").write_text("Python license", encoding="utf-8")
    (site_packages / "chatterbox" / "__init__.py").parent.mkdir()
    (site_packages / "chatterbox" / "__init__.py").write_text("", encoding="utf-8")
    (site_packages / "ignored.pyc").write_bytes(b"not needed")
    (service / "app.py").parent.mkdir(parents=True, exist_ok=True)
    (service / "app.py").write_text("# service", encoding="utf-8")
    (service / "README.md").write_text("TTS service", encoding="utf-8")
    (service / "pyproject.toml").write_text("[project]\nname='test'\n", encoding="utf-8")
    (service / "requirements.txt").write_text("chatterbox-tts==0.1.7\n", encoding="utf-8")
    (service / "requirements.lock.txt").write_text(
        "chatterbox-tts==0.1.7\n", encoding="utf-8"
    )
    (service / "WEIGHTS_LICENSE.txt").write_text("MIT", encoding="utf-8")
    (voices / "README.md").write_text("Owner-recorded voice", encoding="utf-8")
    (voices / "sam.wav").write_bytes(b"owner-recorded-voice")
    (voices / "unlisted.wav").write_bytes(b"not in the voice manifest")
    (root / "lore" / "zero").mkdir(parents=True)
    (root / "lore" / "zero" / "voice-manifest.json").write_text(
        json.dumps({"voice": "sam"}), encoding="utf-8"
    )

    builder_path = package_windows_export.ROOT / "scripts" / "windows_tts_runtime.py"
    assert builder_path.is_file(), "Windows TTS runtime builder must exist"
    spec = importlib.util.spec_from_file_location("windows_tts_runtime", builder_path)
    assert spec is not None
    assert spec.loader is not None
    runtime = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(runtime)

    repo_id = runtime.TTS_MODEL_REPO
    snapshot = model_cache / "hub" / ("models--" + repo_id.replace("/", "--"))
    revision = runtime.TTS_MODEL_REVISION
    (snapshot / "refs").mkdir(parents=True)
    (snapshot / "refs" / "main").write_text(revision, encoding="utf-8")
    revision_dir = snapshot / "snapshots" / revision
    revision_dir.mkdir(parents=True)
    for name in runtime.TTS_MODEL_FILES:
        (revision_dir / name).write_bytes(name.encode("utf-8"))

    manifest = runtime.prepare(
        root,
        payload,
        python_base=python_base,
        site_packages=site_packages,
        model_cache=model_cache,
    )

    assert manifest["python"]["version"] == runtime.TTS_PYTHON_VERSION
    assert (payload / "tts" / "python" / "python.exe").is_file()
    assert (payload / "tts" / "python" / "Lib" / "site-packages" / "chatterbox" / "__init__.py").is_file()
    assert not (payload / "tts" / "python" / "Lib" / "site-packages" / "ignored.pyc").exists()
    assert (payload / "services" / "tts" / "app.py").is_file()
    assert (payload / "services" / "tts" / "voices" / "sam.wav").read_bytes() == b"owner-recorded-voice"
    assert not (payload / "services" / "tts" / "voices" / "unlisted.wav").exists()
    assert manifest["model"]["revision"] == revision
    assert len(manifest["model"]["files"]) == len(runtime.TTS_MODEL_FILES)
    assert all(
        not (payload / "models" / "hf" / "hub" / ("models--" + repo_id.replace("/", "--"))
             / "snapshots" / revision / item["name"]).is_symlink()
        for item in manifest["model"]["files"]
    )
