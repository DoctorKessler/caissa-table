"""Regression tests for the Windows export asset packager.

The package step must not trust size and modification time when deciding that
an existing runtime file is current; a stale DLL can match both.
"""

from __future__ import annotations

import os

from scripts import package_windows_export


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


def test_attribution_notice_names_the_scene_authors_and_licences() -> None:
    text = package_windows_export.ATTRIBUTION.read_text(encoding="utf-8")

    for author in ("Maxpath", "Phuong2647", "Kuimi3D.com", "QBX"):
        assert author in text
    assert "QBX-LIC-PIN-01" in text
    assert "Status: **closed**" in text
    assert "qbx.gumroad.com/l/qbxpap" in text
    assert "blendswap.com/blend/10986" in text
    assert "blendswap.com/blend/6958" not in text