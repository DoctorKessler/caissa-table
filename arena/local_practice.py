"""Build the public practice schedule against the kit's exact house engines."""

from __future__ import annotations

import hashlib
import io
import json
import os
import subprocess
import tempfile
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Sequence

import chess.pgn

from .models import DRAW, WHITE_WIN, BotSpec, GameRecord, GameSpec, Opening
from .referee import ContestPolicy
from .registry import version_key
from .scheduler import Schedule, experiment_id
from .storage import ROOT

DEFAULT_KIT = ROOT / "kit" / "tiny-chess-01-kit" / "tiny-chess-01-kit"


@dataclass(frozen=True)
class LocalPractice:
    schedule: Schedule
    policy: ContestPolicy
    anchors: dict[str, int]
    trial: int
    bundle_sha256: str
    gauntlet_sha256: str
    reference_sha256: str
    elo_floor: int
    elo_cap: int
    kit_root: Path
    reference_dir: Path


def load_local_practice(
    challenger: BotSpec,
    trial: int = 0,
    kit_root: Path | str = DEFAULT_KIT,
    node: str = "node",
) -> LocalPractice:
    """Load a published practice instance and pair it with the stock house bots."""
    root = Path(kit_root)
    trial_root = root / "practice" / f"trial-{trial}"
    gauntlet_path = trial_root / "input" / "env" / "gauntlet.json"
    reference_path = trial_root / "reference" / "gauntlet.json"
    bundle_path = root / "program" / "env" / "server.mjs"
    for path in (gauntlet_path, reference_path, bundle_path):
        if not path.is_file():
            raise FileNotFoundError(f"missing local practice component: {path}")

    gauntlet_bytes = gauntlet_path.read_bytes()
    reference_bytes = reference_path.read_bytes()
    bundle_bytes = bundle_path.read_bytes()
    gauntlet: dict[str, Any] = json.loads(gauntlet_bytes)
    reference: dict[str, Any] = json.loads(reference_bytes)
    if int(gauntlet["max_plies"]) != int(reference["max_plies"]):
        raise ValueError("practice gauntlet and rating reference disagree on the ply cap")
    if int(gauntlet["adjudication_margin"]) != int(reference["adjudication_margin"]):
        raise ValueError("practice gauntlet and rating reference disagree on adjudication")
    anchors = {str(key): int(value) for key, value in reference["anchors"].items()}
    bundle_hash = hashlib.sha256(bundle_bytes).hexdigest()
    gauntlet_hash = hashlib.sha256(gauntlet_bytes).hexdigest()
    reference_hash = hashlib.sha256(reference_bytes).hexdigest()
    config = {
        "trial": trial,
        "challenger": version_key(challenger),
        "kit_bundle_sha256": bundle_hash,
        "gauntlet_sha256": gauntlet_hash,
        "reference_sha256": reference_hash,
    }
    exp_id = experiment_id(f"local make.fun practice trial {trial}", config)

    games: list[GameSpec] = []
    for row in gauntlet["games"]:
        opponent_id = str(row["opponent"])
        if opponent_id not in anchors:
            raise ValueError(f"no official anchor for {opponent_id!r}")
        house = BotSpec(
            id=opponent_id,
            name=f"make.fun house {opponent_id}",
            kind="makefun_house",
            path=str(bundle_path),
            settings={"opponent": opponent_id, "bundle_path": str(bundle_path), "node": node},
            source_sha256=bundle_hash,
            notes="Runtime-extracted from the unmodified official kit bundle.",
        )
        opening_row = row["opening"]
        opening = Opening(
            id=str(opening_row["id"]),
            name=str(opening_row["name"]),
            moves=tuple(str(move) for move in opening_row["moves"]),
            split=f"practice-{trial}",
        )
        colour = str(row["colour"])
        if colour not in {"white", "black"}:
            raise ValueError(f"invalid colour {colour!r} in {gauntlet_path}")
        white, black = (challenger, house) if colour == "white" else (house, challenger)
        game_number = int(row["game"])
        game_id = hashlib.sha256(
            f"{exp_id}|{game_number}|{version_key(challenger)}|{opponent_id}|{colour}|{opening.id}".encode()
        ).hexdigest()[:16]
        games.append(GameSpec(
            game_id=game_id,
            white=white,
            black=black,
            opening=opening,
            seed=game_number,
            round=game_number - 1,
            experiment_id=exp_id,
            tags={
                "source": "local-kit-reproduction",
                "trial": trial,
                "game": game_number,
                "opponent": opponent_id,
                "anchor": anchors[opponent_id],
                "challenger_colour": colour,
            },
        ))

    return LocalPractice(
        schedule=Schedule(f"local_makefun_practice_{trial}", games),
        policy=ContestPolicy.from_gauntlet(gauntlet),
        anchors=anchors,
        trial=trial,
        bundle_sha256=bundle_hash,
        gauntlet_sha256=gauntlet_hash,
        reference_sha256=reference_hash,
        elo_floor=int(reference["elo_floor"]),
        elo_cap=int(reference["elo_cap"]),
        kit_root=root,
        reference_dir=trial_root / "reference",
    )


