# Game runtime

The playable product added beside the arena. Read this before changing
`game/`, `src/Caissa.Core` or `services/tts`. The Phase 3 dialogue
coordinator, event policy, playable stage and provider validation are in
`docs/ZERO_INTERACTION.md`; the character/pose layer is in
`docs/ZERO_PRESENTATION.md`. Phase 4 measurements, runtime changes, visual review,
sustained-test results and export verification are in `docs/PHASE4_REPORT.md`.

## Components and trust boundaries

| Component | Path | Owns | Never does |
| --- | --- | --- | --- |
| Godot client | `game/godot` | UI, input, audio playback, orchestration | decide legality, invent a rating |
| `Caissa.Core` referee | `src/Caissa.Core/Chess` | legal moves, FEN/PGN, results, material, check | trust an engine move without validating |
| UCI bridge | `src/Caissa.Core/Engines/UciEngine.cs` | engine process, `position … moves`, `go nodes` | link engine code, read a clock |
| Dialogue | `src/Caissa.Core/Dialogue` | bounded facts → one short line | choose moves, write state, reveal ratings |
| Interaction coordinator | `game/godot/src/Interaction` | policy, one dialogue transaction, validation, voice preparation, playback and presentation phases | know chess, evaluate a position, implement inference or rendering |
| Zero chat | `src/Caissa.Core/Zero/ZeroChatClient.cs` | task-unlocked canon + sanitized game observation and Stockfish assessment → one short answer | choose moves, reveal locked lore or hidden ratings |
| LLM supervisor | `src/Caissa.Core/Dialogue/LocalLlmServer.cs` | reuse or start loopback llama.cpp, stop only its own child | kill an external server, expose the model to the client |
| Speech | `src/Caissa.Core/Speech` + `services/tts` | text → 16-bit PCM WAV | accept unvalidated markup |
| Rating | `src/Caissa.Core/Rating` | call the Python ledger with a PGN hash | compute a second Glicko-2 implementation |
| Lab arena | `arena/`, `rating/`, `forge/` | calibration, tournaments, rating authority | depend on the game |

The game is a third workstream. `submission/` and the contest gates are
untouched; nothing here reads or writes the entry.

## Runtime flow

1. Player clicks a piece and a destination.
2. `GameSession.TryMove` asks the Gera.Chess referee; illegal moves never apply.
3. On the bot's turn, `UciEngine` sends the **base FEN plus the full UCI history**
   and `go nodes <budget>`; it never pairs the current FEN with that history.
4. The returned move is validated again by `GameSession.ApplyUci`. An illegal
   reply is shown as an engine error, not played.
5. Every accepted move increments the board revision and mirrors referee
   occupancy into the 3D stage. A significant player move is recorded; its
   comment is requested after the opponent's stable reply. Routine selection
   and mouse/UI activity never create a dialogue request.
6. `GameRoot.Interaction` builds a `CharacterDialogueRequest` from referee,
   training, rating and (when fresh) Stockfish facts. `CharacterInteractionCoordinator`
   applies cooldowns/priorities, then the `ScriptedDialogueProvider` or the
   existing `LocalLlmDialogueProvider`/`ZeroChatClient` produces an untrusted line.
7. The coordinator validates speech, cue and pose, prepares voice through
   `SilentVoiceProvider`, `PrerecordedVoiceProvider` or `ChatterboxVoiceProvider`,
   starts the dedicated voice player, and gates `AudioStreamPlayer.Finished` to
   the active transaction. A text-only line holds an explicit lifetime. Failure,
   cancellation or a new session restores Idle.
8. On game end: PGN + metadata are archived, then `RatingClient` records the
   score and displays the returned snapshot. Match completion is a dialogue
   transaction, not a second audio path.
9. The player can ask Zero a free-form question at any time, or use the
   Evaluate/Tactics/Hint/Last move/Progress buttons. `ZeroNarrativeBackend` records the
   request intent and, when applicable, completes the current disclosure task.
   `ZeroChatClient` serializes only task-unlocked facts, the safe canon header,
   the current task and a sanitized `ObservationSnapshot` (board/FEN, up to 40
   recent plies, UI events, clocks, and legal moves or Stockfish analysis when
   permitted by the teaching level).
   Locked fact text and ids are never in the prompt; a rating mention is
   rejected. Evaluate, Tactics and Hint use the scripted provider. Evaluate
   uses a completed Stockfish score for the exact board and ply. Tactics can
   describe a verified knight fork or absolute pin and states the limits of
   the evidence. Both expire if the board changes and are withheld until the
   player commits during strict assessment. Ordinary model chat receives the
   observation-only view in the game. The speech validator also rejects model
   replies that use recognized evaluation or tactic language. Progress uses
   the ledger and reports when there is insufficient evidence.

## Ports and processes

| Service | Address | Start | Required? |
| --- | --- | --- | --- |
| llama.cpp | `http://127.0.0.1:8080` | CaissaGame owns bundled GPU/CPU runtime; `scripts/start_llm.py` is the dev equivalent | no; fallback lines |
| Chatterbox Turbo | `http://127.0.0.1:8765` | bundled runtime is supervised by CaissaGame; `python scripts/start_tts.py` is the dev launcher | no; text-only |
| Godot MCP server | `ws://127.0.0.1:6505` | external server | editor tooling only |
| Blender MCP | `127.0.0.1:9876` (raw JSON over TCP, not HTTP) | Blender addon | asset work only |

