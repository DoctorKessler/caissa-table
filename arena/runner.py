"""Play games, own the clock, and never trust a bot's own claim.

One ``play_game`` is the unit of truth: the referee applies every move, the
runner times every reply, and every failure becomes a stored, classified loss.
"""

from __future__ import annotations

import time
import traceback
from datetime import datetime, timezone
from typing import Any, Callable, Sequence

import chess

from .adapters.base import AdapterError
from .adapters.factory import build_adapter
from .models import (
    ABANDONED,
    CRASH,
    ILLEGAL_MOVE,
    RESIGNED,
    TIMEOUT,
    GameRecord,
    GameSpec,
    TurnRecord,
    TurnRequest,
)
from .referee import ContestPolicy, IllegalMove, Referee
from .scheduler import Schedule
from .storage import Store

Progress = Callable[[int, int, GameRecord], None]


def _headers(spec: GameSpec, result: str, termination: str) -> dict[str, str]:
    now = datetime.now(timezone.utc)
    return {
        "Event": "Tiny Chess Lab",
        "Site": "local",
        "Date": now.strftime("%Y.%m.%d"),
        "Round": str(spec.round),
        "White": f"{spec.white.name} [{spec.white.source_sha256[:8] if spec.white.source_sha256 else 'unhashed'}]",
        "Black": f"{spec.black.name} [{spec.black.source_sha256[:8] if spec.black.source_sha256 else 'unhashed'}]",
        "Result": result,
        "Opening": spec.opening.name,
        "GameId": spec.game_id,
        "Termination": termination,
    }


