"""The official bridge: a real trial through the kit's own env and scorer.

This is not a mock. It starts ``kit/program/env/server.mjs`` exactly as the
harness does, runs the candidate as ``python3 -P -s main.py`` with the env's
variables, stops the server so it exports ``state.json`` and
``transcript.ndjson``, and scores the export with ``kit/program/scorer``.

Protocol facts come from RULES.txt ("The env"): POST /game {}, POST /move
{game, move}, POST /resign {game}. Nothing here invents a field.
"""

from __future__ import annotations

import json
import os
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Sequence

import chess
import chess.pgn
import yaml

from ..models import (
    BLACK_WIN,
    DRAW,
    WHITE_WIN,
    GameRecord,
    TrialResult,
    TurnRecord,
    elo_performance,
    outcome_for,
)
from ..storage import ROOT, Store, utcnow

DEFAULT_KIT = ROOT / "kit" / "tiny-chess-01-kit" / "tiny-chess-01-kit"
PRELOAD = ROOT / "arena" / "sandbox" / "env_preload.mjs"


def _free_port() -> int:
    sock = socket.socket()
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
    sock.close()
    return port


@dataclass
class OfficialKit:
    root: Path = DEFAULT_KIT
    node: str = "node"
    python: str = field(default_factory=lambda: sys.executable)

    @property
    def env_server(self) -> Path:
        return self.root / "program" / "env" / "server.mjs"

    @property
    def scorer(self) -> Path:
        return self.root / "program" / "scorer" / "score.mjs"

    def practice_trial(self, index: int = 0) -> Path:
        path = self.root / "practice" / f"trial-{index}"
        if not path.exists():
            raise FileNotFoundError(f"practice trial {index} not found under {self.root}")
        return path

    def practice_trials(self) -> list[int]:
        out = []
        for child in sorted((self.root / "practice").glob("trial-*")):
            try:
                out.append(int(child.name.split("-", 1)[1]))
            except (IndexError, ValueError):
                continue
        return out

    def anchors(self, trial: int = 0) -> dict[str, int]:
        ref = json.loads((self.practice_trial(trial) / "reference" / "gauntlet.json").read_text(encoding="utf-8"))
        return {str(k): int(v) for k, v in (ref.get("anchors") or {}).items()}

    def trial_seed(self, trial: int = 0) -> str:
        instance = self.root / "rules" / "instance.yaml"
        if instance.exists():
            data = yaml.safe_load(instance.read_text(encoding="utf-8")) or {}
            for row in ((data.get("practice") or {}).get("trials") or []):
                if int(row.get("t", -1)) == trial and row.get("seed"):
                    return str(row["seed"])
        return f"lab-trial-{trial}"

    def is_complete(self) -> bool:
        return self.env_server.exists() and self.scorer.exists()


def _bot_command(kit: OfficialKit, bot_path: Path) -> tuple[list[str], Path]:
    bot_path = bot_path.resolve()
    if bot_path.is_dir():
        entry = bot_path / "main.py"
        cwd = bot_path
    else:
        entry = bot_path
        cwd = bot_path.parent
    if not entry.exists():
        raise FileNotFoundError(f"bot entry not found: {entry}")
    return [kit.python, "-P", "-s", str(entry)], cwd


