"""``arena``: host bots, play games, probe positions, replay and report."""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import time
from dataclasses import replace
from pathlib import Path
from typing import Any

from .metrics import standings
from .models import BotSpec, TrialResult
from .local_practice import load_local_practice, score_local_practice
from .openings import load_book, suites
from .probe import probe_position
from .ranking import official_leaderboard, score_local_games
from .referee import ContestPolicy
from .registry import DEFAULT_REGISTRY, BotRegistry
from .replay import verify_experiment
from .report import build_report
from .runner import run_schedule
from .scheduler import duel, experiment_id, gauntlet, round_robin
from .storage import DEFAULT_DB, Store
from .registry import sha256_path

ROOT = Path(__file__).resolve().parents[1]


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="arena", description=__doc__)
    parser.add_argument("--db", default=str(DEFAULT_DB))
    parser.add_argument("--registry", default=str(DEFAULT_REGISTRY))
    sub = parser.add_subparsers(dest="command", required=True)

    sub.add_parser("bots", help="list registered bots")
    sub.add_parser("book", help="list the opening suite")
    sub.add_parser("standings", help="standings from the store").add_argument("--experiment", default=None)
    sub.add_parser("experiments", help="list experiments")
    sub.add_parser("rankings", help="kit-style means over saved official trial results")

    score_p = sub.add_parser("score", help="score local games with the kit's anchored Elo formula")
    score_p.add_argument("--experiment", required=True)
    score_p.add_argument("--bot", required=True)
    score_p.add_argument(
        "--anchor",
        action="append",
        required=True,
        metavar="OPPONENT=RATING",
        help="map each local opponent ID to its house Elo anchor; repeat as needed",
    )
    score_p.add_argument("--floor", type=int, default=0)
    score_p.add_argument("--cap", type=int, default=2112)
    score_p.add_argument("--max-plies", type=int, default=200)

    local_p = sub.add_parser(
        "local-practice",
        help="play the published practice schedule against the kit's house engines locally (no official attempt)",
    )
    source_p = local_p.add_mutually_exclusive_group()
    source_p.add_argument("--bot", default="compact", help="registered arena challenger")
    source_p.add_argument(
        "--candidate-file",
        default=None,
        help="generated Python source exposing choose(); an adjacent build manifest supplies its node cap",
    )
    local_p.add_argument("--bot-id", default=None, help="label for --candidate-file (defaults to its filename)")
    local_p.add_argument("--trial", type=int, default=0, choices=(0, 1, 2))
    local_p.add_argument("--nodes", type=int, default=None, help="override the challenger's node budget")
    local_p.add_argument("--node", default="node", help="Node.js executable for the bundled house engine")

    duel_p = sub.add_parser("duel", help="play A against B")
    duel_p.add_argument("a")
    duel_p.add_argument("b")
    duel_p.add_argument("--games", type=int, default=2)
    duel_p.add_argument("--suite", default="balanced")
    duel_p.add_argument("--seed", type=int, default=0)
    duel_p.add_argument("--no-swap", action="store_true")

    rr = sub.add_parser("round-robin", help="every pair plays")
    rr.add_argument("--bots", default=None, help="comma list; default: every available bot")
    rr.add_argument("--games-per-pair", type=int, default=2)
    rr.add_argument("--suite", default="balanced")
    rr.add_argument("--seed", type=int, default=0)

    ga = sub.add_parser("gauntlet", help="one challenger against several")
    ga.add_argument("--challenger", required=True)
    ga.add_argument("--opponents", required=True)
    ga.add_argument("--games-per-pair", type=int, default=2)
    ga.add_argument("--suite", default="balanced")
    ga.add_argument("--seed", type=int, default=0)

    probe_p = sub.add_parser("probe", help="ask several bots about one position")
    probe_p.add_argument("--fen", required=True)
    probe_p.add_argument("--bots", required=True)
    probe_p.add_argument("--nodes", default="20000,100000")
    probe_p.add_argument("--depth", default=None)
    probe_p.add_argument("--oracle", default=None)
    probe_p.add_argument("--store-probe", action="store_true")

    replay_p = sub.add_parser("replay", help="replay a stored game or experiment")
    replay_p.add_argument("--game", default=None)
    replay_p.add_argument("--experiment", default=None)

    report_p = sub.add_parser("report", help="write a static HTML report")
    report_p.add_argument("--experiment", default=None)
    report_p.add_argument("--out", default=None)

    trial_p = sub.add_parser("trial", help="run a real practice trial through the official kit")
    trial_p.add_argument("--bot", default=str(ROOT / "submission" / "main.py"))
    trial_p.add_argument("--trial", type=int, default=0)
    trial_p.add_argument("--label", default=None)
    trial_p.add_argument("--timeout", type=float, default=900.0)
    trial_p.add_argument("--import", dest="do_import", action="store_true")

    serve = sub.add_parser("serve", help="run the local dashboard")
    serve.add_argument("--host", default="127.0.0.1")
    serve.add_argument("--port", type=int, default=8000)

    args = parser.parse_args(argv)
    store = Store(Path(args.db))
    registry = BotRegistry.from_yaml(Path(args.registry))

    if args.command == "bots":
        return cmd_bots(registry)
    if args.command == "book":
        return cmd_book(args.suite if hasattr(args, "suite") else "main")
    if args.command == "standings":
        return cmd_standings(store, args.experiment)
    if args.command == "experiments":
        return cmd_experiments(store)
    if args.command == "rankings":
        return cmd_rankings(store)
    if args.command == "score":
        return cmd_score(store, args)
    if args.command == "local-practice":
        return cmd_local_practice(store, registry, args)
    if args.command == "duel":
        schedule = duel(
            registry.get(args.a),
            registry.get(args.b),
            _book(args.suite),
            games=args.games,
            seed=args.seed,
            experiment_id=experiment_id(f"duel {args.a} vs {args.b}", vars(args)),
            swap_colors=not args.no_swap,
        )
        return _run(store, schedule, f"duel {args.a} vs {args.b}")
    if args.command == "round-robin":
        ids = args.bots.split(",") if args.bots else [b.id for b in registry.all() if not b.unavailable]
        bots = registry.expand(ids)
        schedule = round_robin(
            bots,
            _book(args.suite),
            games_per_pair=args.games_per_pair,
            seed=args.seed,
            experiment_id=experiment_id("round robin " + ",".join(ids), vars(args)),
        )
        return _run(store, schedule, "round robin")
    if args.command == "gauntlet":
        schedule = gauntlet(
            registry.get(args.challenger),
            registry.expand(args.opponents.split(",")),
            _book(args.suite),
            games_per_pair=args.games_per_pair,
            seed=args.seed,
            experiment_id=experiment_id("gauntlet " + args.challenger, vars(args)),
        )
        return _run(store, schedule, "gauntlet")
    if args.command == "probe":
        return cmd_probe(store, registry, args)
    if args.command == "replay":
        return cmd_replay(store, args)
    if args.command == "report":
        target = build_report(store, args.experiment, args.out)
        print(f"report: {target}")
        return 0
    if args.command == "trial":
        return cmd_trial(store, args)
    if args.command == "serve":
        import uvicorn

        from .web.app import create_app

        uvicorn.run(create_app(db_path=Path(args.db), registry_path=Path(args.registry)), host=args.host, port=args.port)
        return 0
    return 2