def _kit_reason(record: GameRecord) -> str:
    """Translate the arena's ending vocabulary to the kit scorer's."""
    if record.error:
        code = record.error.rsplit(":", 1)[-1]
        return {"timeout": "time", "resigned": "resigned", "resign": "resigned"}.get(code, "abandoned")
    reasons = {
        "checkmate": "checkmate",
        "stalemate": "stalemate",
        "insufficient": "insufficient_material",
        "repetition": "threefold_repetition",
        "fifty": "fifty_moves",
        "material": "adjudicated",
        "ply_cap": "adjudicated",
        "resign": "resigned",
        "resigned": "resigned",
        "timeout": "time",
        "abandoned": "abandoned",
    }
    if record.termination not in reasons:
        raise ValueError(f"cannot express local termination {record.termination!r} to the kit scorer")
    return reasons[record.termination]


def _kit_outcome(result: str, colour: str) -> str:
    if result == DRAW:
        return "draw"
    return "win" if (result == WHITE_WIN) == (colour == "white") else "loss"


def _kit_moves(record: GameRecord) -> list[str]:
    if not record.pgn:
        raise ValueError(f"game {record.game_id} has no PGN to score")
    game = chess.pgn.read_game(io.StringIO(record.pgn))
    if game is None:
        raise ValueError(f"game {record.game_id} has an unreadable PGN")
    moves = [move.uci() for move in game.mainline_moves()]
    if len(moves) != record.plies:
        raise ValueError(
            f"game {record.game_id} has {len(moves)} plies in its PGN, record says {record.plies}"
        )
    return moves


def score_local_practice(
    practice: LocalPractice,
    schedule: Schedule,
    records: Sequence[GameRecord],
    node: str = "node",
) -> dict[str, Any]:
    """Score local games with the kit's own scorer, not an imitation.

    The arena applies the same Elo formula, but the kit scorer also re-checks
    the opening, every move and the ending reason.  A local-practice run can
    therefore report the kit scorer's columns as validation of its own.
    """
    if len(records) != len(schedule.games):
        raise ValueError(f"have {len(records)} records for {len(schedule.games)} scheduled games")
    scorer = practice.kit_root / "program" / "scorer" / "score.mjs"
    if not scorer.is_file():
        raise FileNotFoundError(f"kit scorer not found: {scorer}")

    games: list[dict[str, Any]] = []
    for spec, record in zip(schedule.games, records):
        if spec.game_id != record.game_id:
            raise ValueError(f"record {record.game_id} does not match scheduled game {spec.game_id}")
        colour = str(spec.tags.get("challenger_colour", ""))
        if colour not in {"white", "black"}:
            raise ValueError(f"game {record.game_id} has invalid colour {colour!r}")
        number = int(spec.tags.get("game", 0))
        if number < 1:
            raise ValueError(f"game {record.game_id} has invalid game number {number!r}")
        games.append({
            "game": number,
            "opponent": str(spec.tags.get("opponent", "")),
            "colour": colour,
            "opening": spec.opening.id,
            "moves": _kit_moves(record),
            "result": record.result,
            "outcome": _kit_outcome(record.result, colour),
            "reason": _kit_reason(record),
        })

    with tempfile.TemporaryDirectory(prefix="tiny-chess-score-") as temporary:
        out = Path(temporary)
        (out / "state.json").write_text(
            json.dumps({"schema": "tiny-chess-01/state/v1", "games": games}),
            encoding="utf-8",
        )
        scores_dir = out / "scores"
        env = dict(os.environ)
        env.update({
            "MAKEFUN_OUTPUT_DIR": str(out),
            "MAKEFUN_REFERENCE_DIR": str(practice.reference_dir),
            "MAKEFUN_SCORES_DIR": str(scores_dir),
        })
        proc = subprocess.run(
            [node, str(scorer)],
            cwd=str(practice.kit_root),
            env=env,
            capture_output=True,
            text=True,
            timeout=120,
        )
        if proc.returncode != 0:
            detail = (proc.stderr or proc.stdout).strip()
            raise ValueError(f"kit scorer rejected the games: {detail}")
        scores_path = scores_dir / "scores.json"
        if not scores_path.is_file():
            raise ValueError("kit scorer exited successfully but wrote no scores.json")
        return json.loads(scores_path.read_text(encoding="utf-8"))


__all__ = ["DEFAULT_KIT", "LocalPractice", "load_local_practice", "score_local_practice"]
