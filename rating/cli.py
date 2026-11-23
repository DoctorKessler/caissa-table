"""``python -m rating.cli``: score verified games with Glicko-2 and print JSON.

This is the stable text interface for the game and for other agents: nothing
outside the package needs to import the rating internals.

It reads the measured pool configuration (default ``config/rating-pools.yaml``)
and writes the SQLite ledger (default ``data/rating.sqlite3``). Both defaults
resolve from the repository root, so the command behaves the same from any
working directory. Every command registers the shipped pools first if they are
missing, which makes ``record`` usable on a fresh database.

Commands
    register   show the pools and frozen opponents that will be used
    record     rate one verified result immediately as its own period, after
               inflating RD for the days since the player's last rated period
    close      apply queued results as one batch period (imports, inactivity)
    snapshot   print one player's rating, interval and provisional flag
    verify     replay the ledger and report snapshot or event-chain mismatches

Contract: one JSON object on stdout, exit status 0 on success and 1 when the
service refuses the operation. Ratings are on the in-game pool scale anchored by
calibrated bots; they are never FIDE, Lichess or chess.com ratings.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sqlite3
import sys
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Iterator

from .domain import DomainError, PlayerSnapshot, RatedMatchEvent
from .glicko2 import GlickoError
from .pools import PoolDefinition, load_pools
from .service import RatingError, RatingService, UnknownPool
from .store import RatingStore, StoreError

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_POOLS = ROOT / "config" / "rating-pools.yaml"
DEFAULT_DB = ROOT / "data" / "rating.sqlite3"
DEFAULT_POOL = "standard-rapid-v1"

SCORES = {
    "win": 1.0, "1": 1.0, "1.0": 1.0,
    "draw": 0.5, "0.5": 0.5,
    "loss": 0.0, "0": 0.0, "0.0": 0.0,
}


def _score(text: str) -> float:
    try:
        return SCORES[text.strip().lower()]
    except KeyError:
        raise argparse.ArgumentTypeError(
            "score must be win, draw, loss, 1, 0.5 or 0 - a verified game result, "
            "not an engine evaluation or a win probability"
        ) from None


def _pgn_sha256(source: Path) -> str:
    data = sys.stdin.buffer.read() if source == Path("-") else source.read_bytes()
    if not data:
        raise RatingError("the PGN is empty; a rating needs a finished game")
    return hashlib.sha256(data).hexdigest()


@contextmanager
def _service(args: argparse.Namespace) -> Iterator[tuple[RatingService, list[PoolDefinition]]]:
    definitions = load_pools(args.pools)
    available = [definition.pool.id for definition in definitions]
    requested = getattr(args, "pool", None)
    if requested is not None and requested not in available:
        raise UnknownPool(
            f"pool {requested!r} is not configured in {args.pools}; available: {available}"
        )
    service = RatingService(RatingStore(args.db))
    try:
        for definition in definitions:
            service.register_pool(definition.pool, definition.opponents)
        yield service, definitions
    finally:
        service.store.close()


def _pool_json(definition: PoolDefinition) -> dict[str, Any]:
    pool = definition.pool
    return {
        "pool_id": pool.id,
        "name": pool.name,
        "time_control": pool.time_control,
        "variant": pool.variant,
        "algorithm_version": pool.algorithm_version,
        "provisional_rating_deviation": pool.provisional_rd,
        "provisional_games": pool.provisional_games,
        "opponents": [
            {
                "opponent_id": opponent.opponent_id,
                "build_id": opponent.build_id,
                "rating": opponent.rating,
                "rating_deviation": round(opponent.deviation, 1),
                "games": opponent.games,
                "source_experiment": opponent.source_experiment,
                "protocol_version": opponent.protocol_version,
            }
            for opponent in definition.opponents
        ],
    }


def _snapshot_json(service: RatingService, snapshot: PlayerSnapshot) -> dict[str, Any]:
    low, high = snapshot.interval95
    last_inactivity_days = service.last_inactivity_days(
        snapshot.player_id, snapshot.pool_id
    )
    return {
        "player_id": snapshot.player_id,
        "pool_id": snapshot.pool_id,
        "rating": round(snapshot.rating, 1),
        "rating_deviation": round(snapshot.deviation, 1),
        "interval95": [round(low, 1), round(high, 1)],
        "volatility": round(snapshot.volatility, 6),
        "rated_games": snapshot.rated_games,
        "periods_played": snapshot.periods_played,
        "last_period_id": snapshot.last_period_id,
        "last_inactivity_days": (
            None if last_inactivity_days is None else round(last_inactivity_days, 3)
        ),
        "revision": snapshot.revision,
        "provisional": service.is_provisional(snapshot),
        "scale": "in-game glicko-2 on a bot-calibrated pool; not FIDE, Lichess or chess.com",
    }


def _cmd_register(args: argparse.Namespace) -> dict[str, Any]:
    with _service(args) as (_, definitions):
        return {
            "ok": True,
            "command": "register",
            "db": str(args.db),
            "pools": [_pool_json(definition) for definition in definitions],
        }


def _cmd_record(args: argparse.Namespace) -> dict[str, Any]:
    pgn_sha256 = args.pgn_sha256 or _pgn_sha256(args.pgn)
    completed_at = args.completed_at or datetime.now(timezone.utc).isoformat(timespec="seconds")
    with _service(args) as (service, _):
        event = RatedMatchEvent(
            match_id=args.match_id,
            pool_id=args.pool,
            player_id=args.player,
            opponent_id=args.opponent,
            score=args.score,
            termination=args.termination,
            pgn_sha256=pgn_sha256,
            completed_at=completed_at,
            eligibility_policy_version=args.eligibility_policy_version,
        )
        if args.pending:
            receipt = service.record_verified_match(event)
            return {
                "ok": True,
                "command": "record",
                "match_id": receipt.match_id,
                "pool_id": receipt.pool_id,
                "status": receipt.status,
                "pending": receipt.status == "pending",
                "period_id": None,
                "snapshot": None,
                "inactivity_days": None,
                "pgn_sha256": pgn_sha256,
            }
        result = service.rate_verified_match(event)
        return {
            "ok": True,
            "command": "record",
            "match_id": result.match_id,
            "pool_id": result.pool_id,
            "status": result.status,
            "pending": False,
            "period_id": result.period_id,
            "inactivity_days": round(result.inactivity_days, 3),
            "snapshot": _snapshot_json(service, result.snapshot),
            "pgn_sha256": pgn_sha256,
        }


def _cmd_close(args: argparse.Namespace) -> dict[str, Any]:
    with _service(args) as (service, _):
        result = service.close_period(args.pool, args.period)
        players = sorted({
            row["player_id"]
            for row in service.store.events_for_period(args.pool, args.period)
        })
        return {
            "ok": True,
            "command": "close",
            "pool_id": result.pool_id,
            "period_id": result.period_id,
            "matches_applied": result.matches_applied,
            "players_updated": result.players_updated,
            "players_inflated": result.players_inflated,
            "snapshots": [
                _snapshot_json(service, service.get_snapshot(player_id, args.pool))
                for player_id in players
            ],
        }


def _cmd_snapshot(args: argparse.Namespace) -> dict[str, Any]:
    with _service(args) as (service, _):
        return {
            "ok": True,
            "command": "snapshot",
            "snapshot": _snapshot_json(service, service.get_snapshot(args.player, args.pool)),
        }


def _cmd_verify(args: argparse.Namespace) -> dict[str, Any]:
    with _service(args) as (service, _):
        check = service.verify_ledger(args.pool)
        return {
            "ok": check.ok,
            "command": "verify",
            "pool_id": args.pool,
            "mismatches": list(check.mismatches),
        }


def _build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="python -m rating.cli",
        description=__doc__,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--db", type=Path, default=DEFAULT_DB,
                        help=f"SQLite ledger to read and write (default: {DEFAULT_DB})")
    parser.add_argument("--pools", type=Path, default=DEFAULT_POOLS,
                        help=f"measured pool configuration (default: {DEFAULT_POOLS})")
    sub = parser.add_subparsers(dest="command", required=True)

    register = sub.add_parser("register", help="register every configured pool and print it")
    register.set_defaults(handler=_cmd_register)

    record = sub.add_parser(
        "record",
        help="record one verified match and rate it immediately as its own period, "
             "inflating RD for elapsed inactivity first",
    )
    record.add_argument("--player", required=True, help="stable player id")
    record.add_argument("--opponent", required=True,
                        help="calibrated opponent id from the pool")
    record.add_argument("--score", required=True, type=_score,
                        help="win|draw|loss or 1|0.5|0")
    record.add_argument("--match-id", required=True, dest="match_id",
                        help="unique id of the finished game")
    record.add_argument("--termination", required=True,
                        help="checkmate|resignation|timeout|agreement|...")
    record.add_argument("--pool", default=DEFAULT_POOL,
                        help=f"pool id (default: {DEFAULT_POOL})")
    source = record.add_mutually_exclusive_group(required=True)
    source.add_argument("--pgn-sha256", dest="pgn_sha256",
                        help="sha256 of the finished PGN bytes, 64 lowercase hex characters")
    source.add_argument("--pgn", type=Path, metavar="PATH",
                        help="finished PGN file, or - to read it from stdin")
    record.add_argument("--completed-at", dest="completed_at", default=None,
                        help="ISO-8601 UTC timestamp (default: now)")
    record.add_argument("--eligibility-policy-version", dest="eligibility_policy_version",
                        default="rated-v1",
                        help="which eligibility rules accepted this game (default: rated-v1)")
    record.add_argument("--pending", action="store_true",
                        help="queue the result instead of rating it now; it applies at "
                             "the next 'close' (bulk imports and tournaments)")
    record.set_defaults(handler=_cmd_record)

    close = sub.add_parser(
        "close",
        help="apply queued results as one batch period; also inflates idle players",
    )
    close.add_argument("--period", required=True, help="period id, e.g. 2026-W47")
    close.add_argument("--pool", default=DEFAULT_POOL,
                       help=f"pool id (default: {DEFAULT_POOL})")
    close.set_defaults(handler=_cmd_close)

    snapshot = sub.add_parser("snapshot", help="print one player's rating")
    snapshot.add_argument("--player", required=True)
    snapshot.add_argument("--pool", default=DEFAULT_POOL,
                          help=f"pool id (default: {DEFAULT_POOL})")
    snapshot.set_defaults(handler=_cmd_snapshot)

    verify = sub.add_parser("verify", help="replay the ledger and report mismatches")
    verify.add_argument("--pool", default=DEFAULT_POOL,
                        help=f"pool id (default: {DEFAULT_POOL})")
    verify.set_defaults(handler=_cmd_verify)
    return parser


def main(argv: list[str] | None = None) -> int:
    args = _build_parser().parse_args(argv)
    try:
        payload = args.handler(args)
    except (RatingError, DomainError, StoreError, GlickoError,
            sqlite3.Error, OSError) as exc:
        print(json.dumps({
            "ok": False,
            "command": args.command,
            "error": str(exc),
            "error_type": type(exc).__name__,
        }, indent=2))
        return 1
    print(json.dumps(payload, indent=2))
    return 0 if payload.get("ok", True) else 1


if __name__ == "__main__":
    raise SystemExit(main())