def _book(suite: str):
    books = suites()
    if suite not in books:
        raise SystemExit(f"unknown suite {suite!r}; have {', '.join(sorted(books))}")
    return books[suite]


def cmd_bots(registry: BotRegistry) -> int:
    print(f"{'id':18s} {'kind':16s} {'digest':12s} status")
    for bot in registry.all():
        digest = (bot.source_sha256 or "unhashed")[:12]
        status = bot.unavailable or "ready"
        print(f"{bot.id:18s} {bot.kind:16s} {digest:12s} {status}")
    return 0


def cmd_book(suite: str) -> int:
    openings = _book(suite)
    print(f"{len(openings)} openings in {suite}")
    for opening in openings:
        print(f"  {opening.id:24s} {opening.name:42s} {' '.join(opening.moves)}")
    return 0


def cmd_standings(store: Store, experiment: str | None) -> int:
    rows = standings(store.games(experiment_id=experiment, limit=100_000))
    if not rows:
        print("no games")
        return 0
    print(f"{'bot':20s} {'games':>5s} {'w':>3s} {'d':>3s} {'l':>3s} {'pts':>6s} {'score':>7s}")
    for row in rows:
        print(
            f"{row['bot']:20s} {row['games']:5d} {row['wins']:3d} {row['draws']:3d} {row['losses']:3d} "
            f"{row['points']:6.1f} {row['score_pct']:6.1f}%"
        )
    return 0


