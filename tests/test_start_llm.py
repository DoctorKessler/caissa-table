"""Runtime-selection tests for the llama.cpp launcher.

The device parser is exercised with the exact shapes the pinned CUDA and CPU
builds print, then backend selection is tested without starting a model.
"""

from __future__ import annotations

from pathlib import Path

import pytest

from scripts import start_llm


def _servers(tmp_path: Path) -> tuple[Path, Path]:
    gpu = tmp_path / "llama-server.exe"
    cpu = tmp_path / "cpu" / "llama-server.exe"
    gpu.write_bytes(b"gpu")
    cpu.parent.mkdir(parents=True)
    cpu.write_bytes(b"cpu")
    return gpu, cpu


def test_has_device_distinguishes_cuda_from_cpu_listing():
    assert start_llm._has_device("Available devices:\n  CUDA0: NVIDIA GeForce RTX 4070 Ti (12281 MiB, 11058 MiB free)\n")
    assert not start_llm._has_device("Available devices:\n  (none)\n")
    assert not start_llm._has_device("")


def test_auto_selects_gpu_when_cuda_runtime_sees_a_device(tmp_path, monkeypatch):
    gpu, cpu = _servers(tmp_path)
    monkeypatch.setattr(start_llm, "_gpu_runtime_available", lambda server: True)
    assert start_llm.select_backend("auto", gpu_server=gpu, cpu_server=cpu) == "gpu"


def test_auto_falls_back_to_cpu_when_cuda_probe_fails(tmp_path, monkeypatch):
    gpu, cpu = _servers(tmp_path)
    monkeypatch.setattr(start_llm, "_gpu_runtime_available", lambda server: False)
    assert start_llm.select_backend("auto", gpu_server=gpu, cpu_server=cpu) == "cpu"


def test_forced_cpu_does_not_require_a_gpu_runtime(tmp_path, monkeypatch):
    _, cpu = _servers(tmp_path)
    monkeypatch.setattr(
        start_llm,
        "_gpu_runtime_available",
        lambda server: pytest.fail("forced CPU must not probe the GPU"),
    )
    assert start_llm.select_backend("cpu", gpu_server=tmp_path / "missing.exe", cpu_server=cpu) == "cpu"


def test_forced_gpu_fails_loudly_when_the_probe_is_empty(tmp_path, monkeypatch):
    gpu, cpu = _servers(tmp_path)
    monkeypatch.setattr(start_llm, "_gpu_runtime_available", lambda server: False)
    with pytest.raises(SystemExit, match="requested GPU backend"):
        start_llm.select_backend("gpu", gpu_server=gpu, cpu_server=cpu)


def test_auto_fails_when_neither_runtime_is_available(tmp_path, monkeypatch):
    monkeypatch.setattr(start_llm, "_gpu_runtime_available", lambda server: False)
    with pytest.raises(SystemExit, match="no usable llama.cpp runtime"):
        start_llm.select_backend(
            "auto",
            gpu_server=tmp_path / "missing-gpu.exe",
            cpu_server=tmp_path / "missing-cpu.exe",
        )


def test_server_for_uses_the_separate_cpu_tree(tmp_path):
    gpu, cpu = _servers(tmp_path)
    assert start_llm.server_for("gpu", gpu_server=gpu, cpu_server=cpu) == gpu
    assert start_llm.server_for("cpu", gpu_server=gpu, cpu_server=cpu) == cpu
