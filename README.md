# Tiny Chess Lab

A playable Godot chess game, a local bot-vs-bot arena, and a forge that turns a
readable engine into a single self-contained `main.py` for the historical
**make.fun `tiny-chess-01`** contest.

Three workstreams live here, deliberately separated, with one art pipeline feeding
the game:

| Surface | Path | Rules |
| --- | --- | --- |
| **Game** (playable) | `game/`, `src/Caissa.Core/`, `services/tts/` | Godot 4.7 .NET + C#; engines are separate UCI processes |
| **Lab** (this repo) | `arena/`, `forge/`, `engines/`, `tests/` | Anything goes: libraries, pytest, SQLite, FastAPI |
| **Entry** (a nested repo) | `submission/` | One `main.py`, ≤ 4,096 B, Python 3.13 stdlib only |
| **Art** (tooling) | `blender/`, `game/godot/assets/models/` | Blender 5.2 + MCP; `.blend` sources, GLB exports |

`submission/` is its own git repository with its own history. At release time it
must be pushed to a repository created outside this lab; nothing in the entry may
read a file from this repo, and the packed `main.py` is the only file the contest
executes.

Agents working here must follow [`AGENTS.md`](AGENTS.md), including its
**agent-readable surfaces** rule: every feature gets a typed entry point, a
docstring covering inputs/outputs/failures, and self-describing data with
provenance, so the next agent can use it without reading the whole repo.

## Quickstart

Playable game (dependencies are already installed; see `game/README.md`):

```bash
dotnet build game/godot/CaissaGame.csproj
python scripts/start_llm.py               # optional: local dialogue (Ctrl+C stops it)
python scripts/start_tts.py --check       # optional: Chatterbox Turbo voice
"C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64.exe" --path game/godot
```

Art (Blender 5.2 LTS, project-relative paths, GLB export into Godot):

```bash
python scripts/open_blender.py            # open blender/caissa_table.blend
python scripts/blender_mcp_ping.py        # verify the local MCP socket
python scripts/blender_mcp_ping.py --command get_addon_info
```

See [`blender/README.md`](blender/README.md) for the MCP protocol, export contract,
safety rules and troubleshooting.

Lab:

```bash
# Python 3.13 is provisioned by uv into .venv
./.venv/Scripts/python.exe -m pytest tests -q        # legality, arbiter, forge gates
./.venv/Scripts/python.exe -m arena.cli bots         # registry
./.venv/Scripts/python.exe -m arena.cli book         # 40 real kit openings
./.venv/Scripts/python.exe -m arena.cli duel --white material --black compact --games 2 --report
./.venv/Scripts/python.exe -m arena.cli serve        # dashboard on :8000
```

Forge:

```bash
./.venv/Scripts/python.exe -m forge.cli build --id compact-001 --engine compact --nodes 50000
./.venv/Scripts/python.exe -m forge.cli audit        # committed snapshot gate
./.venv/Scripts/python.exe -m forge.cli test --official
./.venv/Scripts/python.exe -m forge.cli grade        # needs Docker (absent here)
```

## Layout

```
AGENTS.md         binding rules for agents; read it first
CODEX_HANDOFF.md  handoff for a new agent: architecture, engine internals, build/test loop
game/godot/       Godot 4.7 .NET project: table UI, board, characters, audio
src/Caissa.Core/  C# referee, UCI bridge, dialogue, TTS and rating clients
services/tts/     Chatterbox Turbo HTTP service (Python 3.11, CUDA)
blender/          Blender 5.2 art stage, MCP docs, GLB export staging
arena/            referee, runner, adapters, scheduler, storage, metrics, CLI, FastAPI
  adapters/       python callable/subprocess, UCI, scripted, failure, official env
  sandbox/        process worker + the Windows SIGTERM preload for the kit server
forge/            source builder, packer, audits, protocol/perf/replay tests, CLI
engines/          defensive_adversarial (readable), compact (size-first), baselines
config/           contest rule snapshot, arena settings, bot registry, openings
kit/              the downloaded official kit (never edited)
artifacts/        builds, reports, SQLite databases, traces
tests/            pytest suites and fixtures
submission/       the entry repo (main.py + LICENSE + README)
```

## Contest facts (from the kit, 2026-11-22)

- `main.py` ≤ 4,096 bytes **as committed**; whole snapshot ≤ 8,192 bytes; no file > 4,096.
- Python 3.13, stdlib only, one CPU, 512 MB, 10 s/move, 1,800 s per trial.
- Fixed depth or node budget. No wall-clock decisions, no model calls, no network.
- Six games per practice trial against the house; practice floor Elo **1,154**.
- Five attempts per day, ten total; deadline **2026-11-24T17:00:00Z**.
- Anchor ladder: d2 855, d3 1073, d4 1199, nodes-100k 1392, 250k 1497, 500k 1596,
  1M 1667, 2M 1712; ceiling 2112.

The rule snapshot in `config/contest-2026-11-22.yaml` quotes the kit for each of
these numbers. `forge/spec.py` validates it before any build.

## Status

- **Game:** a playable Godot .NET vertical slice exists. It has a perft-tested
  C# referee, five calibrated Caissa opponents, local LLM lines, a task-gated
  Zero chat, Chatterbox Turbo voice, match archives and in-game Glicko-2 via the
  Python ledger. A
  pinned Windows export-template installer, preset and headless smoke verifier
  are checked in; the exported 190 MB single-file exe starts with Caissa, the
  catalog and the GGUF beside it. The Windows package also carries the rating
  interpreter and the separate Stockfish analysis executable.
  `docs/GAME_RUNTIME.md` covers the package layout and optional voice service.
- **Art:** `blender/caissa_table.blend` is the project-relative staging scene
  (Blender 5.2.3 LTS), with a verified MCP listener on `127.0.0.1:9876` and a GLB
  path into `game/godot/assets/models/`. See `blender/README.md`.

> **Starting work here?** Read [`CODEX_HANDOFF.md`](CODEX_HANDOFF.md) before the
> documents in `docs/`. It explains the components, how the engine and arena fit
> together, how to build and test an iteration, and what has already been tried
> and rejected. The list below is only the current scoreboard.

- Arena: duel, round-robin, gauntlet, probes, replay verification, reports, dashboard.
  The official env server is driven for real; `arena.cli trial` imports its
  `state.json` into the same SQLite store as local games.
- Forge: the shipped entry is **3,819 B** (cap 4,096); snapshot 5,503 B across
  three files; committed at `submission` `ec66595`.
- Practice trial, 2026-11-22, `trial-0`: **1 W, 3 D, 2 L — Elo 1,191** against the
  1,154 floor, 375 s of the 1,800 s budget. Record: `artifacts/trials/trial-0-compact25.json`
  (reconstructed from that run's `state.json`; it predates the record writer). The
  same score reproduced in two later `forge test --official` runs.
- A 60k-node build scored 1 W, 1 D, 4 L (Elo 997) in 964 s and was rejected;
  its record is kept beside the winner. Six games is a small sample — the two
  results differ by more than the search change plausibly explains.
- `forge grade --driver docker` is **blocked**: Docker is not installed. The kit
  also refuses `--driver process` for this entry ("the process sandbox runs node22
  only (python3.13 runs only inside Docker)"), so no local `grade-local` exists.
  Nothing here simulates that grade; the six-game trial above is the evidence.
- The contest window has passed. The entry is kept as-is for the record; it is
  no longer the active workstream. The playable game lives in `game/`.
