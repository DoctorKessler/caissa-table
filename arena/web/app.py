"""The local dashboard API: stored games, standings, probes, official trials."""

from __future__ import annotations

from pathlib import Path
from typing import Any

from fastapi import FastAPI, HTTPException
from fastapi.responses import FileResponse
from fastapi.staticfiles import StaticFiles
from pydantic import BaseModel

from ..metrics import head_to_head, standings
from ..openings import load_book
from ..registry import BotRegistry
from ..storage import DEFAULT_DB, Store

STATIC = Path(__file__).resolve().parent / "static"


class ProbeRequest(BaseModel):
    fen: str
    bots: list[str]
    nodes: int = 20_000


def create_app(db_path: Path | str | None = None, registry_path: Path | str | None = None) -> FastAPI:
    store = Store(Path(db_path) if db_path else DEFAULT_DB)
    registry = BotRegistry.from_yaml(Path(registry_path) if registry_path else None)
    app = FastAPI(title="Tiny Chess Lab", version="0.1.0")
    app.mount("/static", StaticFiles(directory=str(STATIC)), name="static")

    @app.get("/")
    def index() -> FileResponse:
        return FileResponse(STATIC / "index.html")

    @app.get("/api/bots")
    def bots() -> list[dict[str, Any]]:
        return [
            {
                "id": b.id,
                "name": b.name,
                "kind": b.kind,
                "digest": (b.source_sha256 or "")[:12],
                "settings": dict(b.settings),
                "unavailable": b.unavailable,
            }
            for b in registry.all()
        ]

    @app.get("/api/experiments")
    def experiments() -> list[dict[str, Any]]:
        return store.experiments()

    @app.get("/api/games")
    def games(experiment: str | None = None, bot: str | None = None, limit: int = 80) -> list[dict[str, Any]]:
        return store.games(experiment_id=experiment, bot=bot, limit=limit)

    @app.get("/api/games/{game_id}")
    def game(game_id: str) -> dict[str, Any]:
        row = store.game(game_id)
        if row is None:
            raise HTTPException(404, "no such game")
        return row

    @app.get("/api/standings")
    def standings_view(experiment: str | None = None) -> dict[str, Any]:
        rows = store.games(experiment_id=experiment, limit=100_000)
        return {"standings": standings(rows), "head_to_head": head_to_head(rows)}

    @app.get("/api/trials")
    def trials() -> list[dict[str, Any]]:
        return store.trials()

    @app.get("/api/openings")
    def openings() -> list[dict[str, Any]]:
        return [{"id": o.id, "name": o.name, "moves": list(o.moves)} for o in load_book()]

    @app.post("/api/probe")
    def probe(request: ProbeRequest) -> dict[str, Any]:
        from ..probe import probe_position

        try:
            bots = [registry.get(bot) for bot in request.bots]
        except KeyError as err:
            raise HTTPException(404, str(err)) from None
        try:
            return probe_position(request.fen, bots, [{"nodes": request.nodes}])
        except ValueError as err:
            raise HTTPException(400, str(err)) from None

    return app


app = create_app()


__all__ = ["create_app"]
