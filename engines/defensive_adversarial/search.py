"""Fixed-depth / fixed-node negamax with alpha-beta and quiescence.

No clock is read and no randomness is drawn, so the same position and budget
always give the same move — the contest's replay requirement.
"""

from __future__ import annotations

from .board import Board, kind_of, move_dst, move_promotion, move_src
from .eval import VALUES, evaluate

MATE = 1_000_000
INF = 10**9
EXACT, LOWER, UPPER = 0, 1, 2


class NodeLimit(Exception):
    """The node budget ran out; the partial iteration is discarded."""


class Searcher:
    """Iterative deepening, stopping at the last whole depth before the budget."""

    def __init__(self, board: Board, max_nodes: int = 60_000, max_depth: int = 6) -> None:
        self.board = board
        self.limit = max(0, int(max_nodes))
        self.max_depth = max(1, int(max_depth))
        self.nodes = 0
        self.tt: dict[int, tuple[int, int, int, int]] = {}
        self.killers = [[0, 0] for _ in range(64)]
        self.best_move = 0

    # ------------------------------------------------------------------ public
    def search(self) -> tuple[int, int, int]:
        """(best move, score from the mover's view, nodes searched)."""
        root = self.board.legal_moves()
        if not root:
            return 0, 0, 0
        root.sort()
        if self.limit == 0:
            return root[0], evaluate(self.board), 0
        best = root[0]
        best_score = -INF
        for depth in range(1, self.max_depth + 1):
            try:
                score, move = self._root(depth)
            except NodeLimit:
                break
            best, best_score = move, score
        return best, best_score, self.nodes

    # ------------------------------------------------------------------ root
    def _root(self, depth: int) -> tuple[int, int]:
        moves = self._order(self.board.legal_moves(), self.best_move, 0)
        alpha = -INF
        best = moves[0]
        best_score = -INF
        for move in moves:
            self.board.make(move)
            try:
                score = -self._negamax(depth - 1, -INF, -alpha, 1)
            finally:
                self.board.undo()
            if score > best_score:
                best_score, best = score, move
            if score > alpha:
                alpha = score
        self.best_move = best
        return best_score, best

    # ------------------------------------------------------------------ search
    def _negamax(self, depth: int, alpha: int, beta: int, ply: int) -> int:
        self.nodes += 1
        if self.nodes > self.limit:
            raise NodeLimit
        board = self.board
        if board.halfmove >= 100 or board.is_repetition():
            return 0
        key = board.hash
        entry = self.tt.get(key)
        tt_move = 0
        if entry is not None:
            e_depth, e_value, e_flag, e_move = entry
            tt_move = e_move
            if e_depth >= depth:
                value = e_value
                if value > MATE - 1000:
                    value -= ply
                elif value < -MATE + 1000:
                    value += ply
                if e_flag == EXACT:
                    return value
                if e_flag == LOWER and value >= beta:
                    return value
                if e_flag == UPPER and value <= alpha:
                    return value
        if depth <= 0:
            return self._qsearch(alpha, beta, ply, 0)
        moves = board.legal_moves()
        if not moves:
            return -MATE + ply if board.in_check() else 0
        if board.in_check() and ply < 12:
            depth += 1  # one bounded check extension, never a recursion spiral
        alpha_orig = alpha
        best = -INF
        best_move = 0
        for move in self._order(moves, tt_move, ply):
            board.make(move)
            try:
                score = -self._negamax(depth - 1, -beta, -alpha, ply + 1)
            finally:
                board.undo()
            if score > best:
                best, best_move = score, move
            if score > alpha:
                alpha = score
                if alpha >= beta:
                    if not board.is_capture(move) and not move_promotion(move):
                        slot = self.killers[ply % 64]
                        if slot[0] != move:
                            slot[1] = slot[0]
                            slot[0] = move
                    break
        flag = EXACT
        if best <= alpha_orig:
            flag = UPPER
        elif best >= beta:
            flag = LOWER
        stored = best
        if stored > MATE - 1000:
            stored += ply
        elif stored < -MATE + 1000:
            stored -= ply
        self.tt[key] = (depth, stored, flag, best_move)
        return best

    def _qsearch(self, alpha: int, beta: int, ply: int, qdepth: int) -> int:
        self.nodes += 1
        if self.nodes > self.limit:
            raise NodeLimit
        board = self.board
        if board.halfmove >= 100 or board.is_repetition():
            return 0
        if qdepth >= 6:
            return evaluate(board)
        stand = evaluate(board)
        in_check = board.in_check()
        if not in_check:
            if stand >= beta:
                return stand
            if stand > alpha:
                alpha = stand
        moves = board.legal_moves()
        if in_check:
            if not moves:
                return -MATE + ply
        else:
            moves = [m for m in moves if board.is_capture(m) or move_promotion(m)]
        best = -INF if in_check else alpha
        for move in self._order(moves, 0, ply):
            board.make(move)
            try:
                score = -self._qsearch(-beta, -alpha, ply + 1, qdepth + 1)
            finally:
                board.undo()
            if score > best:
                best = score
            if score > alpha:
                alpha = score
            if alpha >= beta:
                break
        return best if in_check else alpha

    # ------------------------------------------------------------------ order
    def _order(self, moves: list[int], tt_move: int, ply: int) -> list[int]:
        if len(moves) < 2:
            return moves
        board = self.board
        slot = self.killers[ply % 64]

        def key(move: int) -> tuple[int, int, int]:
            if move == tt_move:
                return (0, 0, 0)
            if board.is_capture(move):
                victim = board.sq[move_dst(move)]
                victim_value = VALUES.get(kind_of(victim), 0) if victim else VALUES[1]
                attacker = board.sq[move_src(move)]
                return (1, -victim_value, VALUES.get(kind_of(attacker), 0))
            promotion = move_promotion(move)
            if promotion:
                return (2, -VALUES.get(promotion, 0), 0)
            if move == slot[0]:
                return (3, 0, 0)
            if move == slot[1]:
                return (4, 0, 0)
            return (5, 0, move)

        return sorted(moves, key=key)


def choose_move(board: Board, max_nodes: int = 60_000, max_depth: int = 6) -> tuple[int, int, int]:
    return Searcher(board, max_nodes, max_depth).search()


__all__ = ["EXACT", "LOWER", "MATE", "NodeLimit", "Searcher", "UPPER", "choose_move"]
