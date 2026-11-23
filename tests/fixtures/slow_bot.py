"""Sleeps past any reasonable move clock, then plays a legal move."""

import time


def choose(fen, moves=(), limits=None):
    time.sleep(2.0)
    import chess

    board = chess.Board(fen)
    return next(iter(board.legal_moves)).uci()
