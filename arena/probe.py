"""Position probes: what does each bot do here, and at what cost?"""

from __future__ import annotations

import time
from typing import Any, Sequence

import chess

from .adapters.base import AdapterError
from .adapters.factory import build_adapter
from .models import TurnRequest
from .referee import Referee
from .storage import Store


def probe_position(
    fen: str,
    bots: Sequence[Any],
    limits: Sequence[dict[str, Any]] = ({"nodes": 20_000}, {"nodes": 100_000}),
    oracle: Any | None = None,
    oracle_limits: dict[str, Any] | None = None,
) -> dict[str, Any]:
    """Ask every bot for a move at every limit; never asserts a "best" move."""
    try:
        board = chess.Board(fen)
    except ValueError as err:
        raise ValueError(f"bad probe FEN: {err}") from None
    legal = [m.uci() for m in board.legal_moves]
    side = "white" if board.turn == chess.WHITE else "black"
    rows: list[dict[str, Any]] = []
    for bot in bots:
        adapter = None
        try:
            adapter = build_adapter(bot)
            adapter.reset(f"probe:{bot.id}")
        except AdapterError as err:
            rows.append({"bot": bot.id, "limit": None, "error": err.code, "detail": err.detail})
            continue
        for limit in limits:
            merged = dict(bot.settings or {})
            merged.update(limit)
            request = TurnRequest(
                game_id=f"probe:{bot.id}",
                initial_fen=chess.STARTING_FEN,
                moves_uci=(),
                fen=fen,
                side_to_move=side,
                limits=merged,
            )
            t0 = time.perf_counter()
            try:
                reply = adapter.choose(request)
                elapsed = (time.perf_counter() - t0) * 1000.0
                rows.append(
                    {
                        "bot": bot.id,
                        "depth": limit.get("depth"),
                        "nodes_limit": limit.get("nodes"),
                        "move": reply.uci,
                        "legal": reply.uci in legal,
                        "nodes": reply.nodes,
                        "score_cp": reply.score_cp,
                        "pv": list(reply.principal_variation),
                        "elapsed_ms": round(elapsed, 1),
                    }
                )
            except AdapterError as err:
                rows.append({"bot": bot.id, "limit": limit, "error": err.code, "detail": err.detail})
        if adapter is not None:
            adapter.close()
    oracle_row = None
    if oracle is not None:
        adapter = None
        try:
            adapter = build_adapter(oracle)
            adapter.reset("probe:oracle")
            request = TurnRequest(
                game_id="probe:oracle",
                initial_fen=chess.STARTING_FEN,
                moves_uci=(),
                fen=fen,
                side_to_move=side,
                limits=dict(oracle_limits or {"depth": 5}),
            )
            t0 = time.perf_counter()
            reply = adapter.choose(request)
            oracle_row = {
                "bot": oracle.id,
                "move": reply.uci,
                "score_cp": reply.score_cp,
                "pv": list(reply.principal_variation),
                "elapsed_ms": round((time.perf_counter() - t0) * 1000.0, 1),
            }
        except AdapterError as err:
            oracle_row = {"bot": oracle.id, "error": err.code, "detail": err.detail}
        finally:
            if adapter is not None:
                adapter.close()
    agreement = None
    if oracle_row and "move" in oracle_row:
        moves = [r.get("move") for r in rows if r.get("move")]
        agreement = round(100.0 * sum(1 for m in moves if m == oracle_row["move"]) / len(moves), 1) if moves else None
    return {
        "fen": fen,
        "side_to_move": side,
        "legal_moves": legal,
        "legal_count": len(legal),
        "results": rows,
        "oracle": oracle_row,
        "oracle_agreement_pct": agreement,
    }


def probe_referee(fen: str) -> dict[str, Any]:
    """The rules' view of a probe position: terminal, checks, material."""
    ref = Referee(fen)
    return {
        "fen": ref.fen,
        "legal_moves": ref.legal_moves,
        "in_check": ref.board.is_check(),
        "result": ref.result().result if ref.result() else None,
        "material": ref.material_diff(),
        "castling": ref.board.castling_xfen(),
        "ep": chess.square_name(ref.board.ep_square) if ref.board.ep_square else None,
    }


def store_probe(store: Store, probe_id: str, fen: str, description: str, klass: str, result: dict[str, Any]) -> None:
    store.save_probe(probe_id, fen, description, klass, result.get("results", []))


__all__ = ["probe_position", "probe_referee", "store_probe"]
