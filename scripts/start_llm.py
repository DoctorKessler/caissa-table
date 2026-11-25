"""Supervise the local llama.cpp dialogue server for development.

    python scripts/start_llm.py
    python scripts/start_llm.py --check
    python scripts/start_llm.py --backend cpu

The launcher owns the child it starts: Ctrl+C, closing the console, or the
launcher being killed terminates the server. On Windows the child is also
assigned to a job object with kill-on-close, so a forced exit cannot orphan it.

``--check`` starts a temporary server, waits for ``/health``, stops it and
reports whether the port closed.

The launcher probes the CUDA runtime for a device and falls back to the pinned CPU
runtime when none is available. The server is a separate process on loopback only.
The game never needs a cloud API key; if this process is absent the game falls
back to fact-safe canned lines.
"""

from __future__ import annotations

import argparse
import ctypes
import json
import os
import re
import signal
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "tools" / "llama.cpp"
GPU_SERVER = TOOLS / "llama-server.exe"
CPU_SERVER = TOOLS / "cpu" / "llama-server.exe"
MODEL = ROOT / "models" / "qwen3.5-4b-q4_k_m.gguf"
PID_FILE = ROOT / "tmp" / "llama-server.pid"
LOG_FILE = ROOT / "tmp" / "llama-server.log"

_CREATE_NO_WINDOW = 0x08000000
_STARTUP_FAILURE = 1


class _JobBasicLimits(ctypes.Structure):
    _fields_ = [
        ("PerProcessUserTimeLimit", ctypes.c_int64),
        ("PerJobUserTimeLimit", ctypes.c_int64),
        ("LimitFlags", ctypes.c_uint32),
        ("MinimumWorkingSetSize", ctypes.c_size_t),
        ("MaximumWorkingSetSize", ctypes.c_size_t),
        ("ActiveProcessLimit", ctypes.c_uint32),
        ("Affinity", ctypes.c_size_t),
        ("PriorityClass", ctypes.c_uint32),
        ("SchedulingClass", ctypes.c_uint32),
    ]


class _IoCounters(ctypes.Structure):
    _fields_ = [
        ("ReadOperationCount", ctypes.c_uint64),
        ("WriteOperationCount", ctypes.c_uint64),
        ("OtherOperationCount", ctypes.c_uint64),
        ("ReadTransferCount", ctypes.c_uint64),
        ("WriteTransferCount", ctypes.c_uint64),
        ("OtherTransferCount", ctypes.c_uint64),
    ]


class _JobExtendedLimits(ctypes.Structure):
    _fields_ = [
        ("BasicLimitInformation", _JobBasicLimits),
        ("IoInfo", _IoCounters),
        ("ProcessMemoryLimit", ctypes.c_size_t),
        ("JobMemoryLimit", ctypes.c_size_t),
        ("PeakProcessMemoryUsed", ctypes.c_size_t),
        ("PeakJobMemoryUsed", ctypes.c_size_t),
    ]


def _kernel32():
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.CloseHandle.restype = ctypes.c_int
    kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
    return kernel32


class _KillOnCloseJob:
    """Windows job that terminates the child when the launcher dies."""

    def __init__(self) -> None:
        self._handle: int | None = None
        if os.name != "nt":
            return
        kernel32 = _kernel32()
        kernel32.CreateJobObjectW.restype = ctypes.c_void_p
        kernel32.CreateJobObjectW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p]
        handle = kernel32.CreateJobObjectW(None, None)
        if not handle:
            return
        information = _JobExtendedLimits()
        information.BasicLimitInformation.LimitFlags = 0x00002000  # KILL_ON_JOB_CLOSE
        kernel32.SetInformationJobObject.argtypes = [
            ctypes.c_void_p,
            ctypes.c_int,
            ctypes.c_void_p,
            ctypes.c_uint32,
        ]
        if not kernel32.SetInformationJobObject(
            handle, 9, ctypes.byref(information), ctypes.sizeof(information)
        ):
            kernel32.CloseHandle(ctypes.c_void_p(handle))
            return
        self._handle = handle

    def assign(self, process: subprocess.Popen) -> bool:
        if self._handle is None:
            return False
        kernel32 = _kernel32()
        kernel32.AssignProcessToJobObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        return bool(
            kernel32.AssignProcessToJobObject(
                ctypes.c_void_p(self._handle), ctypes.c_void_p(int(process._handle))
            )
        )

    def close(self) -> None:
        if self._handle is None:
            return
        _kernel32().CloseHandle(ctypes.c_void_p(self._handle))
        self._handle = None


