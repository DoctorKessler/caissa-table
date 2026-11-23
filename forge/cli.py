"""``forge``: build, audit, test and grade 4 KB candidates."""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any

from .audit_snapshot import audit_snapshot
from .audit_source import audit_source
from .candidates import create_candidate, pin_candidate
from .manifest import empty_manifest, write_build_manifest
from .official_grade import docker_available, grade_with_kit
from .pack import DEFAULT_KIT, estimate, measure, official_compress
from .source_builder import DEFAULT_PACKAGE, minify, render_compact, render_compact_engine, render_source
from .spec import LIMITS, ROOT, load_snapshot
from .test_limits import sandbox_budget_test
from .test_replay import replay_same_seed
from .test_rules import run_perft, run_rule_regressions

FENS = [
    "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
    "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1",
    "r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/2N2N2/PPPP1PPP/R1BQK2R w KQkq - 6 5",
    "r3k2r/p1pp1ppp/bp2pn2/8/1bPP4/2N2N2/PP2PPPP/R1BQKB1R w KQkq - 0 6",
    "8/8/8/4k3/8/4K3/4P3/8 w - - 0 1",
    "6k1/5ppp/8/8/8/8/5PPP/R5K1 w - - 0 1",
]


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="forge", description=__doc__)
    parser.add_argument("--repo", default=str(ROOT / "submission"), help="entry repository directory")
    sub = parser.add_subparsers(dest="command", required=True)

    build = sub.add_parser("build", help="render source and pack it with the official compressor")
    build.add_argument("--id", default="candidate-001")
    build.add_argument("--engine", default="defensive", choices=["defensive", "compact"])
    build.add_argument("--nodes", type=int, default=60_000)
    build.add_argument("--depth", type=int, default=6)
    build.add_argument("--no-compress", action="store_true")
    build.add_argument("--minify", action="store_true", default=True)

    sub.add_parser("audit", help="audit the committed snapshot")

    test = sub.add_parser("test", help="run the rule, budget and replay gates")
    test.add_argument("--official", action="store_true", help="also run one real practice trial")
    test.add_argument("--engine", default="compact", choices=["compact", "defensive"])
    test.add_argument("--nodes", type=int, default=25_000)
    test.add_argument("--trial", type=int, default=0)
    test.add_argument("--skip-snapshot", action="store_true")

    grade = sub.add_parser("grade", help="run the kit's grade-local")
    grade.add_argument("--driver", default="docker", choices=["docker", "process"])
    grade.add_argument("--commit", default=None)

    report = sub.add_parser("report", help="print the latest build manifest")
    report.add_argument("--id", default=None)

    args = parser.parse_args(argv)
    if args.command == "build":
        return cmd_build(args)
    if args.command == "audit":
        return cmd_audit(args)
    if args.command == "test":
        return cmd_test(args)
    if args.command == "grade":
        return cmd_grade(args)
    if args.command == "report":
        return cmd_report(args)
    return 2


def _build_dir(candidate_id: str) -> Path:
    return ROOT / "artifacts" / "builds" / candidate_id


def cmd_build(args: argparse.Namespace) -> int:
    out = _build_dir(args.id)
    out.mkdir(parents=True, exist_ok=True)
    if args.engine == "compact":
        source = render_compact(nodes=args.nodes, depth=args.depth)
        (out / "candidate.py").write_text(render_compact_engine(), encoding="utf-8")
    else:
        source = render_source(DEFAULT_PACKAGE, nodes=args.nodes, depth=args.depth)
    source_path = out / "source.py"
    source_path.write_text(source, encoding="utf-8")
    compact = minify(source)
    compact_path = out / "source.min.py"
    compact_path.write_text(compact, encoding="utf-8")
    audit = audit_source(compact)
    guess = estimate(compact)
    candidate = create_candidate(args.id, compact_path)
    repo = Path(args.repo)
    manifest = empty_manifest(args.id)
    manifest.update(
        {
            "source_sha256": candidate.source_sha256,
            "source_bytes": candidate.source_bytes,
            "python_version": "3.13",
            "search": {"kind": "fixed_nodes", "limit": args.nodes, "max_depth": args.depth},
            "features": {"quiescence": True, "king_safety": True, "bishop_pair": True},
            "estimate": guess,
            "source_audit": {"ok": audit["ok"], "fail": audit["fail"], "warn": audit["warn"]},
        }
    )
    print(f"source: {len(source)} bytes readable, {len(compact)} minified")
    print(f"estimate: {guess['lzma_bytes']} B lzma + {guess['stub_allowance']} B stub = {guess['estimated_entry_bytes']} B (UNOFFICIAL)")
    if not audit["ok"]:
        print("source audit FAILED:")
        for finding in audit["fail"]:
            print(f"  line {finding['line']}: {finding['code']}: {finding['detail']}")
    if args.no_compress:
        print("skipped official compress (--no-compress)")
        write_build_manifest(out / "manifest.json", manifest)
        return 0 if audit["ok"] else 1
    repo.mkdir(parents=True, exist_ok=True)
    engine_dst = repo / "engine.py"
    engine_dst.write_text(compact, encoding="utf-8")
    try:
        packed = official_compress(engine_dst, repo / "main.py", repo=repo, kit=DEFAULT_KIT)
    except Exception as err:  # noqa: BLE001 - report the real failure
        print(f"official compress failed: {err}")
        write_build_manifest(out / "manifest.json", manifest)
        return 1
    pin_candidate(candidate, repo / "main.py")
    manifest.update(
        {
            "packed_sha256": candidate.packed_sha256,
            "packed_bytes": candidate.packed_bytes,
            "official_packing": packed,
            "tests": {**manifest["tests"], "size": "pass" if (candidate.packed_bytes or 10**9) <= LIMITS.main_bytes else "fail"},
        }
    )
    write_build_manifest(out / "manifest.json", manifest)
    print(f"official main.py: {candidate.packed_bytes} bytes (cap {LIMITS.main_bytes}) sha256 {candidate.packed_sha256[:16]}")
    print(f"stub command: {' '.join(packed['command'])}")
    print(f"manifest: {out / 'manifest.json'}")
    return 0 if audit["ok"] and (candidate.packed_bytes or 10**9) <= LIMITS.main_bytes else 1


