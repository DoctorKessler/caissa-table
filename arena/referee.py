"""Authoritative chess state for the arena.

The arena owns the board; no contestant's claim decides a result. python-chess
is the lab's rules oracle (a workspace dependency only — a contest ``main.py``
may never import it).

The contest's own end conditions are implemented here as a separate policy,
because the official kit is stricter than a library default:

* RULES.txt, "The games": draws by stalemate, by insufficient material (no
  pawn, rook or queen left, and at most one knight or bishop, or only bishops
  all on squares of one colour), by the third occurrence of a position, or by
  100 plies with no capture and no pawn move;
* a game still going after 200 plies from the start position is adjudicated,
  won by the side ahead in material by at least 5 (P1 N3 B3 R5 Q9), else drawn;
* a move that mates wins even when it also makes the third occurrence or the
  hundredth ply.
"""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Any, Mapping

import chess
import chess.pgn

from .models import BLACK_WIN, DRAW, WHITE_WIN

#: The contest's adjudication values (RULES.txt, "The games").
CONTEST_VALUES: dict[int, int] = {
    chess.PAWN: 1,
    chess.KNIGHT: 3,
    chess.BISHOP: 3,
    chess.ROOK: 5,
    chess.QUEEN: 9,
}


class IllegalMove(ValueError):
    """A UCI move the arbiter rejects. Always a game loss for its sender."""


class BadFen(ValueError):
    """A FEN the arbiter cannot build a position from."""


@dataclass(frozen=True)
class ContestPolicy:
    """The rules a game is played under. Defaults are tiny-chess-01's."""

    max_plies: int = 200
    adjudication_margin: int = 5
    move_limit_ms: int = 10_000
    max_trial_seconds: float = 1_800.0
    draw_by_fifty: int = 100  # plies, not moves
    repetition: int = 3
    values: Mapping[int, int] = field(default_factory=lambda: dict(CONTEST_VALUES))

    @classmethod
    def from_gauntlet(cls, env: Mapping[str, Any], **kw: Any) -> "ContestPolicy":
        """Read the env's own gauntlet.json limits, when one is available."""
        return cls(
            max_plies=int(env.get("max_plies", 200)),
            adjudication_margin=int(env.get("adjudication_margin", 5)),
            move_limit_ms=int(env.get("move_limit_ms", 10_000)),
            **kw,
        )


@dataclass(frozen=True)
class Outcome:
    """A terminal game state. ``source`` says who decided it."""

    result: str  # white POV: 1-0 / 0-1 / 1/2-1/2
    reason: str  # checkmate | stalemate | insufficient | repetition | fifty | material | ply_cap
    detail: str = ""

    @property
    def winner(self) -> str | None:
        if self.result == WHITE_WIN:
            return "white"
        if self.result == BLACK_WIN:
            return "black"
        return None