def run_trial(
    bot_path: Path | str,
    trial: int = 0,
    kit: OfficialKit | None = None,
    label: str | None = None,
    timeout_s: float = 900.0,
    save_state: bool = True,
    extra_env: dict[str, str] | None = None,
) -> TrialResult:
    """Run one practice trial and return its real, kit-scored result."""
    k = kit or OfficialKit()
    if not k.is_complete():
        return TrialResult(
            bot=label or Path(bot_path).name,
            instance=f"trial-{trial}",
            error=f"official kit incomplete under {k.root}; download it into kit/",
        )
    bot_dir = Path(bot_path).resolve()
    name = label or bot_dir.name
    started = time.monotonic()
    trial_root = k.practice_trial(trial)
    stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")
    if save_state:
        state_dir = ROOT / "artifacts" / "traces" / f"{stamp}-{name}-t{trial}"
    else:
        state_dir = Path(tempfile.mkdtemp(prefix="trial-"))
    state_dir.mkdir(parents=True, exist_ok=True)
    log_path = state_dir / "env.log"

    port = _free_port()
    env = dict(os.environ)
    env.update(
        {
            "MAKEFUN_ENV_DATA_DIR": str(trial_root / "input" / "env"),
            "MAKEFUN_STATE_DIR": str(state_dir),
            "MAKEFUN_ENV_HOST": "127.0.0.1",
            "MAKEFUN_ENV_PORT": str(port),
        }
    )
    log = log_path.open("w", encoding="utf-8", errors="replace")
    server = subprocess.Popen(
        [k.node, "--import", PRELOAD.as_uri(), str(k.env_server)],
        env=env,
        cwd=str(k.root),
        stdout=log,
        stderr=subprocess.STDOUT,
    )
    try:
        ready = state_dir / "ready"
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            if ready.exists():
                break
            if server.poll() is not None:
                return TrialResult(
                    bot=name,
                    instance=f"trial-{trial}",
                    error=f"env server exited {server.returncode}: {_tail(log_path)}",
                    state_path=str(state_dir),
                    duration_s=round(time.monotonic() - started, 1),
                )
            time.sleep(0.05)
        else:
            return TrialResult(
                bot=name,
                instance=f"trial-{trial}",
                error=f"env server not ready in 30s: {_tail(log_path)}",
                state_path=str(state_dir),
                duration_s=round(time.monotonic() - started, 1),
            )

        command, cwd = _bot_command(k, bot_dir)
        bot_env = dict(os.environ)
        bot_env.update(
            {
                "MAKEFUN_ENV_URL": f"http://127.0.0.1:{port}",
                "MAKEFUN_PROMPT_FILE": str(trial_root / "input" / "prompt.txt"),
                "MAKEFUN_TRIAL_SEED": k.trial_seed(trial),
                "PYTHONHASHSEED": "0",
            }
        )
        if extra_env:
            bot_env.update(extra_env)
        bot_log = state_dir / "bot.log"
        timed_out = False
        with bot_log.open("w", encoding="utf-8", errors="replace") as blog:
            try:
                run = subprocess.run(
                    command,
                    env=bot_env,
                    cwd=str(cwd),
                    stdout=blog,
                    stderr=subprocess.STDOUT,
                    timeout=min(timeout_s, 1800),
                )
                bot_rc = run.returncode
            except subprocess.TimeoutExpired:
                timed_out = True
                bot_rc = -1

        # The kit exports on SIGTERM; the preload turns our stop file into it.
        (state_dir / "stop").write_text("stop", encoding="utf-8")
        deadline = time.monotonic() + 30
        export_state = state_dir / "export" / "state.json"
        while time.monotonic() < deadline and not export_state.exists():
            time.sleep(0.05)
        if export_state.exists():
            try:
                server.wait(timeout=15)
            except subprocess.TimeoutExpired:
                server.kill()
        else:
            server.kill()
            return TrialResult(
                bot=name,
                instance=f"trial-{trial}",
                error=f"env did not export state.json (bot rc {bot_rc}): {_tail(log_path)}",
                state_path=str(state_dir),
                duration_s=round(time.monotonic() - started, 1),
            )
    finally:
        if server.poll() is None:
            server.kill()
        log.close()

    state = json.loads(export_state.read_text(encoding="utf-8"))
    scores = _score(k, trial_root, state_dir)
    anchors = list(k.anchors(trial).values())
    result = TrialResult(
        bot=name,
        instance=f"trial-{trial}",
        scores=scores or {},
        state_path=str(state_dir),
        transcript_path=str(state_dir / "export" / "transcript.ndjson"),
        duration_s=round(time.monotonic() - started, 1),
    )
    if timed_out:
        result.error = f"bot exceeded the {timeout_s:.0f}s trial timeout; the env scored what it exported"
    if scores:
        result.wins = int(scores.get("wins", 0))
        result.draws = int(scores.get("draws", 0))
        result.losses = int(scores.get("losses", 0))
        result.elo = int(scores["elo"]) if scores.get("elo") is not None else None
        result.spare_plies = int(scores.get("spare_plies", 0))
        result.working = int(scores.get("working", 0))
    else:
        games = state.get("games") or []
        for game in games:
            outcome = game.get("outcome")
            if outcome == "win":
                result.wins += 1
            elif outcome == "draw":
                result.draws += 1
            else:
                result.losses += 1
        if anchors and games:
            result.elo = elo_performance(result.points, anchors[: len(games)])
    result.games = records_from_state(k, trial_root, state, name)
    return result


def _score(k: OfficialKit, trial_root: Path, state_dir: Path) -> dict[str, Any] | None:
    scores_dir = state_dir / "scores"
    scores_dir.mkdir(parents=True, exist_ok=True)
    env = dict(os.environ)
    env.update(
        {
            "MAKEFUN_OUTPUT_DIR": str(state_dir),
            "MAKEFUN_REFERENCE_DIR": str(trial_root / "reference"),
            "MAKEFUN_SCORES_DIR": str(scores_dir),
        }
    )
    try:
        proc = subprocess.run(
            [k.node, str(k.scorer)],
            env=env,
            cwd=str(k.root),
            capture_output=True,
            timeout=120,
        )
    except subprocess.TimeoutExpired:
        return None
    out = scores_dir / "scores.json"
    if proc.returncode != 0 or not out.exists():
        return None
    return json.loads(out.read_text(encoding="utf-8"))


