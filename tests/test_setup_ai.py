"""Regression tests for the pinned llama.cpp installer.

These tests call the real ``install_llama`` function. Both ``ROOT`` and ``TOOLS``
are rebound to pytest's temporary directory, so neither the live runtime nor its
manifest is read or written.
"""

from __future__ import annotations

import hashlib
import json
import os
import zipfile
from pathlib import Path

import pytest

from scripts import setup_ai


def _write_archive(path: Path, members: dict[str, bytes]) -> dict:
    path.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_STORED) as archive:
        for name, data in members.items():
            archive.writestr(name, data)
    data = path.read_bytes()
    return {
        "url": f"https://example.invalid/{path.name}",
        "bytes": len(data),
        "sha256": hashlib.sha256(data).hexdigest(),
    }


def _isolated_installer(tmp_path: Path, monkeypatch) -> Path:
    """Point the real installer at tmp_path and forbid network/download access.

    Changing the working directory as well means even an accidental relative
    path cannot reach the live ``tools/llama.cpp`` tree.
    """
    tools = tmp_path / "tools" / "llama.cpp"

    def unexpected_download(*args, **kwargs):
        pytest.fail("install_llama attempted a download despite existing fixtures")

    monkeypatch.setattr(setup_ai, "ROOT", tmp_path)
    monkeypatch.setattr(setup_ai, "TOOLS", tools)
    monkeypatch.setattr(setup_ai, "download", unexpected_download)
    monkeypatch.chdir(tmp_path)
    return tools


def _marker_archives(tools: Path) -> dict[str, dict]:
    """Write valid archives whose extracted files are easy to detect."""
    first = tools / "llama-cuda.zip"
    first_pin = _write_archive(
        first,
        {
            "llama-server.exe": b"fake server\n",
            "from-llama.zip": b"not extracted\n",
        },
    )
    second = tools / "cudart.zip"
    second_pin = _write_archive(
        second,
        {
            "cudart64_12.dll": b"fake cudart\n",
            "from-cudart.zip": b"not extracted\n",
        },
    )
    cpu = tools / "llama-cpu.zip"
    cpu_pin = _write_archive(
        cpu,
        {
            "llama-server.exe": b"fake cpu server\n",
            "from-cpu.zip": b"not extracted\n",
        },
    )
    return {
        "llama-cuda.zip": first_pin,
        "cudart.zip": second_pin,
        "llama-cpu.zip": cpu_pin,
    }


def _assert_no_extraction(tools: Path) -> None:
    for name in (
        "from-llama.zip",
        "from-cudart.zip",
        "from-cpu.zip",
        "llama-server.exe",
        "cudart64_12.dll",
        f"cpu{os.sep}llama-server.exe",
        "manifest.json",
    ):
        assert not (tools / name).exists()


def test_install_llama_extracts_three_verified_archives(tmp_path, monkeypatch):
    tools = _isolated_installer(tmp_path, monkeypatch)
    fake_server = b"fake llama-server payload\n"
    fake_cudart = b"fake cudart payload\n"

    first = tools / "llama-cuda.zip"
    first_pin = _write_archive(
        first,
        {
            "llama-server.exe": fake_server,
            "LICENSE": b"test fixture\n",
        },
    )
    second = tools / "cudart.zip"
    second_pin = _write_archive(second, {"cudart64_12.dll": fake_cudart})
    third = tools / "llama-cpu.zip"
    third_pin = _write_archive(third, {"llama-server.exe": b"fake cpu server\n"})
    first_pin["dest"] = ""
    second_pin["dest"] = ""
    third_pin["dest"] = "cpu"

    monkeypatch.setattr(
        setup_ai,
        "LLAMA_ASSETS",
        {
            "llama-cuda.zip": first_pin,
            "cudart.zip": second_pin,
            "llama-cpu.zip": third_pin,
        },
    )

    setup_ai.install_llama(force=False)

    assert (tools / "llama-server.exe").read_bytes() == fake_server
    assert (tools / "cudart64_12.dll").read_bytes() == fake_cudart
    assert (tools / "cpu" / "llama-server.exe").read_bytes() == b"fake cpu server\n"
    assert (tools / "LICENSE").read_text(encoding="utf-8") == "test fixture\n"

    manifest = json.loads((tools / "manifest.json").read_text(encoding="utf-8"))
    expected_assets = []
    for name, pin, dest in (
        ("llama-cuda.zip", first_pin, "."),
        ("cudart.zip", second_pin, "."),
        ("llama-cpu.zip", third_pin, "cpu"),
    ):
        expected_assets.append(
            {
                "asset": name,
                "url": pin["url"],
                "bytes": pin["bytes"],
                "sha256": pin["sha256"],
                "expected_bytes": pin["bytes"],
                "expected_sha256": pin["sha256"],
                "dest": dest,
                "verified": True,
            }
        )

    assert manifest == {
        "schema": "caissa/llama-cpp/v1",
        "tag": setup_ai.LLAMA_TAG,
        "runtime": "cuda-12.4 + cpu",
        "server": str((tools / "llama-server.exe").relative_to(tmp_path)),
        "cpu_server": str((tools / "cpu" / "llama-server.exe").relative_to(tmp_path)),
        "backends": ["cuda", "cpu"],
        "verification": "size and sha256 checked before extraction",
        "assets": expected_assets,
    }


@pytest.mark.parametrize("bad_archive", ["llama-cuda.zip", "cudart.zip", "llama-cpu.zip"])
def test_install_llama_rejects_bad_hash_before_extracting_any_archive(
    tmp_path, monkeypatch, bad_archive
):
    tools = _isolated_installer(tmp_path, monkeypatch)
    pins = _marker_archives(tools)
    pins[bad_archive]["sha256"] = "0" * 64

    monkeypatch.setattr(
        setup_ai,
        "LLAMA_ASSETS",
        pins,
    )

    with pytest.raises(SystemExit, match=f"{bad_archive} sha256 mismatch"):
        setup_ai.install_llama(force=False)

    _assert_no_extraction(tools)


@pytest.mark.parametrize("bad_archive", ["llama-cuda.zip", "cudart.zip", "llama-cpu.zip"])
def test_install_llama_rejects_bad_size_before_extracting_any_archive(
    tmp_path, monkeypatch, bad_archive
):
    tools = _isolated_installer(tmp_path, monkeypatch)
    pins = _marker_archives(tools)
    pins[bad_archive]["bytes"] += 1

    monkeypatch.setattr(setup_ai, "LLAMA_ASSETS", pins)

    with pytest.raises(SystemExit, match=f"{bad_archive} size mismatch"):
        setup_ai.install_llama(force=False)

    _assert_no_extraction(tools)