All AI endpoints are loopback. There is no cloud model call in the game.
Every owned child process — llama.cpp, Chatterbox, the UCI engine and the
development rating CLI — is assigned to a Windows job object while it runs, so
a forced game exit terminates it instead of leaving an orphan.

### Bundled Chatterbox lifecycle

When `CAISSA_TTS_URL` is not explicitly set and the adjacent package contains
`tts/python/python.exe`, `services/tts/app.py`, `tts/models/hf/` and the selected
voice, `GameRoot` creates a `LocalTtsServer`. It reuses an already healthy
loopback service or starts the packaged Python child, binds it to
`127.0.0.1`, points Hugging Face at the packaged cache and enables offline mode.
It loads the exact snapshot path from `tts/TTS_MANIFEST.json` with Chatterbox's
  local loader and waits up to seven minutes for the Turbo weights. The service
  converts Chatterbox's resampled reference audio to float32 before voice
  conditioning and reports a load error from `/health` immediately. The game takes WAV
bytes from the response and does not persist one file per line. An owned child
is killed on shutdown; an external service is left running. An explicit
`CAISSA_TTS_URL` disables bundled startup. If the service or a compatible CUDA
device is unavailable, speech degrades to text.

The runtime is CPython `3.13.12`, `chatterbox-tts==0.1.7`, and the full pinned
dependency graph in `services/tts/requirements.lock.txt`. `sam.wav` is the
original project-owner recording selected by `lore/zero/voice-manifest.json`.
The package includes only that selected reference, the pinned Turbo snapshot,
the Python runtime, and their license notices. `scripts/windows_tts_runtime.py`
validates the interpreter and dependency lock before copying them. The export
smoke starts the staged service, checks the selected voice, synthesizes a real
mono 24 kHz PCM16 WAV, then confirms that the child exits and the port closes.

### Bundled llama.cpp lifecycle

When `CAISSA_LLM_URL` is not explicitly set, `GameRoot` creates a
`LocalLlmServer` using the catalog URL. It first reuses a healthy server (so the
development `scripts/start_llm.py` still works), then resolves the bundled files
from the game root:

```
llama/llama-server.exe          CUDA runtime + DLLs
llama/cpu/llama-server.exe      CPU fallback + DLLs
models/qwen3.5-4b-q4_k_m.gguf   the GGUF the child serves
```

In the editor, the same resolver also accepts `tools/llama.cpp` and
`tools/llama.cpp/cpu`. The supervisor asks the CUDA executable
`--list-devices`; a device selects CUDA with `-ngl 99`. If the probe finds no
device or CUDA startup/health fails, it starts the CPU build with `-ngl 0`.
`CAISSA_LLAMA_BACKEND=cpu` forces the fallback. The child uses the model's Jinja
template, one request slot, no web UI and no agent/tool switches:
`--jinja --parallel 1 --no-webui --no-agent`; it waits up to 90 seconds for
`/health`. The context window is `-c 8192` so a long game's bounded observation
fits without llama.cpp rejecting the request; the observation is capped to the
last 40 plies and 16 UI events. The health response must be JSON with `"status": "ok"` or
`"status": "no slot available"`; a bare HTTP 200 is not treated as llama.cpp.
The startup log reports `requested_backend` (`auto` unless overridden); the
actual selected backend is reported when the child starts.
The same JSON contract gates `DialogueClient.IsReadyAsync`, so the UI does not
mark an arbitrary HTTP service as the LLM being online.
Its log is appended under the system temp directory as
`caissa-llama-server.log` (override with `CAISSA_LLM_LOG`).

Every owned llama.cpp child is assigned to a Windows job object with
kill-on-close, so a game crash or forced quit terminates it instead of leaving
an orphan. The development launcher `scripts/start_llm.py` is a foreground supervisor: it keeps
the child attached and stops it on Ctrl+C or launcher exit. `--check` starts a
temporary server, verifies `/health`, stops it and reports `port_closed`. The
dev launcher writes `tmp/llama-server.log` and removes `tmp/llama-server.pid`
on exit.

The process belongs to the game. `LocalLlmServer.StopAsync` returns `true` only
when it confirmed the owned process exited; `Dispose` performs the same cleanup.
An exited child is disposed before a replacement starts or an external server
is reused, and a reused external server is never killed. If an owned child
cannot be confirmed stopped, the supervisor refuses all later external reuse or
restart attempts rather than risk two servers on one port. On failure the game logs the supervisor error and uses authored
fallback lines. An explicit `CAISSA_LLM_URL` disables spawning, as do the
`CAISSA_LLAMA_SERVER`, `CAISSA_LLAMA_CPU_SERVER` and `CAISSA_LLM_MODEL` path
overrides. `CAISSA_LLM_SMOKE=1` is for the staged-export verifier: it forces a
child on `CAISSA_LLM_SMOKE_PORT`, requests one line, stops the child, and quits.
`verify_windows_export.py --restart-smoke` additionally kills that owned child,
waits until its PID and port are gone, then requires a distinct replacement
child to start and answer the next dialogue request before the final shutdown.
`--backend cpu` forces the same staged smoke through the CPU runtime.
An explicit backend must be selected for both the initial child and a restart
replacement; `auto` leaves the choice to the runtime probe.
The restart run uses a longer fallback window so both model startups can finish;
on a verifier timeout it retains the log so logged child PIDs can be cleaned up.

The C# client uses the OpenAI-compatible `/v1/chat/completions` endpoint with a
strict JSON schema and disables thinking through the Qwen template. The live
`DialogueClient` test passes against this endpoint; the authored fallback remains
available whenever the process is absent or malformed.