def records_from_state(
    kit: OfficialKit, trial_root: Path, state: dict[str, Any], bot_label: str
) -> list[GameRecord]:
    """Turn the env's export into arena records, replaying every FEN."""
    env_gauntlet = json.loads((trial_root / "input" / "env" / "gauntlet.json").read_text(encoding="utf-8"))
    openings = {
        int(g["game"]): g.get("opening") or {} for g in env_gauntlet.get("games", [])
    }
    records: list[GameRecord] = []
    for game in state.get("games") or []:
        number = int(game.get("game", 0))
        colour = str(game.get("colour", "white"))
        opponent = str(game.get("opponent", "house"))
        moves = tuple(str(m) for m in game.get("moves") or [])
        opening = openings.get(number) or {}
        opening_moves = tuple(str(m) for m in opening.get("moves") or ())
        board = chess.Board()
        turns: list[TurnRecord] = []
        for ply, uci in enumerate(moves):
            fen_before = board.fen()
            mover = "white" if board.turn == chess.WHITE else "black"
            move = chess.Move.from_uci(uci)
            if move not in board.legal_moves:
                turns.append(
                    TurnRecord(
                        ply=ply,
                        mover=mover,
                        fen_before=fen_before,
                        uci=uci,
                        fen_after=None,
                        elapsed_ms=0.0,
                        error="illegal_move",
                        detail=f"official export contains an illegal move {uci}",
                    )
                )
                break
            board.push(move)
            turns.append(
                TurnRecord(
                    ply=ply,
                    mover=mover,
                    fen_before=fen_before,
                    uci=uci,
                    fen_after=board.fen(),
                    elapsed_ms=0.0,
                )
            )
        white_id = bot_label if colour == "white" else opponent
        black_id = bot_label if colour == "black" else opponent
        header = chess.pgn.Game()
        header.headers["Event"] = "make.fun tiny-chess-01 practice"
        header.headers["Site"] = "local official env"
        header.headers["Round"] = str(number)
        header.headers["White"] = white_id
        header.headers["Black"] = black_id
        result_text = str(game.get("result", DRAW))
        header.headers["Result"] = result_text
        header.headers["Opening"] = str(opening.get("name", opening.get("id", "")))
        header.headers["Termination"] = str(game.get("reason", ""))
        node = header
        replay = chess.Board()
        for uci in moves:
            node = node.add_variation(chess.Move.from_uci(uci))
            replay.push_uci(uci)
        pgn = header.accept(chess.pgn.StringExporter(headers=True, variations=False, comments=False))
        records.append(
            GameRecord(
                game_id=f"official-{bot_label}-t{trial_root.name}-g{number}",
                white=white_id,
                black=black_id,
                white_version=bot_label if colour == "white" else f"official:{opponent}",
                black_version=bot_label if colour == "black" else f"official:{opponent}",
                opening_id=str(opening.get("id", "")),
                opening_name=str(opening.get("name", "")),
                opening_moves=opening_moves,
                seed=0,
                result=result_text,
                termination=str(game.get("reason", "")),
                reason=f"official env: {outcome_for(result_text, colour)} for {bot_label}",
                plies=len(moves),
                final_fen=board.fen(),
                turns=turns,
                pgn=pgn,
                experiment_id=f"official:{trial_root.name}",
                created_utc=utcnow(),
            )
        )
    return records


def import_trial(store: Store, result: TrialResult, label: str | None = None) -> str:
    """Persist a trial's games and aggregate under an ``official:`` experiment."""
    name = label or result.bot
    # One experiment per build: a report must never mix two engine versions.
    exp_id = f"official:{result.instance}:{name}"
    store.create_experiment(exp_id, f"official practice trial {result.instance}", {"bot": name})
    for record in result.games:
        record.experiment_id = exp_id
        store.save_game(record)
        if record.pgn:
            store.save_pgn(record.game_id, record.pgn)
    store.save_trial(result)
    return exp_id


def _tail(path: Path, limit: int = 1200) -> str:
    try:
        text = path.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return ""
    return text[-limit:].strip()


__all__ = ["DEFAULT_KIT", "OfficialKit", "import_trial", "records_from_state", "run_trial"]
