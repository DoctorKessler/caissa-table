"""Recheck screened house mistakes and actual replies with a deeper UCI search.

Finite searches are estimates. FEN-based searches omit pre-position repetition
history; do not use this script to make claims about repetition-dependent lines.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path

import chess
import chess.engine


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--input', required=True)
    p.add_argument('--output', required=True)
    p.add_argument('--engine', required=True)
    p.add_argument('--nodes', type=int, default=200000)
    p.add_argument('--house-gap', type=int, default=0,
                   help='minimum preliminary score difference in centipawns')
    p.add_argument('--max-positions', type=int, default=0)
    args = p.parse_args()
    if args.nodes < 1 or args.max_positions < 0:
        p.error('nodes must be positive and max-positions nonnegative')
    source = Path(args.input)
    payload = json.loads(source.read_text(encoding='utf-8'))
    rows = [r for r in payload['positions'] if r.get('reply_actual')
            and r['difference_cp'] >= args.house_gap]
    if args.max_positions:
        rows = rows[:args.max_positions]
    engine_file = Path(args.engine).resolve()
    results = []
    with chess.engine.SimpleEngine.popen_uci(str(engine_file)) as engine:
        engine.configure({'Threads': 1, 'Hash': 32})
        def analyze(board, root=None):
            engine.configure({'Clear Hash': None})
            opts = {'root_moves': [root]} if root else {}
            info = engine.analyse(board, chess.engine.Limit(nodes=args.nodes), **opts)
            return {'cp': info['score'].pov(board.turn).score(mate_score=20000),
                    'move': info['pv'][0].uci(), 'pv': [m.uci() for m in info['pv'][:10]],
                    'nodes': info['nodes'], 'depth': info['depth']}
        for i, row in enumerate(rows, 1):
            board = chess.Board(row['fen'])
            move = chess.Move.from_uci(row['house_move'])
            if move not in board.legal_moves:
                raise ValueError(f'illegal house move at {row["pgn"]} ply {row["ply"]}')
            house_best, house_played = analyze(board), analyze(board, move)
            board.push(move)
            reply = chess.Move.from_uci(row['reply_actual'])
            if reply not in board.legal_moves:
                raise ValueError(f'illegal reply at {row["pgn"]} ply {row["ply"]}')
            bot_best, bot_played = analyze(board), analyze(board, reply)
            results.append({**row, 'house_best': house_best, 'house_played': house_played,
                'house_loss_cp': house_best['cp'] - house_played['cp'],
                'bot_best': bot_best, 'bot_played': bot_played,
                'bot_loss_cp': bot_best['cp'] - bot_played['cp']})
            if i % 10 == 0:
                print(f'rechecked {i}/{len(rows)} positions', flush=True)
    with engine_file.open('rb') as f:
        engine_hash = hashlib.file_digest(f, 'sha256').hexdigest()
    output = {'schema': 'arena/house-mistakes-refined/v1',
        'source_sha256': hashlib.sha256(source.read_bytes()).hexdigest(),
        'engine': str(engine_file), 'engine_sha256': engine_hash,
        'nodes_per_search': args.nodes, 'hash_clear_between_searches': True,
        'caveat': 'Finite search with FEN only: earlier repetition history is unavailable; scores are estimates.',
        'positions': results}
    out = Path(args.output)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(output, indent=2), encoding='utf-8')
    print(f'wrote {len(results)} positions to {out}')


if __name__ == '__main__':
    main()