## Data contracts

### `config/game-bots.json` (`caissa/game-bots/v1`)

```json
{
  "schema": "caissa/game-bots/v1",
  "pool_id": "standard-rapid-v1",
  "player_id": "local-player",
  "services": { "llm_url": "...", "llm_model": "...", "tts_url": "..." },
  "bots": [{
    "id": "caissa-100", "label": "The Collector", "engine": "caissa",
    "nodes": 100, "rating": 1988, "rating_uncertainty": 70,
    "pool_opponent": "caissa-100",
    "persona": { "name": "...", "style": "...", "voice": "...", "greeting": "..." }
  }]
}
```

`rating_uncertainty` is the 95% half-width from the calibration pool. The
opponent id must exist in `config/rating-pools.yaml`; the node budget must match
`config/engine-registry.yaml`. `tests/test_game_catalog.py` parses both lab files
and fails on drift; `CatalogTests` additionally enforces the C# loader's own
schema rules.

### Dialogue request

The model receives only:

```json
{
  "opponent": "The Spider", "phase": "middlegame",
  "player_move": "Nf3", "your_move": "Nf6", "captured_piece": null,
  "material_balance_bot_minus_player_pawns": 0,
  "your_king_in_check": false, "player_king_in_check": false,
  "result": null, "player_said": null, "ply": 4
}
```

It must answer with `{"speech", "expression", "delivery"}`. This opponent
dialogue prompt contains no engine evaluation, no Stockfish score and no hidden
rating. The separate Zero chat prompt may contain a labelled Stockfish
assessment, as described below.

### Zero chat request

`ZeroChatClient` sends the current phase, training progress (including W/D/L),
the canon identity/role/motivation, the current disclosure task, interaction
counters, facts whose `player_may_hear` is true **and** unlocked by a completed
task, the typed final assessment once ready, and a sanitized
`ObservationSnapshot`. That observation includes current and initial FEN, side to
move, player colour, bounded recent move history (last 40 plies), legal UCI
moves, result/termination, checks, material, null clocks for the untimed game,
recent UI events (last 16) and counts, and an optional Stockfish assessment. Stockfish runs as a separate fixed-node
UCI process (20,000 nodes) and reports engine/version, depth, nodes, UCI PV,
side-to-move score normalized to the player, and a caveat that it is an estimate.
The analysis is omitted when it is stale for the snapshot's `position_version`.
The compact `ZeroChatBoardFacts` object is also sent for the opponent label and
compatibility; the full observation remains the primary game source when it is
available. Scoped current facts must match the snapshot's game and position.
The chat client checks model citations against the IDs supplied for that turn.
For accepted model replies with a speech plan, the interaction log records
the topic and cited IDs. These show what the model cited. The speech validator
separately checks supported claim patterns.

The client never sends `zero_canon` (with its `forbidden_spoiler_ids`), locked
fact text, the opponent's hidden rating or a game mutation. A blank or
over-280-character question is rejected; offline, malformed or rating-bearing
output uses a safe in-character fallback that still names the current task. The
UI labels the phase, W/D/L, open lore count and task; when the final artifact is
ready it labels the skill/growth grades and the report is shown in the
transcript.

### Match archive (`caissa/match/v1`)

`data/games/<match_id>.pgn` and `.json` contain the match id, UTC time, game
version, player/opponent ids, opponent rating + uncertainty, node budget, engine
id, initial FEN, time control, result, termination and the PGN SHA-256. This is
the join key for future skill breakdowns; do not renumber or rewrite archives.

### Zero contracts and training backend

`src/Caissa.Core/Zero` defines the read-only Zero contracts: `ObservationSnapshot`,
`SpeechBeatPlan`, `PoseRegistryEntry` and `CommentaryOpportunity`. They are
snake_case JSON records with validation. The playable dialogue still speaks
through `DialogueClient`; the Zero chat consumes the compiled `ZeroCanonFacts`
packet and `ObservationSnapshot`, and now returns that reply as a one-beat
`SpeechBeatPlan`. The semantic pose registry is `config/zero-poses.json`;
`ZeroPoseRegistry.Load` validates its entries. GameRoot loads the registry at
startup, exposes its `pose_id`/`intent` options as
`commentary_context.available_poses`, and uses the model-authored beat directly.
The model returns exactly one beat with `say` and `pose_id`. A registered pose is
used unchanged. A missing or unregistered pose is replaced with a registered
safe fallback pose, and a malformed or multi-beat reply becomes a safe
single-beat plan; speech from a malformed reply falls back to the existing
deterministic line. Selection is therefore model-authored and registry-checked,
with no independent opening, phase-palette or comma/word-duration cycling. No
animation state, GLB, `AnimationTree` or GameRoot pose host is wired, so this
validates semantic selection only. Sample fixtures live in
`tests/fixtures/zero/`; the audit and field-by-field contract notes are in
`docs/zero-phase0-audit.md`.

#### Character animation host

`game/godot/src/Presentation/Characters/` contains the reusable static-pose
presentation layer for a character. `CharacterAnimationHost` is a `Node2D` that
selects an inspector-authored `PoseGroup` from validated emotion, dialogue type,
speech phase and optional semantic cue, then cycles its transparent PNG frames.
Selection is deterministic: cue > phase > emotion > dialogue type, every
non-wildcard selector must match, and ties resolve in inspector order. A group
change starts at frame zero; repeating the resolved group does not reset its
hold. `StaticPoseRenderer` owns the 2D two-sprite bounded cross-fade,
`Sprite3DPoseRenderer` owns the equivalent two-`Sprite3D` presentation in the
existing 3D scene, and `IPoseRenderer` is the renderer contract accepted by the
host. `PoseRenderer` is the 2D base class.