def cmd_experiments(store: Store) -> int:
    for row in store.experiments():
        print(f"{row['id']}  {row['created_utc']}  {row['games']:4d} games  {row['hypothesis']}")
    return 0


def cmd_rankings(store: Store) -> int:
    rows = official_leaderboard(store.trials())
    if not rows:
        print("no recorded trial results")
        return 0
    print(f"{'rank':>4s} {'bot':20s} {'trials':>6s} {'mean Elo':>9s} {'public':>7s} {'plays':>7s} {'mean W-D-L':>15s} {'spare':>7s}")
    for row in rows:
        if row["mean_elo"] is None:
            print(f"{'—':>4s} {row['bot']:20s} {0:6d} {'—':>9s} {'—':>7s} {'—':>7s} {'—':>15s} {'—':>7s}")
            continue
        wdl = f"{row['wins']:.2f}-{row['draws']:.2f}-{row['losses']:.2f}"
        print(
            f"{row['rank']:4d} {row['bot']:20s} {row['trials']:6d} {row['mean_elo']:9.2f} "
            f"{row['public_elo']:>7s} {100 * row['plays']:6.1f}% {wdl:>15s} {row['spare_plies']:7.1f}"
        )
        if row["unscored_trials"]:
            print(f"     ({row['unscored_trials']} unscored trial record(s) omitted from means)")
    print("Ranks use exact mean Elo; public Elo is display-rounded to three significant figures.")
    return 0


def cmd_score(store: Store, args: argparse.Namespace) -> int:
    anchors: dict[str, int] = {}
    for item in args.anchor:
        opponent, separator, value = item.partition("=")
        if not separator or not opponent:
            print(f"invalid --anchor {item!r}; expected OPPONENT=RATING", file=sys.stderr)
            return 2
        try:
            rating = int(value)
        except ValueError:
            print(f"invalid --anchor {item!r}; rating must be an integer", file=sys.stderr)
            return 2
        if opponent in anchors:
            print(f"duplicate anchor for {opponent!r}", file=sys.stderr)
            return 2
        anchors[opponent] = rating

    rows = store.games(experiment_id=args.experiment, limit=100_000, bot=args.bot)
    if not rows:
        print(f"no games for {args.bot!r} in experiment {args.experiment!r}", file=sys.stderr)
        return 1
    games = [store.game(row["id"]) for row in rows]
    try:
        scores = score_local_games(
            [game for game in games if game is not None],
            args.bot,
            anchors,
            floor_rating=args.floor,
            cap=args.cap,
            max_plies=args.max_plies,
        )
    except (KeyError, ValueError) as exc:
        print(f"cannot score local games: {exc}", file=sys.stderr)
        return 2
    print(json.dumps({
        "source": "local arena outcomes with kit Elo formula",
        "experiment": args.experiment,
        "bot": args.bot,
        "scores": scores,
    }, indent=2))
    return 0


