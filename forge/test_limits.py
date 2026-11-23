"""Runtime budget: 10 s a move, 512 MB, one core. Measured, never assumed."""

from __future__ import annotations

import os
import time
from typing import Any, Sequence

from .spec import LIMITS

SAFETY_MS = 8_000  # leave margin under the 10 s cap for a slower grading host


def peak_rss_mb() -> float:
    """Peak resident set of this process, in MB."""
    if os.name == "nt":
        import ctypes
        from ctypes import wintypes

        class Counters(ctypes.Structure):
            _fields_ = [
                ("cb", wintypes.DWORD),
                ("PageFaultCount", wintypes.DWORD),
                ("PeakWorkingSetSize", ctypes.c_size_t),
                ("WorkingSetSize", ctypes.c_size_t),
                ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
                ("QuotaPagedPoolUsage", ctypes.c_size_t),
                ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
                ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
                ("PagefileUsage", ctypes.c_size_t),
                ("PeakPagefileUsage", ctypes.c_size_t),
            ]

        counters = Counters()
        counters.cb = ctypes.sizeof(Counters)
        kernel32 = ctypes.windll.kernel32
        kernel32.GetCurrentProcess.restype = ctypes.c_void_p
        process = kernel32.GetCurrentProcess()
        psapi = ctypes.windll.psapi
        psapi.GetProcessMemoryInfo.argtypes = [ctypes.c_void_p, ctypes.POINTER(Counters), wintypes.DWORD]
        psapi.GetProcessMemoryInfo.restype = wintypes.BOOL
        if psapi.GetProcessMemoryInfo(process, ctypes.byref(counters), counters.cb):
            return round(counters.PeakWorkingSetSize / (1024 * 1024), 1)
        raise OSError(ctypes.get_last_error(), "GetProcessMemoryInfo failed")
    import resource

    return round(resource.getrusage(resource.RUSAGE_SELF).ru_maxrss / 1024, 1)


def measure_move_ms(choose: Any, fens: Sequence[str], limits: dict[str, Any]) -> dict[str, Any]:
    times = []
    for fen in fens:
        t0 = time.perf_counter()
        choose(fen, (), limits)
        times.append((time.perf_counter() - t0) * 1000.0)
    times.sort()
    if not times:
        return {"moves": 0}
    return {
        "moves": len(times),
        "min_ms": round(times[0], 1),
        "median_ms": round(times[len(times) // 2], 1),
        "max_ms": round(times[-1], 1),
        "mean_ms": round(sum(times) / len(times), 1),
    }


def sandbox_budget_test(
    choose: Any,
    fens: Sequence[str],
    limits: dict[str, Any],
    move_limit_ms: int = LIMITS.move_limit_ms,
) -> dict[str, Any]:
    stats = measure_move_ms(choose, fens, limits)
    rss = peak_rss_mb()
    worst = stats.get("max_ms", 0)
    problems = []
    if worst > move_limit_ms:
        problems.append(f"worst move {worst} ms exceeds the {move_limit_ms} ms contest limit")
    elif worst > SAFETY_MS:
        problems.append(f"worst move {worst} ms is inside the {move_limit_ms} ms limit but has no safety margin")
    if rss > 512:
        problems.append(f"peak RSS {rss} MB exceeds 512 MB")
    return {
        "ok": not problems,
        "problems": problems,
        "timing": stats,
        "peak_rss_mb": rss,
        "move_limit_ms": move_limit_ms,
        "safety_ms": SAFETY_MS,
    }


__all__ = ["SAFETY_MS", "measure_move_ms", "peak_rss_mb", "sandbox_budget_test"]