def play_game(
    spec: GameSpec,
    policy: ContestPolicy | None = None,
    store: Store | None = None,
    on_turn: Callable[[TurnRecord], None] | None = None,
) -> GameRecord:
    """Play one complete game and return its record.

    Adapter construction failures, illegal moves, exceptions, hangs and
    exceeding the move clock are all forfeits. Board corruption is impossible:
    a refused move is never applied.
    """
    pol = policy or ContestPolicy()
    started = time.monotonic()
    ref = Referee(chess.STARTING_FEN, pol, initial_moves=spec.opening.moves)
    turns: list[TurnRecord] = []
    adapters: dict[str, Any] = {}
    build_errors: dict[str, AdapterError] = {}

    for side, bot in (("white", spec.white), ("black", spec.black)):
        try:
            adapters[side] = build_adapter(bot)
            adapters[side].reset(spec.game_id)
        except AdapterError as err:
            build_errors[side] = err
        except Exception as err:  # noqa: BLE001 - a broken adapter is a forfeit
            build_errors[side] = AdapterError(CRASH, f"{type(err).__name__}: {err}")
            traceback.print_exc()

    record_error: str | None = None
    try:
        if build_errors:
            side = "white" if "white" in build_errors else "black"
            err = build_errors[side]
            ref.forfeit(side, err.code, err.detail)
            record_error = f"{side}:{err.code}"
        while ref.result() is None and not build_errors:
            if time.monotonic() - started > pol.max_trial_seconds:
                ref.forfeit(ref.turn, ABANDONED, f"trial wall budget {pol.max_trial_seconds}s exceeded")
                record_error = f"{ref.turn}:{ABANDONED}"
                break
            side = ref.turn
            bot = spec.white if side == "white" else spec.black
            adapter = adapters[side]
            limits = dict(bot.settings or {})
            limits["move_limit_ms"] = pol.move_limit_ms
            request = TurnRequest(
                game_id=spec.game_id,
                initial_fen=chess.STARTING_FEN,
                moves_uci=tuple(ref.moves),
                fen=ref.fen,
                side_to_move=side,
                ply=ref.ply,
                limits=limits,
            )
            fen_before = ref.fen
            t0 = time.perf_counter()
            reply = None
            err: AdapterError | None = None
            try:
                reply = adapter.choose(request)
            except AdapterError as exc:
                err = exc
            except Exception as exc:  # noqa: BLE001 - an uncaught bot bug is a crash
                err = AdapterError(CRASH, f"{type(exc).__name__}: {exc}")
            elapsed_ms = (time.perf_counter() - t0) * 1000.0

            if err is not None and err.code == RESIGNED:
                turns.append(
                    TurnRecord(
                        ply=ref.ply,
                        mover=side,
                        fen_before=fen_before,
                        uci=None,
                        fen_after=fen_before,
                        elapsed_ms=round(elapsed_ms, 1),
                        error=RESIGNED,
                        detail=err.detail,
                    )
                )
                ref.resign(side)
            elif err is not None:
                turns.append(
                    TurnRecord(
                        ply=ref.ply,
                        mover=side,
                        fen_before=fen_before,
                        uci=None,
                        fen_after=fen_before,
                        elapsed_ms=round(elapsed_ms, 1),
                        error=err.code,
                        detail=err.detail,
                    )
                )
                ref.forfeit(side, err.code, err.detail)
                record_error = f"{side}:{err.code}"
            elif elapsed_ms > pol.move_limit_ms:
                turns.append(
                    TurnRecord(
                        ply=ref.ply,
                        mover=side,
                        fen_before=fen_before,
                        uci=reply.uci,
                        fen_after=fen_before,
                        elapsed_ms=round(elapsed_ms, 1),
                        nodes=reply.nodes,
                        score_cp=reply.score_cp,
                        error=TIMEOUT,
                        detail=f"{elapsed_ms:.0f} ms > {pol.move_limit_ms} ms",
                    )
                )
                ref.forfeit(side, TIMEOUT, f"{elapsed_ms:.0f} ms > {pol.move_limit_ms} ms")
                record_error = f"{side}:{TIMEOUT}"
            else:
                try:
                    ref.apply(reply.uci)
                except IllegalMove as exc:
                    turns.append(
                        TurnRecord(
                            ply=ref.ply,
                            mover=side,
                            fen_before=fen_before,
                            uci=reply.uci,
                            fen_after=fen_before,
                            elapsed_ms=round(elapsed_ms, 1),
                            nodes=reply.nodes,
                            score_cp=reply.score_cp,
                            error=ILLEGAL_MOVE,
                            detail=str(exc),
                        )
                    )
                    ref.forfeit(side, ILLEGAL_MOVE, str(exc))
                    record_error = f"{side}:{ILLEGAL_MOVE}"
                else:
                    record = TurnRecord(
                        ply=ref.ply - 1,
                        mover=side,
                        fen_before=fen_before,
                        uci=reply.uci,
                        fen_after=ref.fen,
                        elapsed_ms=round(elapsed_ms, 1),
                        nodes=reply.nodes,
                        score_cp=reply.score_cp,
                        pv=reply.principal_variation,
                    )
                    turns.append(record)
                    if on_turn is not None:
                        on_turn(record)
    finally:
        for adapter in adapters.values():
            try:
                adapter.close()
            except Exception:  # noqa: BLE001 - closing must never mask the result
                pass

    outcome = ref.result()
    if outcome is None:  # defensive: the loop only ends on a result
        outcome_reason = "abandoned"
        result = "1/2-1/2"
        termination = "abandoned"
    else:
        outcome_reason = outcome.reason
        result = outcome.result
        termination = outcome.reason

    headers = _headers(spec, result, termination)
    pgn = ref.pgn(headers)
    record = GameRecord(
        game_id=spec.game_id,
        white=spec.white.id,
        black=spec.black.id,
        white_version=spec.white.version,
        black_version=spec.black.version,
        opening_id=spec.opening.id,
        opening_name=spec.opening.name,
        opening_moves=spec.opening.moves,
        seed=spec.seed,
        result=result,
        termination=termination,
        reason=outcome.detail if outcome else outcome_reason,
        plies=ref.ply,
        final_fen=ref.fen,
        turns=turns,
        pgn=pgn,
        error=record_error,
        experiment_id=spec.experiment_id,
        created_utc=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    )
    if store is not None:
        store.upsert_bot(spec.white)
        store.upsert_bot(spec.black)
        store.save_game(record, spec)
        if record.pgn:
            store.save_pgn(record.game_id, record.pgn)
    return record


def run_schedule(
    schedule: Schedule,
    store: Store,
    hypothesis: str,
    config: dict[str, Any] | None = None,
    progress: Progress | None = None,
    on_turn: Callable[[TurnRecord], None] | None = None,
    policy: ContestPolicy | None = None,
) -> tuple[str, list[GameRecord]]:
    """Run every game in a schedule, persisting as it goes."""
    exp_id = schedule.games[0].experiment_id if schedule.games else None
    if exp_id:
        store.create_experiment(exp_id, hypothesis, config or {"kind": schedule.kind})
    records: list[GameRecord] = []
    total = len(schedule.games)
    for i, spec in enumerate(schedule.games, start=1):
        spec.experiment_id = exp_id
        record = play_game(spec, policy=policy, store=store, on_turn=on_turn)
        records.append(record)
        if progress is not None:
            progress(i, total, record)
    return exp_id or "", records


__all__ = ["Progress", "play_game", "run_schedule"]