`Main.tscn` remains a 2D `Control`, but Phase 3 mounts the existing blockout
room in its left column through `GameStageView`: the view loads `Blockout.tscn`
with `CaptureOnReady=false`, `DisplayStage=false`, `MountZero=true`,
`MirrorBoard=true` and `InitialPov=SeatedTrainer`, then displays the blockout's
own `SubViewport` texture. The approved silhouette package is composed by
`res://scenes/ZeroProjection.tscn` under the environment-owned `ZeroAnchor` at
`(0, 0, -1.90)`: the existing host, the production `Sprite3DPoseRenderer`, the
semantic `CharacterPoseRegistry` and the `CharacterPresentationController`. The
controller translates Idle, Listening, Processing, Speaking and Settling into
host requests, resolves only registered poses, applies authored weights and hold
windows, prevents immediate repetition and follows the authored fallback pose
then the package default. The LLM can supply a validated emotion/intent cue or a
registered pose id, never a scene node, path, timer or renderer property. Audio
playback is authoritative for Speaking when the controller is bound to an
`AudioStreamPlayer`; a text-only line ends the speech explicitly. The full
contract, dev stage and panel are in `docs/ZERO_PRESENTATION.md`; the dialogue
transactions, policy and production validation are in `docs/ZERO_INTERACTION.md`.

The host still requires a nonempty wildcard fallback group plus the
per-character groups; `ZeroProjection` builds one single-frame group per
registered pose and a wildcard fallback. Without it the host logs an error and
stays inert rather than rendering an invisible or unpredictable character.
There is no GLB, `AnimationPlayer`, `AnimationTree` or lip sync in this layer.
`CharacterInteractionCoordinator` now supplies the automatic dialogue wiring.

### Silhouette export pipeline

`config/character-pose-export.json` maps the eleven approved actions in
`artifacts/qbx_talking_pose_library_2026-11-25.blend` to the semantic ids in
`config/zero-poses.json`. `scripts/export_character_poses.py` renders every
action through Blender's headless EEVEE path with the fixed approved camera,
500x700 RGBA canvas, transparent film and an unlit black emission override. It
does not save the source `.blend` or alter an action. The output is grouped as:

```
game/godot/assets/poses/zero/
  manifest.json
  conversational/  talking_1 … talking_5
  emotional/       thinking, eureka, neutral_1, neutral_2, arms_folded, hands_clasped
```

The manifest records each id, action, group, relative texture path and tags,
plus the shared camera, canvas, world-origin anchor and source hashes. The
renderer settings for the package are `PixelsPerMeter = 280` and
`AnchorPixelY = 616`; place a `Sprite3DPoseRenderer` node at the character's
feet and give it the package's textures through the host's `PoseGroup` frames.
Keep the renderer's `Billboard` enabled for a moving 3D camera; disable it when
the camera and character facing are fixed.

Run the full export and validation with the Pillow-enabled environment:

```bash
./.venv/Scripts/python.exe scripts/export_character_poses.py
```

`scripts/validate_character_pose_export.py` checks every PNG for exact
dimensions, RGBA transparency, pure-black RGB, empty-canvas margins, the fixed
anchor/foot baseline, missing or unreferenced assets, and alignment against the
approved silhouette study renders. It writes
`artifacts/character_pose_export_validation.json` and exits nonzero on drift.
The renderer never crops or recenters a pose; all transparent padding and the
world-space origin are shared by the whole set.

The development harness is
`res://scenes/dev/CharacterAnimationHostSmoke.tscn`. It generates 8×8 textures
at runtime and asserts initialization, selector precedence, unknown-cue
fallback, looping and non-looping frame cycles, bounded fade backlog, and the
two-layer Sprite3D path without using production art. Run it with the installed
Godot console executable:

```bash
Godot_v4.7.2-stable_mono_win64_console.exe --headless --path game/godot \
  res://scenes/dev/CharacterAnimationHostSmoke.tscn
```

It exits 0 on success and 1 with a failing assertion. It is a development scene,
not referenced by `Main.tscn`, and is excluded from the playable flow.

#### 3D pose preview

`res://scenes/dev/Sprite3DPosePreview.tscn` is the visual check for the
production silhouette package and `Sprite3DPoseRenderer`. It reads
`res://assets/poses/zero/manifest.json` for the shared texture-foot anchor
(`250,616`), `PixelsPerMeter` (280), 500x700 canvas, camera target and
orthographic scale. The manifest anchor is a texture anchor, not a world
position; the scene places the renderer at the documented preview origin
`(0,0,0)` in a dev-only reconstruction of the blockout room and table. The
camera uses the manifest's orthographic scale `2.5` and target height `0.95`,
with the character framed full-body; it does not modify the approved export
camera or the source poses. A dark contrast card and foot bracket make the
pure-black silhouette, floor contact and anchor visible in the existing room.

The scene uses the real `CharacterAnimationHost` with a wildcard `PoseGroup`
containing `neutral_1` and `eureka`, so the HUD's front/back opacities, visible
layer count and `busy` flag exercise the same two-layer fade path as production.
Press Space to pause cycling. It is not referenced by `Main.tscn`.

