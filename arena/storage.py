"""The arena's durable record. SQLite is in the standard library; no server."""

from __future__ import annotations

import json
import sqlite3
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Iterable, Sequence

from .models import BotSpec, GameRecord, GameSpec, TurnRecord
from .registry import version_key

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_DB = ROOT / "data" / "tournaments.sqlite3"

SCHEMA = """
CREATE TABLE IF NOT EXISTS bots(
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  kind TEXT NOT NULL,
  executable TEXT,
  source_sha256 TEXT,
  commit_sha TEXT,
  settings_json TEXT NOT NULL DEFAULT '{}'
);
CREATE TABLE IF NOT EXISTS experiments(
  id TEXT PRIMARY KEY,
  hypothesis TEXT NOT NULL,
  created_utc TEXT NOT NULL,
  config_sha256 TEXT,
  notes TEXT NOT NULL DEFAULT ''
);
CREATE TABLE IF NOT EXISTS openings(
  id TEXT PRIMARY KEY,
  start_fen TEXT NOT NULL,
  source TEXT NOT NULL DEFAULT 'lab',
  move_prefix_uci TEXT NOT NULL,
  split TEXT NOT NULL DEFAULT 'main'
);
CREATE TABLE IF NOT EXISTS matchups(
  id TEXT PRIMARY KEY,
  experiment_id TEXT,
  white_bot_id TEXT NOT NULL,
  black_bot_id TEXT NOT NULL,
  opening_id TEXT NOT NULL,
  seed INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS games(
  id TEXT PRIMARY KEY,
  matchup_id TEXT,
  experiment_id TEXT,
  white_bot_id TEXT NOT NULL,
  black_bot_id TEXT NOT NULL,
  white_version TEXT NOT NULL,
  black_version TEXT NOT NULL,
  opening_id TEXT NOT NULL,
  opening_name TEXT NOT NULL DEFAULT '',
  opening_moves TEXT NOT NULL DEFAULT '',
  seed INTEGER NOT NULL DEFAULT 0,
  result TEXT NOT NULL,
  termination TEXT NOT NULL,
  reason TEXT NOT NULL DEFAULT '',
  ply_count INTEGER NOT NULL DEFAULT 0,
  final_fen TEXT NOT NULL DEFAULT '',
  pgn_path TEXT,
  error TEXT,
  created_utc TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS turns(
  game_id TEXT NOT NULL,
  ply INTEGER NOT NULL,
  mover TEXT NOT NULL,
  fen_before TEXT NOT NULL,
  uci TEXT,
  fen_after TEXT,
  elapsed_ms REAL NOT NULL DEFAULT 0,
  nodes INTEGER,
  score_cp INTEGER,
  mate_score INTEGER,
  pv_json TEXT NOT NULL DEFAULT '[]',
  error_code TEXT,
  detail TEXT NOT NULL DEFAULT '',
  PRIMARY KEY(game_id, ply)
);
CREATE TABLE IF NOT EXISTS probes(
  id TEXT PRIMARY KEY,
  fen TEXT NOT NULL,
  description TEXT NOT NULL DEFAULT '',
  class TEXT NOT NULL DEFAULT '',
  oracle_result TEXT,
  source TEXT NOT NULL DEFAULT 'lab',
  verified INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS probe_results(
  probe_id TEXT NOT NULL,
  bot_id TEXT NOT NULL,
  depth INTEGER,
  nodes INTEGER,
  move TEXT,
  score REAL,
  elapsed_ms REAL,
  PRIMARY KEY(probe_id, bot_id, depth)
);
CREATE TABLE IF NOT EXISTS builds(
  id TEXT PRIMARY KEY,
  source_sha256 TEXT,
  packed_sha256 TEXT,
  bytes INTEGER,
  rules_pass INTEGER,
  official_pass INTEGER
);
CREATE TABLE IF NOT EXISTS trials(
  id TEXT PRIMARY KEY,
  bot TEXT NOT NULL,
  instance TEXT NOT NULL,
  elo INTEGER,
  wins INTEGER NOT NULL DEFAULT 0,
  draws INTEGER NOT NULL DEFAULT 0,
  losses INTEGER NOT NULL DEFAULT 0,
  spare_plies INTEGER NOT NULL DEFAULT 0,
  working INTEGER NOT NULL DEFAULT 0,
  duration_s REAL NOT NULL DEFAULT 0,
  state_path TEXT,
  created_utc TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS games_experiment ON games(experiment_id);
CREATE INDEX IF NOT EXISTS games_white ON games(white_bot_id);
CREATE INDEX IF NOT EXISTS games_black ON games(black_bot_id);
CREATE INDEX IF NOT EXISTS turns_game ON turns(game_id);
"""


