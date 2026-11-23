"""Scan saved arena PGNs for house moves that a reference engine evaluates poorly.

Run from the lab; this module is never part of the contest entry. Results are
finite-search estimates, not proofs. The house identity comes from PGN headers.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path

import chess
import chess.engine
import chess.pgn


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--engine', required=True, help='path to a UCI reference engine')
    parser.add_argument('--pgn', action='append', required=True, help='saved arena PGN; repeatable')
    parser.add_argument('--out', required=True)
    parser.add_argument('--nodes', type=int, default=100000)
    parser.add_argument('--first-ply', type=int, default=9)
    parser.add_argument('--last-ply', type=int, default=60)
    parser.add_argument('--threshold', type=int, default=80)
    args = parser.parse_args()
    if args.nodes < 1 or args.first_ply < 1 or args.last_ply < args.first_ply:
        parser.error('invalid node count or ply range')
    engine_path = Path(args.engine).resolve()
    files = [Path(x).resolve() for x in args.pgn]
    results = []
    with chess.engine.SimpleEngine.popen_uci(str(engine_path)) as engine:
        engine.configure({'Threads': 1, 'Hash': 32})
        for file in files:
            with file.open(encoding='utf-8') as source:
                game = chess.pgn.read_game(source)
            if game is None or game.errors:
                raise ValueError(f'invalid PGN {file}: {getattr(game, "errors", None)}')
            white_house = 'house' in game.headers.get('White', '').lower()
            black_house = 'house' in game.headers.get('Black', '').lower()
            if white_house == black_house:
                raise ValueError(f'expected one house player in {file}')
            side = chess.WHITE if white_house else chess.BLACK
            board = game.board()
            moves = list(game.mainline_moves())
            for ply, move in enumerate(moves, 1):
                if args.first_ply <= ply <= args.last_ply and board.turn == side:
                    limit = chess.engine.Limit(nodes=args.nodes)
                    engine.configure({'Clear Hash': None})
                    best = engine.analyse(board, limit)
                    engine.configure({'Clear Hash': None})
                    played = engine.analyse(board, limit, root_moves=[move])
                    score = lambda item: item['score'].pov(side).score(mate_score=20000)
                    best_score, played_score = score(best), score(played)
                    if best_score - played_score >= args.threshold:
                        results.append({'pgn': str(file), 'ply': ply, 'fen': board.fen(),
                            'house': game.headers['White' if side == chess.WHITE else 'Black'],
                            'game_result': game.headers.get('Result'),
                            'house_move': move.uci(), 'reference_move': best['pv'][0].uci(),
                            'house_san': board.san(move),
                            'house_piece': board.piece_at(move.from_square).symbol().lower(),
                            'house_capture': board.is_capture(move),
                            'house_check': board.gives_check(move),
                            'reply_actual': moves[ply].uci() if ply < len(moves) else None,
                            'reply_reference': played['pv'][1].uci() if len(played['pv']) > 1 else None,
                            'reference_cp': best_score, 'played_cp': played_score,
                            'difference_cp': best_score - played_score,
                            'played_pv': [m.uci() for m in played['pv'][:10]]})
                board.push(move)
            print(f'scanned {file.name}', flush=True)
    output = {'schema': 'arena/house-mistakes/v1', 'engine': str(engine_path),
        'engine_sha256': hashlib.file_digest(engine_path.open('rb'), 'sha256').hexdigest(),
        'nodes_per_search': args.nodes, 'threads': 1, 'first_ply': args.first_ply,
        'last_ply': args.last_ply, 'threshold_cp': args.threshold,
        'pgn_sha256': {str(p): hashlib.sha256(p.read_bytes()).hexdigest() for p in files},
        'caveat': 'Finite searches with independent transposition tables; scores are estimates, not proofs.',
        'positions': sorted(results, key=lambda row: -row['difference_cp'])}
    path = Path(args.out)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(output, indent=2), encoding='utf-8')
    print(f"wrote {len(results)} candidate mistakes to {path}")


if __name__ == '__main__':
    main()