```bash
Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
  res://scenes/dev/Sprite3DPosePreview.tscn
```

Set `CAISSA_POSE_PREVIEW_CAPTURE=1` to save
`artifacts/sprite3d_pose_preview.png` after the fade starts and quit; the same
scene can be loaded headless with `--quit-after` for a smoke check. `PreviewOrigin`,
`PoseAId`, `PoseBId` and `ManifestPath` are inspector exports.

#### Production Zero stage and development panel

`res://scenes/dev/ZeroStage.tscn` inherits `Blockout.tscn` and sets
`CaptureOnReady = false`, `DisplayStage = true`, `MountZero = true` and
`InitialPov = SeatedTrainer`. `Blockout` creates the environment-owned
`ZeroAnchor` marker at `(0, 0, -1.90)`, replaces the static placeholder trainer
with `ZeroProjection.tscn`, and adds the development panel only when
`OS.IsDebugBuild()` is true. The production POVs are unchanged; the panel adds a
dev-only `CharacterInspection` lens at the seated trainer eye position for
full-body review. An optional contrast card behind the silhouette is available
with `CAISSA_ZERO_REVIEW_BACKDROP=1`; it is off by default so the stage shows the
actual room.

```bash
Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
  --resolution 1280x820 res://scenes/dev/ZeroStage.tscn
```

The panel exposes every registered pose, emotion/intent cue selection, the five
lifecycle states, pause, transition duration, renderer comparison, camera
presets and live resolution/renderer diagnostics. Its simulated line plays a
generated tone through a real `AudioStreamPlayer`, so the controller's
audio-finished path drives Speaking -> Settling -> Idle. The panel is debug-gated
and is not referenced by `Main.tscn`.

Capture helpers: `CAISSA_ZERO_STAGE_CAPTURE=1` writes
`artifacts/zero_production_stage.png` (production trainer POV, 780x650),
`CAISSA_ZERO_POSE_MATRIX=1` writes `artifacts/zero_pose_matrix.png` (3x4 sheet of
all eleven poses with the dev inspection lens), and
`CAISSA_ZERO_STAGE_UI_CAPTURE=1` writes `artifacts/zero_stage_ui.png` (whole
stage including the panel).

```bash
# Presentation acceptance (no LLM/TTS required)
Godot_v4.7.2-stable_mono_win64_console.exe --headless --path game/godot \
  res://scenes/dev/ZeroPresentationSmoke.tscn

# Renderer comparison (needs a real renderer, not --headless)
Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
  --resolution 640x320 res://scenes/dev/PoseRendererComparisonSmoke.tscn
```

The comparison measured a fully translucent two-sprite mid-fade (min alpha
0.49) against a fully opaque single-plane mask fade (min alpha 1.0). The
two-sprite renderer remains the production default; the single-plane shader is a
dev-selectable prototype. Details, the registry table, lifecycle contract,
production wiring and unresolved items are in `docs/ZERO_PRESENTATION.md`.

Production narrative canon is archived under `lore/zero/`. The archive separates
the verbatim lore bible (`story.md`), the reviewed digest (`canon.md`), Zero's
character sheet (`zero.md`), atomic phase-gated facts (`facts.json`), the
disclosure rules (`knowledge.md`) and a game-owned episodic memory log
(`memories/`). The ledger has 43 entries at revision 4 (41 active: 38 canon, 3
working-rule drafts; 2 retired). `ZeroNarrativeBackend` loads it at startup and
is the only runtime source of canon; the export packages it at
`lore/zero/facts.json`. The phase order is the 30-game training iteration
(`contact` -> `baseline` -> `coaching` -> `pressure` -> `final_assessment`);
`ZeroTrainingIteration` maps 0-30 completed games onto it (0, 1-5, 6-20, 21-29,
30). `ZeroCanonCompiler` selects active canon for the current phase, marks
known-but-gated facts in `forbidden_spoiler_ids`, and returns backend-only facts
separately so they never enter Zero's packet. Tournament, King, sacrifice and
Ending III facts stay known to Zero but are deferred with null player gates for
this iteration.

`ZeroNarrativeBackend` persists `games_completed`, `last_match_id`, W/D/L,
baseline and pressure result blocks, task position, task reflection/insight
counters, question/lore/insight request counts, reflection count, `last_result`,
`satisfied_milestones` and `updated_at_utc` in schema
`caissa/zero-training/v3` at
`data/zero/training-state.json` (editor) or `user://zero/training-state.json`
(export); v1/v2 files are migrated on the next write. `GameRoot` records each
completed game with its referee result after archiving the match, logs phase and
task transitions, and compiles the packet for that phase. `RecordMilestone`
records a ledger-declared `reveal_milestone` only after its player gate; the
persisted set is passed to `ZeroCanonCompiler`, so the player gate plus milestone
controls disclosure. A state milestone that the current ledger no longer declares
is pruned on load, so a canon edit does not brick a valid save; a milestone before
its gate or an impossible task position rejects the save. The backend never copies
facts into the state file.

The five-task track lives in `src/Caissa.Core/Zero/ZeroDisclosure.cs`. A task is
completed only by game-owned code: a game count plus a substantive reflection or
a classified insight request. Completing a task opens the lore for its phase; the
next task remains locked until its minimum game count. The chat model receives
only the resulting `ZeroDisclosureState.AudibleFacts`. Task text is scheduling
policy, not canon. The final task opens the 21 facts revision 4 permits in this
iteration; facts with `player_may_hear_from: null` (future Coty, defeat, King and
Ending III material) stay forbidden until a later story iteration re-gates them.

