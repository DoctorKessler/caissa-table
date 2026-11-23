"""Static source audit. Findings are evidence, not proof of compliance.

RULES.txt forbids reading any repository file other than ``main.py``, any data
outside its bytes, any model/network call, and any clock in search control.
A static pass narrows the space; the runtime gates still have to run.
"""

from __future__ import annotations

import ast
import sys
from typing import Any

ALLOWED_ENV = {
    "MAKEFUN_ENV_URL",
    "MAKEFUN_PROMPT_FILE",
    "MAKEFUN_TRIAL_SEED",
    "PYTHONHASHSEED",
}
CLOCK_CALLS = {
    "time.time",
    "time.perf_counter",
    "time.monotonic",
    "time.process_time",
    "datetime.datetime.now",
    "datetime.datetime.utcnow",
    "datetime.date.today",
}
BANNED_MODULES = {
    "subprocess",
    "multiprocessing",
    "socket",
    "http",
    "ftplib",
    "smtplib",
    "requests",
    "numpy",
    "chess",
    "arena",
    "forge",
    "engines",
}
SENSITIVE_CALLS = {"exec", "eval", "compile", "__import__"}


def _call_name(node: ast.AST) -> str:
    if isinstance(node, ast.Name):
        return node.id
    if isinstance(node, ast.Attribute):
        base = _call_name(node.value)
        return f"{base}.{node.attr}" if base else node.attr
    return ""


def _findings(source: str) -> tuple[list[dict[str, Any]], ast.AST | None]:
    try:
        tree = ast.parse(source)
    except SyntaxError as err:
        return ([{"severity": "fail", "code": "syntax", "detail": str(err), "line": err.lineno or 0}], None)
    out: list[dict[str, Any]] = []
    stdlib = set(sys.stdlib_module_names)

    def add(severity: str, code: str, detail: str, line: int) -> None:
        out.append({"severity": severity, "code": code, "detail": detail, "line": line})

    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                root = alias.name.split(".")[0]
                if root in BANNED_MODULES:
                    add("fail", "banned_import", alias.name, node.lineno)
                elif root not in stdlib:
                    add("fail", "non_stdlib_import", alias.name, node.lineno)
        elif isinstance(node, ast.ImportFrom):
            if node.level:
                add("fail", "relative_import", "." * node.level + (node.module or ""), node.lineno)
            elif node.module:
                root = node.module.split(".")[0]
                if root in BANNED_MODULES:
                    add("fail", "banned_import", node.module, node.lineno)
                elif root not in stdlib:
                    add("fail", "non_stdlib_import", node.module, node.lineno)
        elif isinstance(node, ast.Call):
            name = _call_name(node.func)
            if name in SENSITIVE_CALLS:
                add("fail", "dynamic_code", name, node.lineno)
            if name in {"open", "io.open", "builtins.open"}:
                detail = ast.unparse(node)[:160]
                if "MAKEFUN_PROMPT_FILE" in detail:
                    add("warn", "prompt_read", detail, node.lineno)
                else:
                    add("fail", "file_access", detail, node.lineno)
            if name in CLOCK_CALLS:
                add("fail", "clock_in_search", name, node.lineno)
            if name in {"random.random", "random.randint", "random.choice", "random.shuffle", "random.randrange"}:
                add("warn", "unseeded_random", name, node.lineno)
            if name == "random.seed":
                add("warn", "global_seed", "random.seed is process-global", node.lineno)
            if name.startswith("os.getenv") or name.startswith("os.environ.get"):
                text = ast.unparse(node)
                for key in ALLOWED_ENV:
                    if key in text:
                        break
                else:
                    add("warn", "env_read", text[:160], node.lineno)
            if name in {"urllib.request.urlopen", "urllib.request.Request"}:
                add("warn", "network", f"{name} is allowed only to MAKEFUN_ENV_URL", node.lineno)
        elif isinstance(node, ast.Attribute) and node.attr in {"__file__", "__dict__"}:
            add("warn", "introspection", node.attr, node.lineno)
    return out, tree


def audit_imports(source: str) -> list[dict[str, Any]]:
    findings, _ = _findings(source)
    return [f for f in findings if f["code"] in {"banned_import", "non_stdlib_import", "relative_import"}]


def audit_file_access(source: str) -> list[dict[str, Any]]:
    findings, _ = _findings(source)
    return [f for f in findings if f["code"] in {"file_access", "prompt_read"}]


def audit_nondeterminism(source: str) -> list[dict[str, Any]]:
    findings, _ = _findings(source)
    return [f for f in findings if f["code"] in {"clock_in_search", "unseeded_random", "global_seed"}]


def audit_source(source: str) -> dict[str, Any]:
    findings, tree = _findings(source)
    fails = [f for f in findings if f["severity"] == "fail"]
    warns = [f for f in findings if f["severity"] == "warn"]
    return {
        "ok": not fails,
        "fail": fails,
        "warn": warns,
        "lines": source.count("\n") + 1,
        "parsed": tree is not None,
        "note": "static evidence only: the runtime, protocol and size gates must also pass",
    }


__all__ = [
    "ALLOWED_ENV",
    "audit_file_access",
    "audit_imports",
    "audit_nondeterminism",
    "audit_source",
]