def utcnow() -> str:
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


class Store:
    def __init__(self, path: Path | str | None = None) -> None:
        self.path = Path(path) if path else DEFAULT_DB
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self.init_schema()

    def connect(self) -> sqlite3.Connection:
        conn = sqlite3.connect(self.path, timeout=30)
        conn.row_factory = sqlite3.Row
        conn.execute("PRAGMA journal_mode=WAL")
        conn.execute("PRAGMA foreign_keys=ON")
        return conn

    def init_schema(self) -> None:
        with self.connect() as conn:
            conn.executescript(SCHEMA)

    # ------------------------------------------------------------------ bots
    def upsert_bot(self, bot: BotSpec) -> None:
        with self.connect() as conn:
            conn.execute(
                """INSERT INTO bots(id,name,kind,executable,source_sha256,commit_sha,settings_json)
                   VALUES(?,?,?,?,?,?,?)
                   ON CONFLICT(id) DO UPDATE SET
                     name=excluded.name, kind=excluded.kind, executable=excluded.executable,
                     source_sha256=excluded.source_sha256, commit_sha=excluded.commit_sha,
                     settings_json=excluded.settings_json""",
                (
                    bot.id,
                    bot.name,
                    bot.kind,
                    bot.path,
                    bot.source_sha256,
                    bot.commit_sha,
                    json.dumps(dict(bot.settings), sort_keys=True),
                ),
            )

    def bots(self) -> list[dict[str, Any]]:
        with self.connect() as conn:
            return [dict(r) for r in conn.execute("SELECT * FROM bots ORDER BY id")]

    # ------------------------------------------------------------------ experiments
    def create_experiment(self, exp_id: str, hypothesis: str, config: dict | None = None, notes: str = "") -> None:
        with self.connect() as conn:
            conn.execute(
                """INSERT INTO experiments(id,hypothesis,created_utc,config_sha256,notes)
                   VALUES(?,?,?,?,?) ON CONFLICT(id) DO NOTHING""",
                (
                    exp_id,
                    hypothesis,
                    utcnow(),
                    json.dumps(config or {}, sort_keys=True),
                    notes,
                ),
            )

    def experiments(self) -> list[dict[str, Any]]:
        with self.connect() as conn:
            rows = conn.execute(
                """SELECT e.*, COUNT(g.id) AS games FROM experiments e
                   LEFT JOIN games g ON g.experiment_id = e.id
                   GROUP BY e.id ORDER BY e.created_utc DESC"""
            )
            return [dict(r) for r in rows]

    # ------------------------------------------------------------------ games
    def save_game(self, record: GameRecord, spec: GameSpec | None = None) -> str:
        matchup_id = record.game_id
        with self.connect() as conn:
            conn.execute(
                """INSERT OR REPLACE INTO games(
                     id,matchup_id,experiment_id,white_bot_id,black_bot_id,white_version,black_version,
                     opening_id,opening_name,opening_moves,seed,result,termination,reason,ply_count,
                     final_fen,pgn_path,error,created_utc)
                   VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)""",
                (
                    record.game_id,
                    matchup_id,
                    record.experiment_id,
                    record.white,
                    record.black,
                    record.white_version,
                    record.black_version,
                    record.opening_id,
                    record.opening_name,
                    " ".join(record.opening_moves),
                    record.seed,
                    record.result,
                    record.termination,
                    record.reason,
                    record.plies,
                    record.final_fen,
                    None,
                    record.error,
                    record.created_utc or utcnow(),
                ),
            )
            conn.execute("DELETE FROM turns WHERE game_id = ?", (record.game_id,))
            conn.executemany(
                """INSERT INTO turns(game_id,ply,mover,fen_before,uci,fen_after,elapsed_ms,nodes,
                     score_cp,mate_score,pv_json,error_code,detail)
                   VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)""",
                [
                    (
                        record.game_id,
                        t.ply,
                        t.mover,
                        t.fen_before,
                        t.uci,
                        t.fen_after,
                        t.elapsed_ms,
                        t.nodes,
                        t.score_cp,
                        None,
                        json.dumps(list(t.pv)),
                        t.error,
                        t.detail,
                    )
                    for t in record.turns
                ],
            )
            if spec is not None:
                conn.execute(
                    """INSERT OR REPLACE INTO matchups(id,experiment_id,white_bot_id,black_bot_id,opening_id,seed)
                       VALUES(?,?,?,?,?,?)""",
                    (
                        matchup_id,
                        spec.experiment_id,
                        spec.white.id,
                        spec.black.id,
                        spec.opening.id,
                        spec.seed,
                    ),
                )
                conn.execute(
                    """INSERT OR REPLACE INTO openings(id,start_fen,source,move_prefix_uci,split)
                       VALUES(?,?,?,?,?)""",
                    (
                        spec.opening.id,
                        spec.opening.start_fen,
                        "kit-book",
                        " ".join(spec.opening.moves),
                        spec.opening.split,
                    ),
                )
        return record.game_id

    def save_pgn(self, game_id: str, pgn: str) -> Path:
        out = ROOT / "artifacts" / "pgn" / f"{game_id}.pgn"
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_text(pgn, encoding="utf-8")
        with self.connect() as conn:
            conn.execute("UPDATE games SET pgn_path = ? WHERE id = ?", (str(out.relative_to(ROOT)), game_id))
        return out

    def games(self, experiment_id: str | None = None, limit: int = 100, bot: str | None = None) -> list[dict[str, Any]]:
        sql = "SELECT * FROM games"
        where: list[str] = []
        args: list[Any] = []
        if experiment_id:
            where.append("experiment_id = ?")
            args.append(experiment_id)
        if bot:
            where.append("(white_bot_id = ? OR black_bot_id = ?)")
            args.extend([bot, bot])
        if where:
            sql += " WHERE " + " AND ".join(where)
        sql += " ORDER BY created_utc DESC, id LIMIT ?"
        args.append(limit)
        with self.connect() as conn:
            return [dict(r) for r in conn.execute(sql, args)]

    def game(self, game_id: str) -> dict[str, Any] | None:
        with self.connect() as conn:
            row = conn.execute("SELECT * FROM games WHERE id = ?", (game_id,)).fetchone()
            if row is None:
                return None
            out = dict(row)
            out["turns"] = [
                dict(t) for t in conn.execute("SELECT * FROM turns WHERE game_id = ? ORDER BY ply", (game_id,))
            ]
            return out

    def count_games(self) -> int:
        with self.connect() as conn:
            return int(conn.execute("SELECT COUNT(*) FROM games").fetchone()[0])

    # ------------------------------------------------------------------ trials
    def save_trial(self, trial: Any) -> None:
        tid = f"{trial.bot}:{trial.instance}"
        with self.connect() as conn:
            conn.execute(
                """INSERT OR REPLACE INTO trials(id,bot,instance,elo,wins,draws,losses,spare_plies,
                     working,duration_s,state_path,created_utc)
                   VALUES(?,?,?,?,?,?,?,?,?,?,?,?)""",
                (
                    tid,
                    trial.bot,
                    trial.instance,
                    trial.elo,
                    trial.wins,
                    trial.draws,
                    trial.losses,
                    trial.spare_plies,
                    trial.working,
                    trial.duration_s,
                    trial.state_path,
                    utcnow(),
                ),
            )

    def trials(self) -> list[dict[str, Any]]:
        with self.connect() as conn:
            return [dict(r) for r in conn.execute("SELECT * FROM trials ORDER BY created_utc DESC")]

    # ------------------------------------------------------------------ probes
    def save_probe(self, probe_id: str, fen: str, description: str, klass: str, results: Sequence[dict[str, Any]]) -> None:
        with self.connect() as conn:
            conn.execute(
                "INSERT OR REPLACE INTO probes(id,fen,description,class,source,verified) VALUES(?,?,?,?,?,?)",
                (probe_id, fen, description, klass, "lab", 0),
            )
            for r in results:
                conn.execute(
                    """INSERT OR REPLACE INTO probe_results(probe_id,bot_id,depth,nodes,move,score,elapsed_ms)
                       VALUES(?,?,?,?,?,?,?)""",
                    (
                        probe_id,
                        r["bot"],
                        r.get("depth"),
                        r.get("nodes"),
                        r.get("move"),
                        r.get("score"),
                        r.get("elapsed_ms"),
                    ),
                )


def save_game(record: GameRecord, spec: GameSpec, store: Store | None = None) -> str:
    st = store or Store()
    st.upsert_bot(spec.white)
    st.upsert_bot(spec.black)
    st.save_game(record, spec)
    if record.pgn:
        st.save_pgn(record.game_id, record.pgn)
    return record.game_id


__all__ = ["DEFAULT_DB", "SCHEMA", "Store", "save_game", "utcnow"]