The final report is a typed `ZeroFinalAssessment` (`caissa/zero-final-assessment/v1`),
not a lore fact or a gameplay-memory entry. It remains null until all thirty
games and all five disclosure tasks are complete. Skill is graded from the
recorded overall score; growth compares the baseline block (games 1-5) with the
pressure block (games 21-29), requiring at least three recorded results in each.
Skill grades are S at 75%+, A 65-74%, B 55-64%, C 45-54%, D 35-44% and F below;
growth grades use the pressure-minus-baseline score delta (S +30, A +20, B +10,
C 0, D -10, F below). Missing evidence is `not_assessed`, never a guessed grade.
The artifact includes both grades, the evidence blocks, interaction counts and a
deterministic `report_to_coty` string. `ZeroNarrativeSnapshot` exposes the same
object, and the chat prompt receives it once ready so Zero can report the grades
without inventing them. The game does not append this assessment to
`lore/zero/memories/`.

`scripts/validate_zero_lore.py` checks the ledger's schema,
fact ids, phase names, source references and disclosure order; it does not judge
lore truth. Its focused tests are `tests/test_zero_lore.py`; the compiler tests
are `tests/Caissa.Core.Tests/ZeroCanonCompilerTests.cs`. The empty gameplay
memory log has a separate lightweight validator,
`scripts/validate_zero_memories.py`, covering stable ids, evidence, confidence,
retention and disclosure fields without creating a memory.

## AI runtime and provenance

| Artifact | Version | License | Where |
| --- | --- | --- | --- |
| llama.cpp Windows CUDA 12.4 | `b12651` | MIT | `tools/llama.cpp` (gitignored) |
| llama.cpp Windows CPU x64 | `b12651` | MIT | `tools/llama.cpp/cpu` (gitignored) |
| Qwen3.5-4B Q4_K_M GGUF | `ggml-org`, revision `8d43d97…` | Apache-2.0 | `models/qwen3.5-4b-q4_k_m.gguf` (gitignored) |
| Chatterbox Turbo | `chatterbox-tts==0.1.7`, model revision `749d1c1a…` | MIT | `services/tts/.venv-shipping`, `tts/models/hf` in the export |
| Caissa | 2.0 | MIT | `engines/caissa/caissa.exe` |
| Stockfish | 19 | GPLv3 | `engines/stockfish/stockfish.exe`, separate UCI process |
| Gera.Chess | 1.2.0 | MIT | NuGet, linked into `Caissa.Core` |
| Godot | 4.7.2 .NET | MIT | installed outside the repo |

The llama.cpp archive (`358,031,654` bytes, SHA-256
`1a6c090f76fab41260b5b7597c6fb1add1fad2efaac692ae2673a22366220a29`), CUDA
runtime archive (`391,443,627` bytes, SHA-256
`8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6`) and CPU
runtime archive (`25,096,571` bytes, SHA-256
`b2d794fa7587aba29f654d717ff9b73e31caeabf50a7766692903008bbe0855d`) are pinned
in `scripts/setup_ai.py`. All three are checked before any archive is
extracted; a size or hash mismatch aborts without extraction or a new manifest.
The CPU archive is extracted into `tools/llama.cpp/cpu`, so it cannot overwrite
the CUDA DLLs. `--all` records the URL, size, actual hash, expected hash,
destination and `verified: true` for each archive in
`tools/llama.cpp/manifest.json`; `--verify` rechecks the archives, both
executables and manifest pins.

Verified model SHA-256:
`217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14`
(3,032,091,584 bytes). `scripts/setup_ai.py --verify` re-hashes it and checks
the installed manifests.

The development environment uses the local Hugging Face cache under
`models/hf`. The Windows export vendors only the selected pinned Turbo snapshot
and starts in offline mode. The included model and service license notices are
under `licenses/`; no NVIDIA Chatterbox plugin pack is redistributed.

## Measured on this machine (2026-11-23)

- Both services resident: **9,836 MiB / 12,282 MiB** GPU used on the RTX 4070 Ti
  (includes the desktop). This is a snapshot, not a 30-minute soak.
- llama.cpp Qwen3.5-4B Q4_K_M: 124 prompt + 29 completion tokens in 0.47 s
  (84.9 tok/s generation) on an earlier shorter test prompt.
- CPU fallback, same 4B Q4_K_M, `-ngl 0`, same 252-token prompt after warm-up:
  **2.57 s median** over three runs (2.26–2.68 s), **14.5 tok/s** generation
  and **116 tok/s** prompt processing. The CUDA path on the same prompt was
  **0.69 s median** (0.48–0.84 s), **58.9 tok/s** generation and **1,941 tok/s**
  prompt processing. The CPU run is about **3.7× slower end-to-end** and about
  **4× slower per generated token**; completion lengths differed (35 vs 46), so
  compare throughput rather than a single wall time. This CPU figure is this
  machine's CPU with the GPU idle; it is not a guarantee for a low-end laptop.
- Chatterbox Turbo: a 3.68 s, 24 kHz mono PCM_16 WAV in roughly 2 s of generation.
- Caissa and Stockfish both answered through the same C# UCI bridge in tests.

## Interaction validation (2026-11-26)

These are single-session observations in the playable `Main` scene, not a soak.
The full commands and caveats are in `docs/ZERO_INTERACTION.md`.

