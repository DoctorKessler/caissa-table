"""Send one command to the running Blender MCP addon and print its reply.

Purpose
    Verify the local MCP listener without going through an MCP client, and give
    future agents a typed, read-only default for checking Blender's version and
    scene state.

Inputs
    BLENDER_HOST / BLENDER_PORT   defaults 127.0.0.1 / 9876
    --command                     addon command, default ``ping``
    --params-json                 JSON object of command parameters, default {}
    --timeout                     socket timeout in seconds, default 10

Outputs
    Pretty JSON response on stdout. Exit 0 only when the addon reports
    ``status: success``; exit 2 on a protocol error; exit 1 when Blender is not
    listening.

Security
    The addon socket is loopback-only and unauthenticated. This script sends only
    the command you name. ``execute_code`` runs arbitrary Python in Blender, so
    do not use it with text you did not write, and never expose the port.

Examples
    python scripts/blender_mcp_ping.py
    python scripts/blender_mcp_ping.py --command get_addon_info
    python scripts/blender_mcp_ping.py --command get_scene_info
"""

from __future__ import annotations

import argparse
import json
import os
import socket
import sys


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", default=os.environ.get("BLENDER_HOST", "127.0.0.1"))
    parser.add_argument("--port", type=int, default=int(os.environ.get("BLENDER_PORT", "9876")))
    parser.add_argument("--command", default="ping")
    parser.add_argument("--params-json", default="{}")
    parser.add_argument("--timeout", type=float, default=10.0)
    args = parser.parse_args()

    try:
        params = json.loads(args.params_json)
    except json.JSONDecodeError as error:
        print(f"--params-json is not valid JSON: {error}", file=sys.stderr)
        return 2
    if not isinstance(params, dict):
        print("--params-json must be a JSON object", file=sys.stderr)
        return 2

    request = json.dumps({"type": args.command, "params": params}).encode("utf-8")
    buffer = b""

    try:
        with socket.create_connection((args.host, args.port), timeout=args.timeout) as sock:
            sock.settimeout(args.timeout)
            sock.sendall(request)
            while True:
                chunk = sock.recv(65536)
                if not chunk:
                    break
                buffer += chunk
                try:
                    response = json.loads(buffer.decode("utf-8"))
                    break
                except (json.JSONDecodeError, UnicodeDecodeError):
                    continue
            else:
                response = None
    except ConnectionRefusedError:
        print(
            f"Blender MCP is not listening on {args.host}:{args.port}. "
            "Open Blender and enable MCP for Blender > Connect.",
            file=sys.stderr,
        )
        return 1
    except (OSError, socket.timeout) as error:
        print(f"Blender MCP request failed: {error}", file=sys.stderr)
        return 1

    if not buffer:
        print("Blender MCP closed the connection without a reply", file=sys.stderr)
        return 2
    try:
        response = json.loads(buffer.decode("utf-8"))
    except (json.JSONDecodeError, UnicodeDecodeError) as error:
        print(f"Blender MCP returned invalid JSON: {error}", file=sys.stderr)
        return 2

    print(json.dumps(response, indent=2, sort_keys=True))
    return 0 if response.get("status") == "success" else 2


if __name__ == "__main__":
    raise SystemExit(main())
