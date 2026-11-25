"""Start the local llama.cpp dialogue server or check that it is ready.

    python scripts/start_llm.py --check
    python scripts/start_llm.py --port 8080 --ctx 4096
    python scripts/start_llm.py --backend cpu --check

The launcher probes the CUDA runtime for a device and falls back to the pinned CPU
runtime when none is available. The server is a separate process on loopback only.
The game never needs a cloud API key; if this process is absent the game falls
back to fact-safe canned lines.
"""

from __future__ import annotations

import argparse
import json
import os
import re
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


def _healthy(port: int, timeout: float = 2.0) -> bool:
    try:
        with urllib.request.urlopen(f"http://127.0.0.1:{port}/health", timeout=timeout) as response:
            body = json.loads(response.read().decode("utf-8"))
            return response.status == 200 and body.get("status") in {"ok", "no slot available"}
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError, OSError):
        return False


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
            creationflags=0x08000000 if os.name == "nt" else 0,  # CREATE_NO_WINDOW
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


def start(port: int, ctx: int, ngl: int, backend: str) -> subprocess.Popen:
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

    flags = 0
    if os.name == "nt":
        flags = 0x00000008 | 0x00000200  # DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP

    with LOG_FILE.open("ab") as log:
        process = subprocess.Popen(
            command,
            cwd=str(server.parent),
            stdout=log,
            stderr=subprocess.STDOUT,
            stdin=subprocess.DEVNULL,
            creationflags=flags,
            close_fds=True,
        )
    PID_FILE.write_text(str(process.pid), encoding="utf-8")
    return process


def wait_until_ready(port: int, timeout: float) -> bool:
    deadline = time.time() + timeout
    while time.time() < deadline:
        if _healthy(port):
            return True
        time.sleep(1.0)
    return False


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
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
    parser.add_argument("--check", action="store_true", help="wait for /health and exit 0/1")
    parser.add_argument("--timeout", type=float, default=240.0)
    args = parser.parse_args(argv)

    if _healthy(args.port):
        print(json.dumps({"ok": True, "already_running": True, "url": f"http://127.0.0.1:{args.port}"}))
        return 0

    backend = select_backend(args.backend)
    ngl = args.ngl if args.ngl is not None else (99 if backend == "gpu" else 0)
    process = start(args.port, args.ctx, ngl, backend)

    if args.check:
        ok = wait_until_ready(args.port, args.timeout)
        tail = ""
        if LOG_FILE.is_file():
            tail = "\n".join(LOG_FILE.read_text(encoding="utf-8", errors="replace").splitlines()[-12:])
        print(json.dumps({
            "ok": ok,
            "pid": process.pid,
            "backend": backend,
            "url": f"http://127.0.0.1:{args.port}",
            "model": str(MODEL),
            "log": str(LOG_FILE),
            "log_tail": tail if not ok else "",
        }, indent=2))
        return 0 if ok else 1

    print(json.dumps({
        "ok": True,
        "pid": process.pid,
        "backend": backend,
        "url": f"http://127.0.0.1:{args.port}",
        "log": str(LOG_FILE),
    }, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
