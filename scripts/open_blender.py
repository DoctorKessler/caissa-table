"""Open the workspace Blender staging file in the GUI.

Purpose
    Start the installed Blender 5.2 with ``blender/caissa_table.blend`` already
    loaded, or reuse the Blender process that already owns the MCP listener.
    Reusing the owner avoids a second Blender process that cannot bind port 9876.

Inputs
    BLENDER_PATH                  optional executable override; defaults to 5.2
    BLENDER_PROJECT               optional .blend override; defaults to staging
    BLENDER_HOST / BLENDER_PORT   MCP listener; defaults 127.0.0.1 / 9876
    --print-only                  print the plan without launching or switching

Outputs
    The launched process id on a fresh launch, or a clear statement of what the
    existing MCP owner is doing. Exits 0 when the project is already open, was
    opened in the existing instance, or a fresh launch was started.

Failure modes
    Missing Blender or .blend, an occupied non-MCP port, an MCP probe that does
    not answer, a refused switch because Blender has unsaved changes, or an OS
    refusal to start the process. The script never saves or discards Blender
    data and never selects a second listener.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import socket
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_BLENDER = r"C:/Program Files/Blender Foundation/Blender 5.2/blender.exe"
DEFAULT_PROJECT = ROOT / "blender" / "caissa_table.blend"

SCENE_STATE_CODE = """\
import bpy, json, os
print(json.dumps({
    "filepath": bpy.data.filepath,
    "is_dirty": bool(bpy.data.is_dirty),
    "is_saved": bool(bpy.data.is_saved),
    "scene": bpy.context.scene.name,
    "pid": os.getpid(),
}))
"""


class MCPError(RuntimeError):
    """The MCP endpoint exists but cannot answer a usable Blender command."""


def _read_response(sock: socket.socket) -> dict:
    buffer = b""
    while True:
        chunk = sock.recv(65536)
        if not chunk:
            raise MCPError("MCP closed the connection without a complete JSON reply")
        buffer += chunk
        try:
            response = json.loads(buffer.decode("utf-8"))
        except (json.JSONDecodeError, UnicodeDecodeError):
            continue
        if not isinstance(response, dict):
            raise MCPError("MCP returned JSON that is not an object")
        return response


def _mcp_request(
    host: str,
    port: int,
    command: str,
    params: dict | None = None,
    *,
    timeout: float = 5.0,
) -> dict:
    request = json.dumps({"type": command, "params": params or {}}).encode("utf-8")
    with socket.create_connection((host, port), timeout=timeout) as sock:
        sock.settimeout(timeout)
        sock.sendall(request)
        response = _read_response(sock)

    if response.get("status") != "success":
        error = response.get("error") or response.get("message") or response
        raise MCPError(f"MCP command {command!r} failed: {error}")
    return response


def _probe_existing(host: str, port: int) -> dict | None:
    """Return the addon handshake, or None when nothing is listening."""
    try:
        response = _mcp_request(host, port, "get_addon_info", timeout=2.5)
    except ConnectionRefusedError:
        return None
    except OSError as error:
        if getattr(error, "winerror", None) == 10061:
            return None
        raise MCPError(f"cannot probe {host}:{port}: {error}") from error

    result = response.get("result")
    if not isinstance(result, dict):
        raise MCPError(f"{host}:{port} is not the MCP for Blender addon")
    if result.get("name") != "MCP for Blender":
        raise MCPError(f"{host}:{port} is occupied by {result.get('name')!r}, not MCP for Blender")
    if not isinstance(result.get("protocol_version"), int):
        raise MCPError(f"{host}:{port} did not report an MCP protocol version")
    return result


def _scene_state(host: str, port: int) -> dict:
    try:
        response = _mcp_request(host, port, "execute_code", {"code": SCENE_STATE_CODE})
    except OSError as error:
        raise MCPError(f"could not query the existing Blender: {error}") from error
    result = response.get("result")
    raw = result.get("result") if isinstance(result, dict) else None
    if not isinstance(raw, str) or not raw.strip():
        raise MCPError("existing Blender did not return its file/dirty state")

    # The addon returns print() output as a string; use its last JSON line.
    try:
        state = json.loads(raw.strip().splitlines()[-1])
    except (json.JSONDecodeError, IndexError) as error:
        raise MCPError(f"existing Blender returned unreadable scene state: {raw!r}") from error
    if not isinstance(state, dict):
        raise MCPError("existing Blender returned a non-object scene state")
    return state


def _same_project(current: str, project: Path) -> bool:
    if not current:
        return False
    try:
        current_path = Path(current).resolve()
        return os.path.normcase(str(current_path)) == os.path.normcase(str(project.resolve()))
    except OSError:
        return os.path.normcase(os.path.abspath(current)) == os.path.normcase(
            os.path.abspath(str(project))
        )


def _open_in_existing(host: str, port: int, project: Path) -> dict:
    code = (
        "import bpy, json\n"
        f"result = bpy.ops.wm.open_mainfile(filepath={str(project)!r})\n"
        "print(json.dumps({'result': sorted(result)}))\n"
    )
    try:
        response = _mcp_request(host, port, "execute_code", {"code": code}, timeout=60.0)
    except OSError as error:
        raise MCPError(f"could not ask Blender to open the project: {error}") from error
    result = response.get("result")
    raw = result.get("result") if isinstance(result, dict) else None
    if not isinstance(raw, str) or "FINISHED" not in raw:
        raise MCPError(f"Blender did not finish opening the project: {raw!r}")

    state = _scene_state(host, port)
    if not _same_project(str(state.get("filepath") or ""), project):
        raise MCPError(
            "Blender returned from opening the file but does not report the project as current"
        )
    return state


def _print_safe_switch(host: str, port: int, project: Path, state: dict) -> None:
    current = str(state.get("filepath") or "").strip()
    location = current or "an unsaved/untitled scene"
    print(
        f"Blender already owns {host}:{port} (pid {state.get('pid', 'unknown')}) "
        f"and has unsaved changes in {location}.",
        file=sys.stderr,
    )
    print("Refusing to open the project and discard that work.", file=sys.stderr)
    print("Safe switch procedure:", file=sys.stderr)
    print("  1. Switch to the running Blender window.", file=sys.stderr)
    print("  2. Save the current scene with Ctrl+S, or use File > Save As", file=sys.stderr)
    print("     to write a separate copy (keep the original if it must not change).", file=sys.stderr)
    print("  3. Confirm the title bar no longer shows an unsaved-change marker.", file=sys.stderr)
    print("  4. Re-run: python scripts/open_blender.py", file=sys.stderr)
    print(f"     It will open {project} in this same Blender process.", file=sys.stderr)


def _handle_existing(
    host: str, port: int, project: Path, state: dict, *, print_only: bool
) -> int:
    current = str(state.get("filepath") or "").strip()
    dirty = bool(state.get("is_dirty"))
    scene = str(state.get("scene") or "unknown")
    pid = state.get("pid", "unknown")
    print(f"Blender MCP already owns {host}:{port} (pid {pid}); reusing it.")
    print(f"Current scene: {scene} [{current or 'untitled'}]")

    if _same_project(current, project):
        if dirty:
            print(
                "The project is already open but has unsaved changes. "
                "Save it with Ctrl+S; no second Blender was started."
            )
        else:
            print("The project is already open; no second Blender was started.")
        return 0

    if dirty:
        _print_safe_switch(host, port, project, state)
        return 0 if print_only else 1

    if print_only:
        print(f"Would open {project} in the existing Blender process.")
        return 0

    try:
        new_state = _open_in_existing(host, port, project)
    except MCPError as error:
        print(f"Could not open the project in the existing Blender: {error}", file=sys.stderr)
        print(
            "The existing Blender was left running. Open the file with File > Open "
            "after saving any work, or stop that Blender and re-run this script.",
            file=sys.stderr,
        )
        return 1

    print(
        f"Opened {project} in the existing Blender (pid {new_state.get('pid', pid)}); "
        "no second listener was started."
    )
    return 0


def _resolve_blender(value: str) -> Path | None:
    path = Path(value)
    if path.is_file():
        return path
    found = shutil.which(value)
    return Path(found) if found else None


def _resolve_project() -> Path:
    project_value = os.environ.get("BLENDER_PROJECT")
    project = Path(project_value).expanduser() if project_value else DEFAULT_PROJECT
    if not project.is_absolute():
        project = ROOT / project
    return project


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--print-only", action="store_true")
    args = parser.parse_args()

    host = os.environ.get("BLENDER_HOST", "127.0.0.1")
    try:
        port = int(os.environ.get("BLENDER_PORT", "9876"))
    except ValueError:
        print("BLENDER_PORT must be an integer.", file=sys.stderr)
        return 1

    project = _resolve_project()
    if not project.is_file():
        print(
            f"Blender project not found: {project}\n"
            "Create it with:\n"
            '  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" '
            "--background --factory-startup --python scripts/setup_blender_project.py",
            file=sys.stderr,
        )
        return 1

    try:
        existing = _probe_existing(host, port)
    except MCPError as error:
        print(f"Blender MCP probe failed: {error}", file=sys.stderr)
        print(
            "Refusing to start a second Blender on this port; close or finish the "
            "process that owns it, then re-run this script.",
            file=sys.stderr,
        )
        return 1

    if existing is not None:
        try:
            state = _scene_state(host, port)
        except MCPError as error:
            print(f"Existing Blender did not answer a scene-state request: {error}", file=sys.stderr)
            print(
                "Refusing to start a second Blender on this port; use the existing "
                "Blender window or stop it, then re-run.",
                file=sys.stderr,
            )
            return 1
        return _handle_existing(host, port, project, state, print_only=args.print_only)

    blender_value = os.environ.get("BLENDER_PATH", DEFAULT_BLENDER)
    blender = _resolve_blender(blender_value)
    if blender is None:
        print(
            f"Blender not found at {blender_value!r}. Set BLENDER_PATH to blender.exe.",
            file=sys.stderr,
        )
        return 1

    command = [str(blender), str(project)]
    if args.print_only:
        print(subprocess.list2cmdline(command))
        return 0

    process = subprocess.Popen(command, cwd=str(ROOT))
    print(f"Blender {process.pid}: {project}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
