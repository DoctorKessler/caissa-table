# A Piece Between Worlds

A playable, offline-first chess game: a legal C# referee, a Caissa UCI opponent,
an in-character local LLM, Chatterbox Turbo voice and the lab's Glicko-2 rating
ledger. The arena and contest entry in the repository root are unchanged.

## What is wired

```
Godot 4.7.2 .NET (C#, game/godot)
  ├─ Caissa.Core referee (Gera.Chess, perft-tested)
  ├─ UCI process ── engines/caissa/caissa.exe        (MIT, shipped separate)
  ├─ dialogue ───── game-owned llama.cpp :8080 + Qwen3.5-4B Q4_K_M (Apache-2.0)
  ├─ zero chat ──── narrative backend + llama.cpp (audible canon only)
  ├─ speech ─────── Chatterbox Turbo :8765            (MIT)
  └─ rating ─────── python -m rating.cli → user://rating.sqlite3 (Windows export)
```

- The engine is always a separate process speaking UCI. Stockfish follows the
  same rule (`STOCKFISH_PATH`); it is GPLv3 and never linked into the game.
- The opponent dialogue LLM only receives referee facts and never chooses a
  move. Offline or invalid output falls back to fact-safe canned lines.
- **Ask Zero** is a training chat in the right panel. Its prompt contains only
  task-unlocked `player_may_hear` lore, the current task, interaction/result
  counts and a sanitized current-game observation with FEN, up to 40 recent
  plies and recent UI events. Locked lore, `forbidden_spoiler_ids` and hidden
  bot ratings are never sent. Evaluate uses the separate fixed-node Stockfish
  process and labels its score as an estimate. Zero asks for a substantive
  reflection or a request for insight
  before opening the next lore tier.
- Ratings come from the existing Python CLI, one Glicko-2 period per game, on
  the measured `standard-rapid-v1` pool. The game never invents a rating.