- `InteractionSmoke`: **PASS** for policy, cooldowns, interruption, validation,
  all five question kinds, failure/cancellation, stale revision, a full
  Fool's-mate match, the 3D stage mirror and the prerecorded WAV. The 1.4 s WAV
  measured **1434 ms** of playback.
- Scripted + silent `Main`: stage at `SeatedTrainer`, Zero at `(0, 0, -1.9)`,
  32 mirrored pieces, session-start line completed in **6670 ms**, and a
  post-reply `e4` comment completed in **2339 ms**.
- Real Qwen3.5-4B + silent: GPU backend, `from_model=True`, generation
  **1560 ms**, text lifetime **4001 ms**.
- Real Qwen3.5-4B + real Chatterbox Turbo (CUDA, `mock=false`): a gameplay
  comment after `e4` used pose `talking_1`, generation **1529 ms**, voice
  preparation **2059 ms**, playback **3199 ms**. Free-form runs measured
  **1507/4585/4482 ms** and **1514/6664/6169 ms**. The TTS service became ready
  after its first model load (21 two-second health polls, about 42 s wall).

## Dialogue model decision (2026-11-23)

The 8B candidate was benchmarked against the current 4B model with the exported
Godot game, Chatterbox and llama.cpp all resident. Both models used the same
`--jinja --parallel 1 --no-webui --no-agent` server flags, 4K context, JSON-schema
request, 80-token cap and five personas × five dialogue scenarios × two samples.
The harness is `scripts/benchmark_dialogue_model.py`; raw reports are
`artifacts/experiments/dialogue-model-4b-resident.json`
(`qwen3.5-4b-gpu-resident-2026-11-23`) and
`artifacts/experiments/dialogue-model-8b-full-resident.json`
(`qwen3-8b-gpu-full-resident-2026-11-23`).

| Measurement | Qwen3.5-4B Q4_K_M | Qwen3-8B Q4_K_M |
| --- | ---: | ---: |
| Full GPU offload, residency | 9,788 MiB used / 2,209 MiB free | 10,790 MiB used / 1,207 MiB free |
| 8B after a concurrent TTS synthesis | — | 10,806 MiB used / 1,191 MiB free |
| Median reply latency (50 requests) | **0.384 s** | **0.681 s** |
| p95 reply latency | **0.616 s** | **1.218 s** |
| Median generation throughput | **103.0 tok/s** | **59.2 tok/s** |
| Schema-valid replies | 50/50 | 50/50 |
| Automated quality checks | 45/50 | 47/50 |

The 8B model fits on the 12 GB RTX 4070 Ti with the game and TTS resident, but
leaves only about 1.2 GB free; the 4B model leaves about 2.2 GB. The 8B median
latency is 1.77× the 4B latency and its generation throughput is 43% lower. Its
automated quality result is two checks better out of 50, which is not a decisive
win: both models still made unverified chess claims in manual review (for
example, the 4B claimed check/checkmate or a won position where the facts did
not support it; the 8B claimed a captured pawn when none was captured). The
quality check is conservative, so a flagged line is not automatically bad, but
the difference does not justify spending the extra latency and VRAM.

**Decision: keep Qwen3.5-4B Q4_K_M as the game model.** Do not install or pin
the 8B candidate in `setup_ai.py` or change `config/game-bots.json`. Revisit if a
larger sample shows a material dialogue-quality gain, or if the target GPU has
enough headroom to keep both the model and future art/effects resident. The
benchmark candidate was Qwen/Qwen3-8B-GGUF revision
`7c41481f57cb95916b40956ab2f0b139b296d974`,
`Qwen3-8B-Q4_K_M.gguf`, 5,027,783,488 bytes, SHA-256
`d98cdcbd03e17ce47681435b5150e34c1417f50b5c0019dd560e4882c5745785`.

## Art pipeline

Blender 5.2.3 LTS is the modelling tool. The staging scene is
`blender/caissa_table.blend`, opened with `python scripts/open_blender.py`; it
carries project-relative paths (`project_root=//..`), the collections
`CHESSBOARD`/`PIECES`/`CHARACTERS`/`PROPS`/`LIGHTING`/`CAMERAS`/`EXPORT`, and a
camera/light rig. Accepted assets are exported as GLB to
`game/godot/assets/models/` and imported by Godot; `.blend` files are the source
of truth, not the imported GLB.

The MCP addon (**MCP for Blender 2.0**, protocol 16) listens on
`127.0.0.1:9876` and is verified with:

```bash
python scripts/blender_mcp_ping.py
python scripts/blender_mcp_ping.py --command get_addon_info
```

It is a raw JSON socket, not HTTP. `execute_code` is arbitrary Python inside
Blender, so keep the listener loopback-only and never paste secrets into a
prompt. Paid asset generators in the addon are off by default and are not part
of this project. `blender/README.md` is the full protocol, export and licensing
reference. Blender and its addon are development tooling and are not shipped.

## Windows export

`scripts/install_godot_templates.py` installs the pinned mono templates
(`4.7.2.stable.mono`, 1,202,598,411 bytes, SHA-256 `92f8681e…`). The Windows
preset is `game/godot/export_presets.cfg`: x86_64, embedded PCK, embedded .NET
build outputs, no console wrapper, MCP addon excluded. The release executable is
self-contained `CaissaGame.exe` for the .NET runtime; .NET does not need to be
installed on the target machine. The package tree beside it carries the engine,
model, both llama.cpp runtimes, embedded rating CPython, the Chatterbox Python
runtime and pinned offline weights, the selected owner-recorded voice, and
Stockfish as a separate analysis executable. The export preset excludes
`assets/voice/*/candidates/*` so unapproved voice clips cannot ship.

