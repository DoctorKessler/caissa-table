"""Shared value types for the arena.

Nothing here is the official make.fun protocol: the wire format lives in
``arena.adapters.official_env`` and is transcribed from the kit's RULES.txt.
These types are the lab's own common contract between adapters and the runner.
"""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Any, Mapping, Sequence

WHITE_WIN = "1-0"
BLACK_WIN = "0-1"
DRAW = "1/2-1/2"

#: Error codes a turn or a game can end with. Kept as strings for the database.
ILLEGAL_MOVE = "illegal_move"
NO_RESPONSE = "no_response"
TIMEOUT = "timeout"
CRASH = "crash"
INVALID_PROTOCOL = "invalid_protocol"
RESIGNED = "resigned"
ABANDONED = "abandoned"

#: Error codes that lose the game for the bot that produced them.
FORFEIT_CODES = frozenset({ILLEGAL_MOVE, NO_RESPONSE, TIMEOUT, CRASH, INVALID_PROTOCOL})


@dataclass(frozen=True)
class BotSpec:
    """A registered, pinned bot.

    ``source_sha256`` is the digest of the bytes that actually decide moves
    (a .py/.exe/binary, or every .py file under ``path``). Two bots with the
    same name and different digests are different versions, by construction.
    """

    id: str
    name: str
    kind: str  # python_callable | python_subprocess | uci | official_entry
    entry: str | None = None  # "module:function" for python adapters
    path: str | None = None  # executable, script or entry repository
    settings: Mapping[str, Any] = field(default_factory=dict)
    source_sha256: str | None = None
    commit_sha: str | None = None
    notes: str = ""
    unavailable: str | None = None

    @property
    def version(self) -> str:
        digest = (self.source_sha256 or "unhashed")[:12]
        return f"{self.id}@{digest}"

    def limits(self) -> dict[str, Any]:
        return dict(self.settings or {})


@dataclass(frozen=True)
class TurnRequest:
    """One decision. ``moves_uci`` is the full game history from the start FEN."""

    game_id: str
    initial_fen: str
    moves_uci: tuple[str, ...]
    fen: str
    side_to_move: str  # "white" | "black"
    ply: int = 0
    limits: Mapping[str, Any] = field(default_factory=dict)

    @property
    def history(self) -> tuple[str, ...]:
        return self.moves_uci


@dataclass(frozen=True)
class TurnReply:
    uci: str
    nodes: int | None = None
    score_cp: int | None = None
    mate: int | None = None
    principal_variation: tuple[str, ...] = ()
    raw: Mapping[str, Any] | None = None


@dataclass
class TurnRecord:
    ply: int
    mover: str  # "white" | "black"
    fen_before: str
    uci: str | None
    fen_after: str | None
    elapsed_ms: float
    nodes: int | None = None
    score_cp: int | None = None
    pv: tuple[str, ...] = ()
    error: str | None = None
    detail: str = ""


@dataclass(frozen=True)
class Opening:
    id: str
    name: str
    moves: tuple[str, ...]
    split: str = "main"

    @property
    def start_fen(self) -> str:
        import chess

        board = chess.Board()
        for uci in self.moves:
            board.push_uci(uci)
        return board.fen()


@dataclass
class GameSpec:
    """One scheduled game, colours already assigned."""

    game_id: str
    white: BotSpec
    black: BotSpec
    opening: Opening
    seed: int = 0
    round: int = 0
    experiment_id: str | None = None
    tags: Mapping[str, Any] = field(default_factory=dict)


@dataclass
class GameRecord:
    game_id: str
    white: str
    black: str
    white_version: str
    black_version: str
    opening_id: str
    opening_name: str
    opening_moves: tuple[str, ...]
    seed: int
    result: str  # white POV: 1-0 / 0-1 / 1/2-1/2
    termination: str  # checkmate | stalemate | repetition | fifty | material | ply_cap | forfeit | resign | abandoned
    reason: str  # human-readable
    plies: int
    final_fen: str
    turns: list[TurnRecord] = field(default_factory=list)
    pgn: str = ""
    error: str | None = None
    experiment_id: str | None = None
    created_utc: str = ""

    @property
    def white_points(self) -> float:
        return 1.0 if self.result == WHITE_WIN else 0.0 if self.result == BLACK_WIN else 0.5


@dataclass
class TrialResult:
    """One official-env trial: the real 6- or 8-game practice/final shape."""

    bot: str
    instance: str
    games: list[GameRecord] = field(default_factory=list)
    wins: int = 0
    draws: int = 0
    losses: int = 0
    elo: int | None = None
    spare_plies: int = 0
    working: int = 0
    scores: Mapping[str, Any] = field(default_factory=dict)
    state_path: str | None = None
    transcript_path: str | None = None
    duration_s: float = 0.0
    error: str | None = None

    @property
    def points(self) -> float:
        return self.wins + 0.5 * self.draws

    def summary(self) -> str:
        if self.error:
            return f"{self.bot} on {self.instance}: ERROR {self.error}"
        return (
            f"{self.bot} on {self.instance}: {self.wins}W {self.draws}D {self.losses}L "
            f"elo={self.elo} spare_plies={self.spare_plies} in {self.duration_s:.1f}s"
        )


def normalize_result(result: str) -> str:
    """Accept 1-0/0-1/1/2-1/2 and common aliases; return the white-POV result."""
    r = result.strip()
    if r in {WHITE_WIN, BLACK_WIN, DRAW}:
        return r
    low = r.lower()
    if low in {"white", "w", "white_win"}:
        return WHITE_WIN
    if low in {"black", "b", "black_win"}:
        return BLACK_WIN
    if low in {"draw", "d", "tie"}:
        return DRAW
    raise ValueError(f"not a chess result: {result!r}")


def outcome_for(result: str, colour: str) -> str:
    """The contest's word for a colour: win, draw or loss."""
    if result == DRAW:
        return "draw"
    white_won = result == WHITE_WIN
    return "win" if (colour == "white") == white_won else "loss"


def elo_performance(points: float, anchors: Sequence[int], floor: int = 0, cap: int = 2112) -> int:
    """The kit's per-trial rating calculation, including its rounding rules."""
    import math

    if floor >= cap:
        raise ValueError("floor must be below cap")
    if not anchors:
        return floor

    def expected(r: float) -> float:
        return sum(1.0 / (1.0 + 10.0 ** ((a - r) / 400.0)) for a in anchors)

    if expected(floor) >= points:
        return floor
    if expected(cap) <= points:
        return cap
    lo, hi = float(floor), float(cap)
    for _ in range(100):
        mid = (lo + hi) / 2.0
        if expected(mid) < points:
            lo = mid
        else:
            hi = mid
    # JavaScript Math.round rounds positive half values upward; Python round
    # uses ties-to-even, so floor(x + 0.5) mirrors the kit here.
    return min(cap, max(floor, math.floor((lo + hi) / 2.0 + 0.5)))


__all__ = [
    "ABANDONED",
    "BLACK_WIN",
    "BotSpec",
    "CRASH",
    "DRAW",
    "FORFEIT_CODES",
    "GameRecord",
    "GameSpec",
    "ILLEGAL_MOVE",
    "INVALID_PROTOCOL",
    "NO_RESPONSE",
    "Opening",
    "RESIGNED",
    "TIMEOUT",
    "TrialResult",
    "TurnRecord",
    "TurnReply",
    "TurnRequest",
    "WHITE_WIN",
    "elo_performance",
    "normalize_result",
    "outcome_for",
]