- Finished games are archived to `data/games/<match_id>.pgn` and `.json`.
- Qwen3.5-4B remains the selected dialogue model. The Qwen3-8B Q4_K_M
  candidate fit alongside Godot and Chatterbox but was slower and only
  marginally different on dialogue checks; see
  [`../docs/GAME_RUNTIME.md`](../docs/GAME_RUNTIME.md#dialogue-model-decision-2026-11-23).

## Run it

Prerequisites: .NET 8 SDK (installed), the Godot **.NET** build at
`C:\Users\cvmat\Desktop\Godot Stuff\Godot .Net\Godot_v4.7.2-stable_mono_win64.exe`,
and the workspace Python `.venv`.

```bash
# 1. Build the C# assembly (Godot can also build on play)
dotnet build game/godot/CaissaGame.csproj

# 2. Install/verify local AI (pinned sizes and hashes are checked before extraction)
python scripts/setup_ai.py --all

# 3. Optional dev services; the game starts its bundled LLM if this is absent
python scripts/start_llm.py             # dev server, auto GPU/CPU (Ctrl+C stops it)
python scripts/start_tts.py --check      # Chatterbox Turbo on 127.0.0.1:8765

# 4. Open the project and press F5
"C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64.exe" \
  --path game/godot
```

`GameRoot` checks the configured loopback URL first. If no service is running it
starts the bundled `llama/llama-server.exe`, probes CUDA, falls back to
`llama/cpu/llama-server.exe`, waits for health, and stops the owned child on
exit. In the repository it also resolves `tools/llama.cpp`; `start_llm.py` is a
supervised development convenience that stops its server when you interrupt it,
not a target-machine requirement. Use
`CAISSA_LLM_URL` to intentionally attach to a different external service. See
`docs/GAME_RUNTIME.md` for the measured latency and the GPU-less target check.

Headless import check (no window, no game logic):

```bash
"C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64_console.exe" \
  --headless --editor --quit --path game/godot
```

## Controls

- Click a piece, then a highlighted destination. Promotions auto-queen.
- **New game** restarts against the selected opponent; **Resign** ends the game.
- The opponent picker lists the five calibrated Caissa budgets. Their ratings are
  in-game values from `config/rating-pools.yaml`, not FIDE or Lichess ratings.
- **Voice** toggles Chatterbox playback; text always appears.
- Type in **Ask Zero** and press Enter or **Ask**. The phase line shows the
  current phase, W/D/L and open lore topics. The gold task line shows what Zero
  needs next; a reflection needs a sentence or two, not a question. Finish the
  required games and complete available tasks to unlock lore. The prologue ends
  after game 30 with Zero's instruction to send the file to Coty; conversation
  tasks do not block the assessment or ending.

## Configuration

`config/game-bots.json` is the only game catalog: character names, voices, node
budgets, measured ratings and the rating-pool opponent id. `CatalogTests` checks
the ids, budgets and ratings against the lab's calibrated pool.

Environment overrides:

| Variable | Purpose |
| --- | --- |
| `CAISSA_ENGINE_PATH` | Caissa executable |
| `STOCKFISH_PATH` | Override the packaged or workspace Stockfish executable |
| `CAISSA_REPO_ROOT` | Workspace root for config, Python and data |
| `CAISSA_BOT_CONFIG` | Alternate catalog path |
| `CAISSA_LLM_URL` | Override the llama.cpp URL |
| `CAISSA_LLM_MODEL` | Bundled GGUF path |
| `CAISSA_LLAMA_SERVER` | Bundled CUDA llama-server path |
| `CAISSA_LLAMA_CPU_SERVER` | Bundled CPU llama-server path |
| `CAISSA_LLAMA_BACKEND` | `auto`, `gpu`, or `cpu` supervisor selection |
| `CAISSA_LLM_LOG` | Owned child log path |
| `CAISSA_TTS_URL` | Override the Chatterbox Turbo URL |
| `CAISSA_TTS_DEVICE` | PyTorch device for the bundled service (`cuda` by default; `cpu` is an opt-in fallback) |
| `CAISSA_TTS_MODEL_DIR` | Override the bundled local model snapshot directory |
| `CAISSA_TTS_LOG` | Bundled Chatterbox child log path |

The dialogue/TTS URLs also live in the catalog's `services` block.

## Verification

```bash
# Offline tests (UCI/rating/LLM/TTS integration tests skip unless enabled)
dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj

# Full local run, with both services started above
export CAISSA_TEST_ENGINES=1 CAISSA_TEST_RATING=1 CAISSA_TEST_LLM=1 CAISSA_TEST_TTS=1
dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj

python -m pytest tests -q        # the lab's Python suite, unchanged
python scripts/setup_ai.py --verify     # rechecks archives, manifests and model
python scripts/verify_windows_export.py  # staged export + real TTS and owned LLM smoke
```

## Windows export

Templates are pinned by URL, size and SHA-256. Install them once per build
machine (they live in the per-user Godot data directory):

```bash
python scripts/install_godot_templates.py --check
python scripts/install_godot_templates.py
```

`game/godot/export_presets.cfg` defines **Windows Desktop**: single embedded PCK,
embedded .NET build outputs, x86_64, console wrapper off, MCP addon excluded.
The output is a self-contained `.exe` (about 190 MB); the .NET runtime does not
need to be installed on the target. First launch materializes
`%LOCALAPPDATA%/data_CaissaGame_windows_x86_64`, which is a generated runtime
cache, not a file to copy.

```bash
mkdir -p build/windows
"C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64_console.exe" \
  --headless --path game/godot --export-release "Windows Desktop" \
  "$PWD/build/windows/CaissaGame.exe"
python scripts/package_windows_export.py
python scripts/verify_windows_export.py
```

The package step copies these beside `CaissaGame.exe`:

```
CaissaGame.exe
ATTRIBUTION.md
config/game-bots.json
engines/caissa/caissa.exe
engines/stockfish/stockfish.exe
engines/stockfish/source/ (GPLv3 source, build instructions and matching NNUE)
python/ (CPython, SQLite, rating module and license)
config/rating-pools.json
models/qwen3.5-4b-q4_k_m.gguf
models/manifest.json
llama/llama-server.exe + DLLs
llama/cpu/llama-server.exe + DLLs
COPY_MANIFEST.json
```

The verifier stages the layout in the system temp directory (outside this repo),
unsets `CAISSA_*` overrides, checks the runtime DLLs and model size/SHA-256, requires `ATTRIBUTION.md` to name all four scene authors, starts Caissa for a UCI handshake from the copied layout, then runs the exported
game with `CAISSA_LLM_SMOKE=1`. The smoke must get a model-authored line, stop
the owned llama.cpp PID, and leave its loopback port closed. `EngineLocator` uses
`Environment.ProcessPath`, not `AppContext.BaseDirectory`, because .NET
single-file exports report an extraction cache as the latter.

Keep the entire folder together and launch `CaissaGame.exe`. Ratings, Stockfish
analysis and Chatterbox speech work without installing Python or an engine.
The game starts its own rating database under `user://rating.sqlite3`. The
Chatterbox service loads its pinned model offline and uses Zero's selected
project-owner recording; if CUDA/model startup fails, the game keeps text
dialogue available. `COPY_MANIFEST.json` lists the included files and hashes.

## Current gaps (honest list)

- **Export templates must be installed on each build machine.** Run
  `python scripts/install_godot_templates.py`; the 1.2 GB archive and extracted
  templates are intentionally not committed. `scripts/verify_windows_export.py`
  checks the resulting layout.
- **Only Zero's selected voice is included.** `sam.wav` is an original
  project-owner recording. Other personas fall back to Chatterbox's default
  voice until separately recorded or licensed references are added.
- **The Godot MCP addon expects a server.** `addons/godot_mcp` connects to
  `ws://127.0.0.1:6505`; the server process is not vendored here. Blender's MCP
  is already listening on `127.0.0.1:9876`.
- **The CPU fallback has not run on the GPU-less target.** It is pinned,
  selected from measured devices, and exercised with `--backend cpu` here; a
  low-end CPU may need more than the current 2.6 s and should be measured before
  release. `docs/GAME_RUNTIME.md` records the trade-off.
- **Board art is a readable prototype** (letters on a styled grid). The Blender
  stage is `blender/caissa_table.blend`, with project-relative paths and a GLB
  export contract documented in `blender/README.md`; final art and import into
  Godot are still open.
- This WIP has no chess clock or promotion picker (promotion auto-queens), and
  no dedicated post-game analysis report. The 30-game prologue and in-game
  conversation are implemented.

See [`../docs/GAME_RUNTIME.md`](../docs/GAME_RUNTIME.md) for the contracts and
licence posture, and [`../docs/CHESSBOT_GAUNTLET_RESEARCH_ARCHITECTURE.md`](../docs/CHESSBOT_GAUNTLET_RESEARCH_ARCHITECTURE.md)
for the larger product plan.
