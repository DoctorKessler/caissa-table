"""A tiny UCI front end over the candidate engine.

It exists so the arena's UCIProcessAdapter is tested against a real UCI
dialogue without requiring an external binary. Lab-only; the contest entry
never speaks UCI.
"""

from __future__ import annotations

import sys

import chess

from engines.defensive_adversarial.engine import choose

DEFAULT_NODES = 40_000


def _position(parts: list[str]) -> chess.Board:
    board = chess.Board()
    if not parts:
        return board
    if parts[0] == "startpos":
        rest = parts[1:]
        if rest and rest[0] == "moves":
            rest = rest[1:]
        for uci in rest:
            board.push(chess.Move.from_uci(uci))
        return board
    if parts[0] == "fen":
        fen_parts = []
        index = 1
        while index < len(parts) and parts[index] != "moves":
            fen_parts.append(parts[index])
            index += 1
        board = chess.Board(" ".join(fen_parts))
        if index < len(parts) and parts[index] == "moves":
            for uci in parts[index + 1 :]:
                board.push(chess.Move.from_uci(uci))
        return board
    return board


def main() -> int:
    board = chess.Board()
    history: list[str] = []
    for raw in sys.stdin:
        line = raw.strip()
        if not line:
            continue
        if line == "uci":
            print("id name TinyChessLab-0.1", flush=True)
            print("id author Tiny Chess Lab", flush=True)
            print("uciok", flush=True)
        elif line == "isready":
            print("readyok", flush=True)
        elif line == "ucinewgame":
            board = chess.Board()
            history = []
        elif line.startswith("position"):
            parts = line.split()
            board = _position(parts[1:])
            history = []
        elif line.startswith("go"):
            parts = line.split()
            nodes = DEFAULT_NODES
            if "nodes" in parts:
                try:
                    nodes = int(parts[parts.index("nodes") + 1])
                except (ValueError, IndexError):
                    pass
            reply = choose(board.fen(), tuple(history), {"nodes": nodes, "depth": 6})
            print(f"info score cp {reply.get('score_cp', 0)} nodes {reply.get('nodes', 0)}", flush=True)
            print(f"bestmove {reply.get('uci') or '(none)'}", flush=True)
        elif line == "quit":
            break
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