def cmd_local_practice(store: Store, registry: BotRegistry, args: argparse.Namespace) -> int:
    candidate_build: dict[str, Any] | None = None
    try:
        if args.candidate_file:
            candidate_path = Path(args.candidate_file).resolve()
            if not candidate_path.is_file():
                raise FileNotFoundError(f"candidate source not found: {candidate_path}")
            settings: dict[str, Any] = {"nodes": 50_000}
            manifest_path = candidate_path.parent / "manifest.json"
            if manifest_path.is_file():
                manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
                node_cap = (manifest.get("search") or {}).get("limit")
                if isinstance(node_cap, int) and node_cap > 0:
                    settings["nodes"] = node_cap
                candidate_build = {
                    "id": manifest.get("id"),
                    "packed_sha256": manifest.get("packed_sha256"),
                    "manifest_sha256": sha256_path(manifest_path),
                }
            if args.nodes is not None:
                settings["nodes"] = args.nodes
            settings["function"] = "choose"
            challenger = BotSpec(
                id=args.bot_id or candidate_path.stem,
                name=args.bot_id or candidate_path.stem,
                kind="python_file",
                path=str(candidate_path),
                settings=settings,
                source_sha256=sha256_path(candidate_path),
                notes="Generated Python candidate loaded in-process for local arena play.",
            )
        else:
            challenger = registry.get(args.bot)
        if args.nodes is not None:
            if args.nodes < 1:
                raise ValueError("--nodes must be positive")
            if not args.candidate_file:
                challenger = replace(challenger, settings={**challenger.settings, "nodes": args.nodes})
        node_version = subprocess.run(
            [args.node, "--version"], capture_output=True, text=True, check=True, timeout=10
        ).stdout.strip()
        practice = load_local_practice(challenger, args.trial, node=args.node)
    except (KeyError, OSError, subprocess.SubprocessError, ValueError) as exc:
        print(f"cannot prepare local practice: {exc}", file=sys.stderr)
        return 2

    schedule = practice.schedule
    if not schedule.games:
        print("empty local practice schedule", file=sys.stderr)
        return 1
    hypothesis = f"local kit practice trial {args.trial}: {challenger.id} vs exact house engines"
    local_anchors = {
        str(game.tags["opponent"]): practice.anchors[str(game.tags["opponent"])]
        for game in schedule.games
    }
    config = {
        "kind": schedule.kind,
        "source": "local kit reproduction; no official trial submitted",
        "trial": args.trial,
        "challenger": challenger.id,
        "challenger_version": challenger.version,
        "challenger_settings": dict(challenger.settings),
        "candidate_build": candidate_build,
        "kit_bundle_sha256": practice.bundle_sha256,
        "gauntlet_sha256": practice.gauntlet_sha256,
        "reference_sha256": practice.reference_sha256,
        "node_version": node_version,
        "anchors": local_anchors,
    }
    started = time.monotonic()
    print(f"local practice trial-{args.trial}: {len(schedule.games)} games; Node {node_version}; no official attempt")

    def progress(i: int, total: int, record: Any) -> None:
        opponent = record.black if record.white == challenger.id else record.white
        error = f" ERROR {record.error}" if record.error else ""
        print(f"[{i:2d}/{total}] vs {opponent:14s} {record.result:7s} {record.termination:20s} {record.plies:3d} plies{error}")

    exp_id, records = run_schedule(
        schedule,
        store,
        hypothesis,
        config=config,
        progress=progress,
        policy=practice.policy,
    )
    games = [
        game for row in store.games(experiment_id=exp_id, limit=100_000, bot=challenger.id)
        if (game := store.game(row["id"])) is not None
    ]
    scores = score_local_games(
        games,
        challenger.id,
        local_anchors,
        floor_rating=practice.elo_floor,
        cap=practice.elo_cap,
        max_plies=practice.policy.max_plies,
    )
    kit_scores: dict[str, Any] | None = None
    kit_error: str | None = None
    try:
        kit_scores = score_local_practice(practice, schedule, records, node=args.node)
    except (OSError, subprocess.SubprocessError, ValueError) as exc:
        kit_error = f"kit scorer could not validate the games: {exc}"
    if kit_scores is not None:
        fields = ("elo", "working", "wins", "draws", "losses", "spare_plies")
        differences = {
            field: (scores.get(field), kit_scores.get(field))
            for field in fields
            if scores.get(field) != kit_scores.get(field)
        }
        if differences:
            kit_error = f"local and kit scores disagree: {differences}"
    report = build_report(store, exp_id)
    artifact = ROOT / "artifacts" / "local-practice" / f"{exp_id}.json"
    artifact.parent.mkdir(parents=True, exist_ok=True)
    artifact.write_text(json.dumps({
        "schema": "arena/local-practice/v1",
        "experiment": exp_id,
        "config": config,
        "scores": scores,
        "kit_scores": kit_scores,
        "kit_scorer_error": kit_error,
        "duration_s": round(time.monotonic() - started, 1),
        "games": [{
            "id": record.game_id,
            "opponent": record.black if record.white == challenger.id else record.white,
            "result": record.result,
            "termination": record.termination,
            "plies": record.plies,
            "error": record.error,
        } for record in records],
    }, indent=2) + "\n", encoding="utf-8")
    print(f"local kit-formula score: {scores['elo']} Elo ({scores['wins']}W {scores['draws']}D {scores['losses']}L)")
    if kit_scores is not None:
        print(
            f"kit scorer: {kit_scores['elo']} Elo "
            f"({kit_scores['wins']}W {kit_scores['draws']}D {kit_scores['losses']}L, "
            f"working {kit_scores['working']}, spare {kit_scores['spare_plies']})"
        )
    if kit_error:
        print(f"kit scorer: ERROR {kit_error}", file=sys.stderr)
    print(f"experiment: {exp_id}; record: {artifact.relative_to(ROOT)}; report: {report}")
    return 0 if all(record.error is None for record in records) and kit_error is None else 1