def _healthy(port: int, timeout: float = 2.0) -> bool:
    try:
        with urllib.request.urlopen(f"http://127.0.0.1:{port}/health", timeout=timeout) as response:
            body = json.loads(response.read().decode("utf-8"))
            return response.status == 200 and body.get("status") in {"ok", "no slot available"}
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError, OSError):
        return False


def _port_open(port: int, timeout: float = 0.3) -> bool:
    try:
        with socket.create_connection(("127.0.0.1", port), timeout=timeout):
            return True
    except OSError:
        return False


def _wait_port_closed(port: int, timeout: float) -> bool:
    deadline = time.time() + timeout
    while time.time() < deadline:
        if not _port_open(port):
            return True
        time.sleep(0.25)
    return not _port_open(port)


def _read_pid() -> int | None:
    try:
        value = int(PID_FILE.read_text(encoding="utf-8").strip())
    except (OSError, ValueError):
        return None
    return value if value > 0 else None


def _clear_pid(pid: int) -> None:
    if _read_pid() != pid:
        return
    try:
        PID_FILE.unlink()
    except OSError:
        pass


def _kill_tree(pid: int) -> None:
    if os.name == "nt":
        subprocess.run(
            ["taskkill", "/F", "/T", "/PID", str(pid)],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=_CREATE_NO_WINDOW,
            check=False,
        )
        return
    try:
        os.kill(pid, signal.SIGTERM)
    except OSError:
        pass


def _gpu_runtime_available(server: Path, timeout: float = 20.0) -> bool:
    """Ask the CUDA runtime itself whether it can see a usable device.

    This is capability measurement, not a machine-name check: a CUDA-enabled
    llama-server exits 0 and lists a device. A CPU-only machine, or one without
    a supported driver, fails the probe and is routed to the CPU runtime.
    """
    if not server.is_file():
        return False
    try:
        result = subprocess.run(
            [str(server), "--list-devices"],
            cwd=str(server.parent),
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            timeout=timeout,
            creationflags=_CREATE_NO_WINDOW if os.name == "nt" else 0,
        )
    except (OSError, subprocess.SubprocessError):
        return False
    return result.returncode == 0 and _has_device(result.stdout or "")


def _has_device(output: str) -> bool:
    # The CPU build prints "(none)"; CUDA prints e.g. "  CUDA0: NVIDIA ...".
    return any(
        re.match(r"^\s+\S+:\s+\S", line)
        for line in output.splitlines()
        if not line.lstrip().startswith("Available devices:")
    )


def select_backend(
    requested: str,
    *,
    gpu_server: Path = GPU_SERVER,
    cpu_server: Path = CPU_SERVER,
) -> str:
    """Select a runtime from measured capability; auto prefers GPU."""
    if requested == "cpu":
        if not cpu_server.is_file():
            raise SystemExit(
                f"CPU llama-server.exe not found at {cpu_server}. "
                "Run: python scripts/setup_ai.py --llama"
            )
        return "cpu"

    gpu_ready = gpu_server.is_file() and _gpu_runtime_available(gpu_server)
    if requested == "gpu":
        if not gpu_ready:
            raise SystemExit(
                f"requested GPU backend, but {gpu_server} could not see a device. "
                "Use --backend cpu or --backend auto."
            )
        return "gpu"

    if gpu_ready:
        return "gpu"
    if cpu_server.is_file():
        return "cpu"
    raise SystemExit(
        "no usable llama.cpp runtime: GPU probe failed and CPU server is missing. "
        "Run: python scripts/setup_ai.py --llama"
    )


def server_for(backend: str, *, gpu_server: Path = GPU_SERVER, cpu_server: Path = CPU_SERVER) -> Path:
    server = gpu_server if backend == "gpu" else cpu_server
    if not server.is_file():
        raise SystemExit(f"{backend} llama-server.exe not found at {server}")
    return server