class Referee:
    """A game in progress, replayed move by move and adjudicated by the rules."""

    def __init__(
        self,
        fen: str = chess.STARTING_FEN,
        policy: ContestPolicy | None = None,
        initial_moves: tuple[str, ...] = (),
    ) -> None:
        self.policy = policy or ContestPolicy()
        try:
            self.board = chess.Board(fen)
        except ValueError as err:
            raise BadFen(f"cannot build a position from {fen!r}: {err}") from None
        self.initial_fen = self.board.fen()
        self.moves: list[str] = []
        self.sans: list[str] = []
        self._resigned: str | None = None
        self._forfeit: tuple[str, str, str] | None = None  # (colour, code, detail)
        self._result: Outcome | None = None
        for uci in initial_moves:
            self.apply(uci)
        self._settle()

    # ------------------------------------------------------------------ state
    @property
    def fen(self) -> str:
        return self.board.fen()

    @property
    def ply(self) -> int:
        return len(self.moves)

    @property
    def turn(self) -> str:
        return "white" if self.board.turn == chess.WHITE else "black"

    @property
    def legal_moves(self) -> list[str]:
        return [m.uci() for m in self.board.legal_moves]

    def material(self, colour: str) -> int:
        side = chess.WHITE if colour == "white" else chess.BLACK
        return sum(
            value * len(self.board.pieces(piece, side))
            for piece, value in self.policy.values.items()
        )

    def material_diff(self) -> tuple[int, int]:
        """(white, black) material in contest units."""
        return self.material("white"), self.material("black")

    # ------------------------------------------------------------------ moves
    def apply(self, uci: str) -> None:
        """Play one UCI move. Raises IllegalMove, never corrupts the board."""
        if self._result is not None:
            raise IllegalMove(f"game is already over: {uci}")
        text = (uci or "").strip()
        try:
            move = chess.Move.from_uci(text)
        except ValueError:
            raise IllegalMove(f"not a UCI move: {uci!r}") from None
        if move not in self.board.legal_moves:
            raise IllegalMove(f"illegal move {text} in {self.board.fen()}")
        san = self.board.san(move)
        self.board.push(move)
        self.moves.append(text)
        self.sans.append(san)
        self._settle()

    def resign(self, colour: str) -> None:
        self._resigned = colour
        self._result = Outcome(
            BLACK_WIN if colour == "white" else WHITE_WIN, "resign", f"{colour} resigned"
        )

    def forfeit(self, colour: str, code: str, detail: str = "") -> None:
        """The colour that broke a rule loses; ``code`` names the failure."""
        self._forfeit = (colour, code, detail)
        self._result = Outcome(
            BLACK_WIN if colour == "white" else WHITE_WIN, "forfeit", f"{colour}: {code} {detail}".strip()
        )

    # ------------------------------------------------------------------ result
    def _settle(self) -> None:
        if self._result is not None:
            return
        board = self.board
        # A move that mates wins, even if it also repeats or hits the ply cap.
        if board.is_checkmate():
            self._result = Outcome(
                BLACK_WIN if board.turn == chess.WHITE else WHITE_WIN,
                "checkmate",
                f"{'black' if board.turn == chess.WHITE else 'white'} mates",
            )
            return
        if board.is_stalemate():
            self._result = Outcome(DRAW, "stalemate", "no legal move, not in check")
            return
        # Match the kit's Game.end()/gameEnding() order: rule endings first,
        # then the 200-ply adjudication.  A rule draw on the ply-cap move is a
        # draw, not a material adjudication.
        if contest_insufficient_material(board):
            self._result = Outcome(DRAW, "insufficient", "no mating material")
            return
        if board.is_repetition(self.policy.repetition):
            self._result = Outcome(DRAW, "repetition", f"position repeated {self.policy.repetition}x")
            return
        if board.halfmove_clock >= self.policy.draw_by_fifty:
            self._result = Outcome(DRAW, "fifty", f"{board.halfmove_clock} plies without a pawn move or capture")
            return
        if len(self.moves) >= self.policy.max_plies:
            self._result = self._adjudicate()
            return

    def _adjudicate(self) -> Outcome:
        white, black = self.material_diff()
        diff = white - black
        detail = f"ply cap {self.policy.max_plies}: material {white}-{black} (P1 N3 B3 R5 Q9)"
        if diff >= self.policy.adjudication_margin:
            return Outcome(WHITE_WIN, "material", detail)
        if -diff >= self.policy.adjudication_margin:
            return Outcome(BLACK_WIN, "material", detail)
        return Outcome(DRAW, "ply_cap", detail + ", within the margin")

    def result(self) -> Outcome | None:
        """The contest outcome, if the game is over."""
        return self._result

    def rules_outcome(self) -> Outcome | None:
        """What plain chess says, ignoring adjudication and forfeits.

        Stored beside the contest outcome so a material adjudication is never
        silently presented as a chess result.
        """
        probe = chess.Board(self.initial_fen)
        for uci in self.moves:
            probe.push(chess.Move.from_uci(uci))
        if probe.is_checkmate():
            return Outcome(
                BLACK_WIN if probe.turn == chess.WHITE else WHITE_WIN,
                "checkmate",
                f"{'black' if probe.turn == chess.WHITE else 'white'} mates",
            )
        if probe.is_stalemate():
            return Outcome(DRAW, "stalemate", "no legal move, not in check")
        if probe.is_repetition(3):
            return Outcome(DRAW, "repetition", "position repeated 3x")
        if probe.halfmove_clock >= 100:
            return Outcome(DRAW, "fifty", "100 plies without a capture or pawn move")
        if contest_insufficient_material(probe):
            return Outcome(DRAW, "insufficient", "no mating material")
        return None

    # ------------------------------------------------------------------ export
    def pgn(self, headers: Mapping[str, str] | None = None) -> str:
        game = chess.pgn.Game()
        for key, value in (headers or {}).items():
            game.headers[key.replace("_", " ").title()] = str(value)
        node = game
        for move, _san in zip(self.moves, self.sans):
            node = node.add_variation(chess.Move.from_uci(move))
        if self._result is not None:
            game.headers["Result"] = self._result.result
            node.comment = self._result.reason
        return game.accept(
            chess.pgn.StringExporter(headers=True, variations=False, comments=True)
        )

    def snapshot(self) -> dict[str, Any]:
        return {
            "fen": self.fen,
            "ply": self.ply,
            "turn": self.turn,
            "moves": list(self.moves),
            "sans": list(self.sans),
            "legal_moves": self.legal_moves,
            "result": self._result.result if self._result else None,
            "reason": self._result.reason if self._result else None,
        }


def contest_insufficient_material(board: chess.Board) -> bool:
    """RULES.txt's insufficient-material draw, read literally.

    ``no pawn, rook or queen left, and at most one knight or bishop, or only
    bishops all on squares of one colour``.

    The literal reading is used: at most one minor piece *in total*, or only
    bishops sharing one square colour. That differs from python-chess's own
    ``is_insufficient_material`` for e.g. K+N vs K+N, which python-chess calls
    a draw and this rule calls a play-on. The difference is logged by the
    ``rules_outcome``/``contest_outcome`` pair instead of being hidden.
    """
    for colour in (chess.WHITE, chess.BLACK):
        for piece in (chess.PAWN, chess.ROOK, chess.QUEEN):
            if board.pieces(piece, colour):
                return False
    minors = [
        (piece, square)
        for colour in (chess.WHITE, chess.BLACK)
        for piece in (chess.KNIGHT, chess.BISHOP)
        for square in board.pieces(piece, colour)
    ]
    if len(minors) <= 1:
        return True
    if all(piece == chess.BISHOP for piece, _ in minors):
        colours = {(chess.square_file(square) + chess.square_rank(square)) % 2 for _, square in minors}
        return len(colours) == 1
    return False


__all__ = [
    "BadFen",
    "CONTEST_VALUES",
    "ContestPolicy",
    "IllegalMove",
    "Outcome",
    "Referee",
    "contest_insufficient_material",
]