def _run(store: Store, schedule, hypothesis: str) -> int:
    if not schedule.games:
        print("empty schedule")
        return 1
    print(f"{hypothesis}: {len(schedule.games)} games, experiment {schedule.games[0].experiment_id}")

    def progress(i: int, total: int, record: Any) -> None:
        error = f" ERROR {record.error}" if record.error else ""
        print(
            f"[{i:3d}/{total}] {record.white:16s} vs {record.black:16s} "
            f"{record.opening_id:22s} {record.result:7s} {record.termination:12s} {record.plies:3d} plies{error}"
        )

    exp_id, records = run_schedule(
        schedule,
        store,
        hypothesis,
        config={"kind": schedule.kind, "seed": schedule.games[0].seed},
        progress=progress,
    )
    report = build_report(store, exp_id)
    print(f"\nstandings for {exp_id}:")
    cmd_standings(store, exp_id)
    print(f"report: {report}")
    errors = [r for r in records if r.error]
    return 0 if not errors else 1


def cmd_probe(store: Store, registry: BotRegistry, args: argparse.Namespace) -> int:
    bots = registry.expand(args.bots.split(","))
    if args.depth:
        limits = [{"depth": int(d)} for d in args.depth.split(",")]
    else:
        limits = [{"nodes": int(n)} for n in args.nodes.split(",")]
    oracle = registry.get(args.oracle) if args.oracle else None
    result = probe_position(args.fen, bots, limits, oracle=oracle, oracle_limits={"depth": 5})
    print(f"{result['fen']}  ({result['side_to_move']} to move, {result['legal_count']} legal)")
    if result.get("oracle"):
        print(f"oracle: {result['oracle'].get('move')} score {result['oracle'].get('score_cp')}")
        print(f"agreement: {result['oracle_agreement_pct']}%")
    for row in result["results"]:
        if row.get("error"):
            print(f"  {row['bot']:16s} ERROR {row['error']}: {row.get('detail','')}")
        else:
            print(
                f"  {row['bot']:16s} {row['move']:6s} nodes={row.get('nodes')} "
                f"score={row.get('score_cp')} {row.get('elapsed_ms')}ms"
            )
    if args.store_probe:
        import hashlib

        probe_id = hashlib.sha256(args.fen.encode()).hexdigest()[:16]
        store.save_probe(probe_id, args.fen, "cli probe", "manual", result["results"])
        print(f"stored probe {probe_id}")
    return 0


def cmd_replay(store: Store, args: argparse.Namespace) -> int:
    from .replay import replay_game

    if args.game:
        row = store.game(args.game)
        if row is None:
            print(f"no game {args.game}")
            return 1
        result = replay_game(row)
        print(json.dumps(result, indent=2))
        return 0 if result["ok"] else 1
    result = verify_experiment(store, args.experiment)
    print(f"{result['ok']}/{result['games']} games replay exactly")
    for failure in result["failures"]:
        print(json.dumps(failure, indent=2))
    return 0 if not result["failures"] else 1


def cmd_trial(store: Store, args: argparse.Namespace) -> int:
    from .adapters.official_env import import_trial, run_trial

    result: TrialResult = run_trial(
        Path(args.bot), trial=args.trial, label=args.label, timeout_s=args.timeout
    )
    print(result.summary())
    if result.error:
        print(f"  {result.error}")
    if result.games:
        for record in result.games:
            print(f"  game {record.game_id}: {record.result} {record.termination} {record.plies} plies")
    if result.games:
        target = ROOT / "artifacts" / "trials" / f"{result.instance}-{args.label or Path(args.bot).stem}.json"
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(
            json.dumps(
                {
                    "bot": result.bot,
                    "instance": result.instance,
                    "label": args.label,
                    "trial": args.trial,
                    "duration_s": result.duration_s,
                    "elo": result.elo,
                    "scores": result.scores,
                    "error": result.error,
                    "games": [
                        {
                            "game": g.game_id,
                            "result": g.result,
                            "termination": g.termination,
                            "plies": g.plies,
                        }
                        for g in result.games
                    ],
                },
                indent=2,
            )
            + "\n",
            encoding="utf-8",
        )
        print(f"trial record: {target.relative_to(ROOT)}")
    if args.do_import and result.games:
        exp = import_trial(store, result)
        print(f"imported as {exp}")
    return 0 if result.error is None else 1


if __name__ == "__main__":
    raise SystemExit(main())