def cmd_audit(args: argparse.Namespace) -> int:
    result = audit_snapshot(Path(args.repo))
    authoritative = result["authoritative"]
    print(json.dumps({k: v for k, v in authoritative.items() if k != "entries"}, indent=2))
    for problem in authoritative["problems"]:
        print(f"  FAIL {problem}")
    print(f"working tree: {'ok' if result['working_tree']['ok'] else 'drift'} ({result['working_tree']['total_bytes']} B)")
    return 0 if result["ok"] else 1


def cmd_test(args: argparse.Namespace) -> int:
    if args.engine == "compact":
        from engines.compact.engine import choose
    else:
        from engines.defensive_adversarial.engine import choose

    gates: dict[str, Any] = {}
    print(f"== perft ({args.engine}) ==")
    perft = run_perft(engine=args.engine)
    gates["perft"] = perft["ok"]
    print(f"  {'pass' if perft['ok'] else 'FAIL'} ({len(perft['results'])} comparisons)")

    print("== rule regressions ==")
    rules = run_rule_regressions(engine=args.engine)
    gates["rules"] = rules["ok"]
    for row in rules["results"]:
        print(f"  {'ok  ' if row['legal'] else 'FAIL'} {row['name']:12s} {row['move'] or '(no move)'}")
    print("  note: legality only; 'best move' is never asserted here")

    print("== budget ==")
    budget = sandbox_budget_test(choose, FENS, {"nodes": args.nodes, "depth": 6})
    gates["budget"] = budget["ok"]
    print(f"  peak {budget['timing'].get('max_ms')} ms, median {budget['timing'].get('median_ms')} ms, RSS {budget['peak_rss_mb']} MB")
    for problem in budget["problems"]:
        print(f"  FAIL {problem}")

    print("== determinism ==")
    replay = replay_same_seed(FENS[:4], {"nodes": max(5_000, args.nodes // 2), "depth": 5}, engine=args.engine)
    gates["determinism"] = replay["ok"]
    print(f"  {'pass' if replay['ok'] else 'FAIL'} across hash seeds {replay['hashseeds']}")
    for problem in replay["problems"]:
        print(f"  FAIL {problem}")

    print("== source audit ==")
    source = minify(render_compact(nodes=args.nodes) if args.engine == "compact" else render_source(nodes=args.nodes))
    audit = audit_source(source)
    gates["source_audit"] = audit["ok"]
    print(f"  {'pass' if audit['ok'] else 'FAIL'}: {len(audit['fail'])} fail, {len(audit['warn'])} warn")
    for finding in audit["fail"]:
        print(f"  FAIL line {finding['line']}: {finding['code']}: {finding['detail']}")

    if not args.skip_snapshot and Path(args.repo).exists():
        print("== snapshot ==")
        snap = audit_snapshot(Path(args.repo))
        gates["snapshot"] = snap["ok"]
        print(f"  {'pass' if snap['ok'] else 'FAIL'}: {snap['authoritative']['total_bytes']} B over {snap['authoritative']['files']} files")
        for problem in snap["authoritative"]["problems"]:
            print(f"  FAIL {problem}")

    if args.official:
        print("== official trial ==")
        from .test_protocol import run_official_protocol_smoke

        main_py = Path(args.repo) / "main.py"
        if not main_py.exists():
            print("  FAIL no main.py; run forge build first")
            gates["official"] = False
        else:
            smoke = run_official_protocol_smoke(main_py, trial=args.trial)
            gates["official"] = smoke["ok"]
            print(f"  {'pass' if smoke['ok'] else 'FAIL'} elo={smoke.get('elo')} {smoke.get('error') or ''}")
    else:
        print("== official trial: skipped (--official to run) ==")

    failed = [name for name, value in gates.items() if not value]
    print("\nGATES: " + ("PASS" if not failed else "FAIL: " + ", ".join(failed)))
    return 0 if not failed else 1


def cmd_grade(args: argparse.Namespace) -> int:
    result = grade_with_kit(Path(args.repo), driver=args.driver, commit=args.commit)
    print(json.dumps({k: v for k, v in result.items() if k not in {"stdout", "stderr"}}, indent=2))
    if result.get("blocked"):
        print(f"BLOCKED: {result['reason']}")
        return 2
    print(result.get("stdout", "")[-3000:])
    print(result.get("stderr", "")[-2000:])
    return 0 if result["ok"] else 1


def cmd_report(args: argparse.Namespace) -> int:
    builds = sorted((ROOT / "artifacts" / "builds").glob("*/manifest.json"))
    if args.id:
        builds = [p for p in builds if p.parent.name == args.id]
    if not builds:
        print("no build manifests")
        return 1
    manifest = json.loads(builds[-1].read_text(encoding="utf-8"))
    print(json.dumps(manifest, indent=2))
    print(f"\nsnapshot: {json.dumps(load_snapshot().get('size'))}")
    print(f"docker available: {docker_available()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
