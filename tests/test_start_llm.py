"""Tests for the llama.cpp launcher: runtime selection, cleanup and --check.

The device parser is exercised with the exact shapes the pinned CUDA and CPU
builds print, backend selection is tested without starting a model, and the
health-check paths are driven with fakes.
"""

from __future__ import annotations

import json
import os
import subprocess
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


def test_stop_releases_job_and_pid_for_an_already_exited_child(tmp_path, monkeypatch):
    pid_file = tmp_path / "llama-server.pid"
    pid_file.write_text("8056", encoding="utf-8")
    monkeypatch.setattr(start_llm, "PID_FILE", pid_file)
    killed = []
    monkeypatch.setattr(start_llm, "_kill_tree", lambda pid: killed.append(pid))

    class ExitedChild:
        pid = 8056

        def poll(self):
            return 0

        def wait(self, timeout):
            return 0

    class Job:
        closed = False

        def close(self):
            self.closed = True

    job = Job()
    assert start_llm.stop(ExitedChild(), job) is True
    assert job.closed
    assert not pid_file.exists()
    assert killed == []


def test_check_reports_a_healthy_server_without_starting(monkeypatch, capsys):
    monkeypatch.setattr(start_llm, "_healthy", lambda port: True)
    monkeypatch.setattr(start_llm, "_read_pid", lambda: 1234)
    monkeypatch.setattr(
        start_llm,
        "start",
        lambda *args, **kwargs: pytest.fail("a healthy server must not be restarted"),
    )

    assert start_llm.main(["--check"]) == 0

    payload = json.loads(capsys.readouterr().out)
    assert payload["already_running"] is True
    assert payload["pid"] == 1234


def test_check_starts_and_stops_a_temporary_server(monkeypatch, capsys):
    events = []

    class Child:
        pid = 4321

    class Job:
        def close(self):
            events.append("job_closed")

    child = Child()
    job = Job()
    monkeypatch.setattr(start_llm, "_healthy", lambda port: False)
    monkeypatch.setattr(start_llm, "select_backend", lambda backend: "cpu")
    monkeypatch.setattr(start_llm, "start", lambda *args, **kwargs: (child, job))
    monkeypatch.setattr(start_llm, "wait_until_ready", lambda port, timeout: True)
    monkeypatch.setattr(
        start_llm,
        "stop",
        lambda process, job: events.append("stopped") or True,
    )
    monkeypatch.setattr(start_llm, "_wait_port_closed", lambda port, timeout: True)

    assert start_llm.main(["--check"]) == 0

    payload = json.loads(capsys.readouterr().out)
    assert payload["stopped"] is True
    assert payload["port_closed"] is True
    assert "stopped" in events


@pytest.mark.skipif(os.name != "nt", reason="Windows job objects")
def test_kill_on_close_job_terminates_a_real_child():
    job = start_llm._KillOnCloseJob()
    child = subprocess.Popen(
        ["cmd.exe", "/c", "ping", "-n", "60", "127.0.0.1"],
        creationflags=0x08000000,  # CREATE_NO_WINDOW
    )

    try:
        assert job.assign(child)
        job.close()
        assert child.wait(timeout=5) is not None
    finally:
        job.close()
        if child.poll() is None:
            child.kill()
            child.wait(timeout=5)
