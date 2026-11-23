# Protocol

Two protocols matter: the **official** one the kit speaks, and the **local**
adapters the arena uses to run engines quickly.

## Official (authority: `kit/.../program/env/server.mjs`)

The bot is an HTTP **server**; the environment is the client.

| Method | Path | Body | Reply |
| --- | --- | --- | --- |
| POST | `/game` | `{}` | ack |
| POST | `/move` | `{"game": id, "move": uci}` | `{"move": uci}` |
| POST | `/resign` | `{"game": id}` | ack |

- The bot reads `MAKEFUN_ENV_URL`, `MAKEFUN_PROMPT_FILE`, `MAKEFUN_TRIAL_SEED`,
  `PYTHONHASHSEED` and serves on a port it chooses.
- `/move` carries the opponent's move (or `null`/absent at the start). The reply's
  `move` is a UCI string; an illegal or missing move forfeits.
- Timeouts are enforced by the environment. The bot never sees a clock.

The lab launches the server with a **preload** (`arena/sandbox/env_preload.mjs`)
that translates a `stop` file into `SIGTERM` on Windows, where `terminate()`
cannot be delivered gracefully. The kit is not modified.

Export: after the trial the environment writes `<state>/export/state.json`
(`schema: tiny-chess-01/state/v1`), which `arena.adapters.official_env` imports
into SQLite. Scores come from the scorer's `scores.json`
(`elo, working, wins, draws, losses, spare_plies`).

## Local adapters

| Kind | Entry | Use |
| --- | --- | --- |
| `python_callable` | `module:function` | in-process, trusted lab engines |
| `python_subprocess` | `module:function` | hard isolation; killed on timeout |
| `uci` | command string | foreign engines (`engines/uci_wrapper.py`) |
| `scripted` | `moves: [...]` | deterministic tests |
| `failure` | `mode: crash/illegal/garbage/timeout` | forfeit classification tests |
| `official_env` | trial directory | the kit end-to-end |

Every local engine implements:

```python
def choose(fen: str, moves: list[str], limits: dict) -> dict:
    return {"uci": "e2e4", "nodes": 1234}
```

`moves` is the full move list from the start position, so an engine may replay it
instead of parsing the FEN. `limits` carries `nodes` and `depth`; a contest entry
must honour a fixed budget from it and never a clock.

## Game identity

`(white_version, black_version, opening, game_id)` — a change to either bot's
source or settings changes its version key, so results from different builds are
never silently mixed.