def start(port: int, ctx: int, ngl: int, backend: str) -> tuple[subprocess.Popen, _KillOnCloseJob]:
    """Start an attached child and bind it to the launcher's lifetime."""
    server = server_for(backend)
    if not MODEL.is_file():
        raise SystemExit(
            f"model not found at {MODEL}. Run: python scripts/setup_ai.py --model"
        )

    LOG_FILE.parent.mkdir(parents=True, exist_ok=True)
    command = [
        str(server),
        "-m", str(MODEL),
        "-c", str(ctx),
        "-ngl", str(ngl),
        "--host", "127.0.0.1",
        "--port", str(port),
        "--jinja",
        "--parallel", "1",
        "--no-webui",
        "--no-agent",
    ]
    print(f"starting backend={backend}: " + " ".join(command), flush=True)

    job = _KillOnCloseJob()
    with LOG_FILE.open("ab") as log:
        process = subprocess.Popen(
            command,
            cwd=str(server.parent),
            stdout=log,
            stderr=subprocess.STDOUT,
            stdin=subprocess.DEVNULL,
            creationflags=_CREATE_NO_WINDOW if os.name == "nt" else 0,
            close_fds=True,
        )
    if not job.assign(process):
        print(
            "warning: could not bind the server to the kill-on-close job; "
            "Ctrl+C still stops it",
            file=sys.stderr,
            flush=True,
        )
    PID_FILE.write_text(str(process.pid), encoding="utf-8")
    return process, job


def stop(process: subprocess.Popen, job: _KillOnCloseJob) -> bool:
    """Stop the child tree and release the job; true when it is gone."""
    try:
        if process.poll() is None:
            _kill_tree(process.pid)
        process.wait(timeout=10)
        return True
    except subprocess.TimeoutExpired:
        return False
    finally:
        job.close()
        _clear_pid(process.pid)


def wait_until_ready(port: int, timeout: float) -> bool:
    deadline = time.time() + timeout
    while time.time() < deadline:
        if _healthy(port):
            return True
        time.sleep(1.0)
    return False


def _log_tail(lines: int = 12) -> str:
    if not LOG_FILE.is_file():
        return ""
    return "\n".join(LOG_FILE.read_text(encoding="utf-8", errors="replace").splitlines()[-lines:])


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description=__doc__,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--port", type=int, default=8080)
    parser.add_argument("--ctx", type=int, default=4096)
    parser.add_argument(
        "--backend",
        choices=("auto", "gpu", "cpu"),
        default="auto",
        help="runtime selection; auto probes the CUDA runtime and falls back to CPU",
    )
    parser.add_argument(
        "--ngl",
        type=int,
        default=None,
        help="GPU layers; default is 99 for GPU and 0 for CPU",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="start a temporary server, verify /health and stop it",
    )
    parser.add_argument("--timeout", type=float, default=240.0)
    args = parser.parse_args(argv)

    if _healthy(args.port):
        print(json.dumps({
            "ok": True,
            "already_running": True,
            "pid": _read_pid(),
            "url": f"http://127.0.0.1:{args.port}",
        }))
        return 0

    backend = select_backend(args.backend)
    ngl = args.ngl if args.ngl is not None else (99 if backend == "gpu" else 0)
    process, job = start(args.port, args.ctx, ngl, backend)

    try:
        if not wait_until_ready(args.port, args.timeout):
            tail = _log_tail()
            stopped = stop(process, job)
            print(json.dumps({
                "ok": False,
                "pid": process.pid,
                "backend": backend,
                "url": f"http://127.0.0.1:{args.port}",
                "log": str(LOG_FILE),
                "stopped": stopped,
                "log_tail": tail,
            }, indent=2))
            return _STARTUP_FAILURE

        if args.check:
            stopped = stop(process, job)
            closed = _wait_port_closed(args.port, 10)
            print(json.dumps({
                "ok": stopped and closed,
                "pid": process.pid,
                "backend": backend,
                "url": f"http://127.0.0.1:{args.port}",
                "model": str(MODEL),
                "log": str(LOG_FILE),
                "stopped": stopped,
                "port_closed": closed,
            }, indent=2))
            return 0 if stopped and closed else _STARTUP_FAILURE

        print(json.dumps({
            "ok": True,
            "pid": process.pid,
            "backend": backend,
            "url": f"http://127.0.0.1:{args.port}",
            "log": str(LOG_FILE),
            "supervising": True,
            "message": "Ctrl+C stops the server",
        }, indent=2), flush=True)
        while process.poll() is None:
            time.sleep(0.5)
        return 0
    except KeyboardInterrupt:
        stop(process, job)
        print(json.dumps({"ok": True, "stopped": True, "pid": process.pid}))
        return 0
    finally:
        # A server that exited on its own still has a job handle and a PID
        # record to release; stop() is safe when the child is already gone.
        stop(process, job)


if __name__ == "__main__":
    raise SystemExit(main())