`scripts/package_windows_export.py` copies the scene attribution notice to
`ATTRIBUTION.md`, then copies `config/game-bots.json`,
`engines/caissa/caissa.exe`, `models/qwen3.5-4b-q4_k_m.gguf`, and the complete
`llama/` GPU and `llama/cpu/` runtime trees beside the executable, then writes
`COPY_MANIFEST.json`. The archive `.zip` files are excluded; the runtime DLLs,
server executables, model and receipt are included. Existing targets are reused
only after a SHA-256 comparison, so a same-size, same-mtime stale runtime cannot
be shipped. It also checks the TTS Python lock, copies the exact required model
snapshot files, and writes `tts/TTS_MANIFEST.json` plus license notices.
`scripts/verify_windows_export.py` stages that tree outside the repository,
clears `CAISSA_*` overrides, verifies
Caissa UCI from the copied engine, checks the runtime DLLs and model's pinned
size/SHA-256, requires `ATTRIBUTION.md` to name all four scene authors, then
runs the game headless with the LLM and TTS smoke modes. The smoke starts the
bundled TTS child on a free loopback port, checks voice `sam`, synthesizes a real
PCM16 WAV, then starts llama.cpp and receives a model-authored line. It stops
both owned PIDs and requires both ports to close. The verifier gives the OS a short
bounded window to release the PID and port before failing. The .NET single-file host materializes
`%LOCALAPPDATA%/data_CaissaGame_windows_x86_64` on first launch; that directory
is a runtime cache and does not need to be copied.

The game resolves the GGUF and starts the bundled `llama-server`; it no longer
needs `scripts/start_llm.py` or `scripts/start_tts.py` on the target machine.
The prerecorded fixture is imported as PCM and
`PrerecordedVoiceProvider` falls back to the imported `AudioStreamWav` in an
export, where the raw `.wav` is not present beside the PCK. In an export,
`RatingClient` runs `python/python.exe -B -m rating.cli` with the measured pools
generated from the YAML as `config/rating-pools.json` and writes to
`user://rating.sqlite3`. The editor continues to use the workspace interpreter
and ledger. The export verifier requires a real Glicko-2 record and readback
in an isolated profile and a fixed-node Stockfish search with a referee-legal
result and usable score.

## Failure behaviour

| Failure | Player sees | Recovery |
| --- | --- | --- |
| Caissa missing/crashes | "Engine error: …" | set `CAISSA_ENGINE_PATH`, restart game |
| Engine sends an illegal move | "Engine returned an illegal move (…)" | nothing applied; new game |
| LLM offline | canned in-character line | next dialogue retries the bundled child; inspect the supervisor log |
| GPU unsupported/unavailable | CPU-generated line, slower | supervisor selects `llama/cpu`; `CAISSA_LLAMA_BACKEND=cpu` forces it |
| Bundled LLM cannot start | canned in-character line | inspect `caissa-llama-server.log`; set `CAISSA_LLM_URL` for an external server |
| LLM malformed/rating reveal | fallback line | prompt/schema fix |
| TTS service or CUDA unavailable | text only | check `caissa-chatterbox.log`; set `CAISSA_TTS_URL` for an external loopback service |
| Python rating missing | "Rating unavailable: …" | restore the packaged `python/` and rating config |
| Config missing | fatal panel naming the file | restore `config/game-bots.json` |

The game never crashes on a missing AI process, and never fabricates a rating or
a chess claim to cover for one.

## Shipping checklist

1. Verify the bundled Python rating CLI with a fresh per-user database. Keep
   the packaged JSON generated from the measured YAML pools.
2. Run `python scripts/install_godot_templates.py` on each build machine; export
   with the checked-in `Windows Desktop` preset; run
   `python scripts/package_windows_export.py` and
   `python scripts/verify_windows_export.py`. The .NET single-file runtime cache
   was exercised by deleting it before launch; repeat that clean-cache check on
   the target machine. The cache is generated, not copied.
3. Sync the Chatterbox runtime from its pinned lock, then package and verify the
   offline model snapshot and the selected project-owner recording.
4. Keep the Stockfish executable beside its exact source, matching NNUE and
   GPLv3 notice under `engines/stockfish/` in the distributed folder.
5. Retain the packaged notices in `licenses/`, `python/LICENSE.txt`, and
   `engines/stockfish/source/Copying.txt`. The scene-asset notice is
   `game/ATTRIBUTION.md`, copied to the
   package root; it records three CC-BY assets and the QBX trainer under the
   author's recorded written permission; no CC0/CC-BY licence has been agreed.
   Audit `addons/godot_mcp` (version 0.6.0, no licence file found in the local
   copy) before shipping it; it is editor tooling, not game runtime.
6. Repeat the CPU latency measurement on the actual GPU-less target, with the
   game and TTS resident, and confirm the 25 s dialogue timeout is sufficient.
   The fallback is pinned and measured here, but this machine's CPU is not a
   low-end target.
7. Replace the letter-tile board with Blender-authored GLBs, verify scale,
   origin, materials and animation in Godot, and record every third-party asset's
   licence in `docs/SOURCE_LEDGER.md`.
8. llama.cpp, the GGUF and Chatterbox ship with the export and are supervised
   by the game. The staged smoke exercises real synthesis and verifies that
   both owned service children stop cleanly.
9. Distribute the whole staged folder. `COPY_MANIFEST.json` records the
   external files and runtime versions.
