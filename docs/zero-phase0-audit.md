# Zero Phase 0 — repository audit and contracts

Status: Phase 0 started 2026-11-26. This document records the **actual** chess,
Stockfish, UI, LLM and TTS systems in the playable game and the four read-only
contracts Zero will use. Runtime pose animation and the Phase 1 vertical slice
remain out of scope; semantic pose selection is now validated in core without an
animation host.

Sources inspected:

- `docs/GAME_RUNTIME.md` (runtime contract)
- `src/Caissa.Core/Chess/GameSession.cs`
- `src/Caissa.Core/Engines/{UciEngine,EngineLocator,BotCatalog}.cs`
- `src/Caissa.Core/Dialogue/*`
- `src/Caissa.Core/Speech/TtsClient.cs`
- `services/tts/app.py`
- `game/godot/src/GameRoot.cs`
- `config/game-bots.json`
- `tests/Caissa.Core.Tests/*`, `tests/test_game_catalog.py`

## 1. System audit

### 1.1 Chess referee

`GameSession` is the only writer of match state. It wraps the MIT `Gera.Chess`
1.2.0 referee and exposes legal targets, `TryMove`, `ApplyUci`, FEN, PGN,
material balance, check state and a `GameResult` scored from the player's side.
The UI and the engine bridge never receive a `Chess.Position`; squares are
integers `0..63` (`0 = a1`). `ApplyUci` throws on an illegal engine reply, and
`GameRoot` catches that before the board changes.

What does **not** exist today:

- No clock or time control. The game is player-untimed and the opponent uses a
  fixed `go nodes <budget>` budget; the archived metadata says
  `"opponent fixed-node budget; player untimed"`.
- No move history objects beyond `IReadOnlyList<string> UciMoves`; SAN exists only
  for the two most recent moves held by the UI.
- No selection history or event IDs.
- No thread safety: `GameSession` is main-thread only.

Consequence for Zero: `ZeroBoardFacts` can be built from the referee today, but
`clocks` must be nullable and `moves` needs a small history adapter before
telemetry exists.

### 1.2 Stockfish and analysis

At the Phase 0 audit Stockfish was **not used by the game**. `GameRoot` only
started Caissa for the opponent, and `UciEngine.BestMoveAsync` discarded every
`info` line. The lab still uses Stockfish for calibration, not as a linked
engine.

Implementation update (2026-11-26): `GameRoot` now starts optional Stockfish as
a separate UCI process for Zero, with a fixed 20,000-node search. The new
`UciEngine.AnalyzeAsync` parses `info depth/nodes/score cp|mate/pv` and
`bestmove` into `UciAnalysis`, while `BestMoveAsync` remains the move-selection
path. `GameRoot` normalizes the side-to-move score to the player, labels the
result as a fixed-node estimate with caveats, and stamps the exact
`position_version`; stale results are omitted from the observation. MultiPV and
SAN reconstruction are not implemented; the supplied PV is UCI, which is the
referee/engine language.

Consequence for Zero: `ZeroAnalysisFacts` is now populated when Stockfish is
available and remains null when it is missing or stale. The game never links
Stockfish, and no analysis is treated as current unless its position version
matches the snapshot.

### 1.3 UI and telemetry

`game/godot/src/GameRoot.cs` builds the entire UI in code: a 64-button
`GridContainer` board, status label, opponent picker, new-game/resign buttons, a
voice toggle, a conversation `RichTextLabel`, a Zero chat transcript with a
question field, rating label and a services label. `Main.tscn` contains only the
root `Control` with the script.

At the Phase 0 audit observable actions existed (select piece, change selection,
commit move, choose opponent, resign, new game, toggle voice), but they were
private method calls with no event IDs, timestamps or position versions.

Implementation update (2026-11-26): `GameRoot` now keeps a bounded event ring
buffer with stable IDs, millisecond timestamps and the current ply as
`position_version`, plus counts for every event type since the game started. It
records `game_start`, `opponent_selected`, `piece_selected`,
`piece_deselected`, `selection_rejected`, `move_committed`, `move_rejected`,
`resign`, `voice_toggled`, `chat_submitted` and `game_finished`. Selection
events carry the square; move events carry from/to and SAN. There is still no
hint button, legal-overlay event or analysis panel, and the Zero "character" is
still text plus WAV.

Consequence for Zero: `recent_ui_events` and `ui_event_counts` are now populated
from the real current game. The sample observation remains synthetic and says so
through its fixture path; it is not a recorded game.

### 1.4 LLM dialogue

`DialogueClient` posts one OpenAI-compatible request to
`http://127.0.0.1:8080/v1/chat/completions` with a strict JSON schema
`{speech, expression, delivery}`, `enable_thinking: false`, an 80-token cap and a
25 s timeout. `DialogueFacts` contains bounded referee facts only: opponent name
and style, phase, both last moves, captured piece, material balance, check flags,
result, player message and ply. Engine evaluation, Stockfish, hidden bot ratings
and model-authored state are absent.

`GameRoot` asks for a line only after an interesting bot move (capture, check,
mate, ply ≤ 2, or every sixth ply) or at game end. Output is sanitised
(`FallbackLines` on failure); `AppendDialogue` and `Speak` present it. There is no
commentary scheduler, cooldown, priority, evidence ID, beat, pose or repair
request. A generation counter cancels late replies after a new game.

Consequence for Zero: the process is a working **transport and fallback**, not the
Zero commentary pipeline. The Phase 0 `SpeechBeatPlan` contract is new and is not
consumed by `DialogueClient`.

`ZeroChatClient` is the direct-question path. It sends only facts with
`PlayerMayHear = true` **and** unlocked by the five-task disclosure track, plus
the canon header, the current task, interaction/result counts and a sanitized
`ObservationSnapshot`: board/FEN, bounded recent move history (40 plies), legal
moves, clocks, recent UI events (16) and optional Stockfish analysis. It does not serialize the observation's
`zero_canon`/`ForbiddenSpoilerIds`, locked fact text or the opponent's hidden
rating. The model's only output is a validated `DialogueLine`; it cannot call
`GameSession`, unlock lore or write the training state. Game-owned code
classifies a reflection/insight request and advances the task only when its game
threshold is met. Offline, malformed or rating-bearing output becomes a safe
fallback that still names the pending task.

### 1.5 TTS

`TtsClient` calls Chatterbox Turbo at `http://127.0.0.1:8765/speak` with
`{text, voice}` and expects 16-bit PCM WAV. `GameRoot` plays it through
`AudioStreamWav`; a failed service is silent, and the voice toggle disables
synthesis without hiding the subtitle/log text. The service reports
`ready`, `device`, `voices` and its 400-character cap; a request is per line, not
per beat. `services/tts/voices/` currently contains `sam.wav` only, while personas
name `collector`, `sergeant`, `bull`, `spider` and `surgeon`; missing references
fall back to the model's default voice (documented, rights-gated).

Consequence for Zero: Phase 4 must add a beat queue, subtitle-first behavior and
mute/interruption handling around this client. No service API needs to be
invented.

### 1.6 Rating, archives and catalog

`config/game-bots.json` (`caissa/game-bots/v1`) holds the five calibrated bots,
node budgets, measured in-game ratings ± 95% half-width, persona text and voice
ids, plus the loopback service URLs. `BotCatalog.Load` validates ids, budgets and
that only engine `caissa` ships. Match archives (`caissa/match/v1`) record the PGN
hash and metadata; `RatingClient` calls the Python Glicko-2 ledger and returns an
in-game-scale snapshot. The hidden opponent rating is shown to the player in the
opponent picker but never enters `DialogueFacts`.

Consequence for Zero: `ZeroPlayerStats` may carry the player's own in-game rating,
pool, deviation, interval and sample size. It must never carry the opponent's
rating, and it must label the scale as bot-calibrated, not FIDE.

### 1.7 Trust boundary

There is currently no AI write path. The LLM returns a `DialogueLine` value; the
TTS returns bytes; neither can call `GameSession`, commit a move, change a rating
or unlock lore. Engine moves are validated by `GameSession.ApplyUci` before they
apply. This satisfies the Phase 0 "no direct game-mutating AI access" exit check
and must remain true when Zero is wired in: the model may only produce validated
speech beats and semantic pose ids. The chat is read-only in the same sense: its
request is built from the current packet and referee state, and its reply can
only append text to the transcript.

## 2. Contracts

These live in `src/Caissa.Core/Zero` and are plain C# records serialized by
`ZeroJson` with snake_case names, string enums, omitted nulls and explicit units.
They are data, not controllers: no file, network, clock or Godot access.

| Contract | File | Purpose |
| --- | --- | --- |
| `ObservationSnapshot` | `src/Caissa.Core/Zero/ObservationSnapshot.cs` | The immutable, versioned read-only view sent to Zero |
| `SpeechBeatPlan` / `SpeechBeat` | `src/Caissa.Core/Zero/SpeechBeat.cs` | The model's only successful output |
| `PoseRegistryEntry` | `src/Caissa.Core/Zero/PoseRegistryEntry.cs` | Semantic pose metadata owned by the game |
| `CommentaryOpportunity` | `src/Caissa.Core/Zero/CommentaryOpportunity.cs` | A scheduler candidate before any model call |
| `ZeroDisclosureTask` / `ZeroDisclosureTrack` | `src/Caissa.Core/Zero/ZeroDisclosure.cs` | Game-owned task and interaction gates before chat lore |
| `ZeroFinalAssessment` | `src/Caissa.Core/Zero/ZeroFinalAssessment.cs` | Derived end-of-iteration skill/growth grades and report to Coty; never a memory or canon fact |

`ZeroCanonCompiler` (not a contract) loads `lore/zero/facts.json`, selects active
canon known by the current phase, fills `forbidden_spoiler_ids` for known but
inaudible facts, and returns canon facts Zero does not know as
`BackendOnlyFacts`. Backend-only entries are never placed in `ZeroCanonFacts`.
The phase order is the 30-game training iteration (`contact` -> `baseline` ->
`coaching` -> `pressure` -> `final_assessment`); `ZeroTrainingIteration` owns the
0-30 game schedule and asserts that its phases match the compiler's order.

### 2.1 `ObservationSnapshot`

Schema `caissa/zero-observation/v1`. Grouped rather than flat so each subsystem
maps to one owner:

- identity: `observation_id`, `game_id`, `position_version`, `observed_at_ms`
  (Unix epoch ms, UTC), `event_id`, `event_type`, `game_phase`;
- `board`: FEN, side to move, player colour, ply, result/termination, both check
  flags, player-perspective material in pawns, every accepted move (UCI + SAN +
  referee flags), last move;
- `clocks`: nullable player/opponent clocks and turn elapsed; completed move
  durations. **Null means untimed**, not zero; the current game sets every clock
  to null;
- `recent_ui_events`: stable `event_id`, `type`, `t_ms` (ms since game start),
  `position_version`, exact `source`, and optional square/from/to;
- `ui_event_counts`: per-type counts since the last committed move;
- `analysis`: engine/version, the position version it analysed, elapsed/depth/
  nodes, a normalized `score` (cp or mate, with player perspective) and MultiPV
  candidates with UCI/SAN PVs, plus confidence and caveats;
- `deterministic_insights`: rule-grounded facts, each with evidence IDs;
- `player_stats`: pool, scale, rated games, games played with wins/draws/losses,
  rating/deviation/95% interval, provisional flag, curriculum objective, preferred
  openings with sample size and score rate, and the ledger source;
- `zero_canon`: narrative phase, identity, role, motivation, facts with
  `zero_knows` / `player_may_hear`, and forbidden spoiler IDs;
- `commentary_context`: recent topics, last pose, available semantic poses
  (`pose_id` + intent only), cooldown, question allowance, hint mode, frequency
  and the player's direct question.

Invariants enforced by `Validate()`:

- the schema id is exact; ids are stable `[a-z0-9][a-z0-9_-]{0,63}`;
- every historical fact is stamped with a `position_version` no newer than the
  snapshot; `analysis.position_version` may be older and is then **not fresh**;
- `HasFreshAnalysis` is true only for an exact version match;
- a cp score must carry `player_centipawns`; a mate score must carry
  `mate_in_for_player` (non-zero) and no centipawn equivalent;
- `player_stats.games_played` must equal `wins + draws + losses`, and none of
  those counts may be negative;
- a canon fact may be player-visible only if Zero knows it; forbidden spoiler IDs
  must exist and must not be player-visible;
- available poses expose semantic ids and intents, never filenames, joints or
  animation speeds.

`HasEvidence(id)` answers whether an evidence id appears in the supplied UI events
or insights. The Phase 3 validator must still check that the evidence actually
supports the claim; the model's `evidence_ids` are not trusted.

### 2.2 `SpeechBeatPlan`

Shape `{beats, evidence_ids, topic}` exactly as the spec's suggested output.
`Validate(registeredPoseIds)` enforces:

- 1–2 beats, at most 35 words and 280 characters per beat;
- plain speech (no control characters, JSON/markup delimiters);
- one `pose_id` per beat, matching `[a-z][a-z0-9_]{0,31}` and present in the
  supplied registered set;
- at least one unique evidence id, and a stable topic id.

It does **not** claim the evidence is true, the lore is allowed or the line is
tactically correct. Those are Phase 3 validator responsibilities.

### 2.3 `PoseRegistryEntry`

Fields follow the spec manifest: `pose_id`, `intent`, `animation_state`,
`fallback_pose`, `min_hold_seconds`, `supports_talking`, `interruptibility`
(`any_time` / `after_beat` / `never`). Validation rejects a bad id, an empty
intent/state, a resource path in `animation_state`, a self-fallback, and a
negative or non-finite hold.

The semantic registry is `config/zero-poses.json`, containing the 11 approved
trainer poses from the archived pose study. `ZeroPoseRegistry.Load` validates it,
including duplicate ids and fallback references. The chat schema returns one
`beats` entry with `say` and a model `pose_id`; `ZeroChatClient` validates that
pose against the observation's `available_poses` and uses it unchanged. An
unregistered or missing pose is replaced with a registered safe fallback, and a
malformed or multi-beat reply becomes a safe single-beat plan or the existing
deterministic line. GameRoot uses the returned plan directly; there is no
independent opening, phase palette or comma/word-duration cycling. The approved
silhouette pose frames are now exported under `game/godot/assets/poses/zero/`,
but no `AnimationTree`, GLB or 3D runtime pose switch is wired. A reusable
static-PNG host exists under `game/godot/src/Presentation/Characters/`; it is
not mounted in `Main.tscn` yet.
The contract fixture still contains two **schema samples** (`neutral`,
`thoughtful`) used only to prove parse/validation.

### 2.4 `CommentaryOpportunity`

Schema `caissa/zero-opportunity/v1`. Fields: `opportunity_id`, `trigger`,
`priority` (`critical`/`high`/`medium`/`low`), `position_version`, `created_at_ms`,
`expires_at_ms`, `evidence_ids`, `reason`, `user_directed`. Validation requires a
stable trigger, at least one evidence id, unique evidence, and an expiry later
than creation so stale commentary can be cancelled.

`ZeroTriggers` names the current known triggers (`move_committed`, `capture`,
`check`, `game_end`, `user_question`, `idle_turn`, `opening_transition`); the
contract accepts future stable ids without a schema change.

## 3. Fixtures

`tests/fixtures/zero/`:

| File | Contents |
| --- | --- |
| `observation_sample.json` | Synthetic 1.e4 c5 2.Nf3 snapshot: full board facts, selection events, a current Stockfish-shaped analysis, one insight, sample player stats, contact-phase canon and empty pose availability. All numbers are sample data, not a real game. |
| `speech_plan_sample.json` | Two beats using sample evidence `ui-001` / `ui-003` |
| `pose_registry_sample.json` | Two contract-only pose entries |
| `commentary_opportunity_sample.json` | One medium-priority `move_committed` opportunity |

The fixture is internally consistent: the FEN matches the three-move history, all
evidence ids exist in the observation, and the analysis is stamped with the same
position version. `tests/Caissa.Core.Tests/ZeroContractTests.cs` parses, validates,
round-trips, and exercises rejection cases (unknown pose, three beats, 36-word
beat, self-fallback).

Run:

```bash
dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj
```

The contract tests do not need Godot, an engine, a model or a TTS service.

## 4. Phase 0 exit checklist

| Criterion | Status |
| --- | --- |
| Existing chess/Stockfish/UI/LLM/TTS systems documented | Done (section 1) |
| `ObservationSnapshot` defined and parseable | Done |
| `SpeechBeat` / `SpeechBeatPlan` defined and parseable | Done |
| `PoseRegistryEntry` defined and parseable | Done (semantic registry; no art) |
| `CommentaryOpportunity` defined and parseable | Done |
| Fake event fixture seeded | Done (`tests/fixtures/zero/observation_sample.json`) |
| Story canon configured | **Done** — lore bible v1.0 is archived verbatim in `lore/zero/story.md`; `canon.md`, `zero.md`, `knowledge.md` and the ledger are populated (43 entries at revision 4: 41 active, 2 retired; 38 active canon, 3 working-rule drafts). The 30-game training gates are in place; deferred saga material and the Ending III pitch await author review |
| Deterministic canon compiler | **Done** — `ZeroCanonCompiler` selects phase-visible canon, fills forbidden spoiler IDs and keeps backend-only facts separate; focused tests cover phases, drafts/retired entries, milestones and invalid gates |
| No direct game-mutating AI access | Confirmed; contracts are data only |
| At least 7 starter poses | **Done as semantic ids** — 11 approved QBX poses are registered; silhouette PNGs are exported, GLBs remain archived |

## 5. Gaps for the next phases

1. **Phase 2 telemetry (implemented 2026-11-26):** event IDs, timestamps,
   `position_version`, a bounded ring buffer and type counts now live in
   `GameRoot`; clocks stay explicitly null for the untimed game. Hint/overlay
   events remain future work.
2. **Analysis adapter (implemented 2026-11-26):** `UciEngine.AnalyzeAsync` parses
   Stockfish score/depth/nodes/PV, and `GameRoot` normalizes to the player and
   omits stale results. MultiPV and SAN reconstruction remain future work.
3. **Snapshot builder (implemented 2026-11-26):** `GameRoot.BuildZeroObservation`
   assembles the immutable `ObservationSnapshot` from `GameSession`, UI telemetry,
   optional Stockfish analysis and the canon store. Player stats remain null
   until the rating ledger is passed into the builder.
4. **Canon:** the lore bible is ingested into `lore/zero/story.md`, distilled into
   `canon.md` and `zero.md`, and extracted into `facts.json` (43 entries: 41
   active, 2 retired; revision 4). `ZeroCanonCompiler` now compiles packets for
   the 30-game training iteration, and `ZeroTrainingIteration` owns the game
   schedule. Review the deferred saga material and Ending III pitch, keep the
   ledger green with `scripts/validate_zero_lore.py`. `ZeroNarrativeBackend` now
   owns progress and satisfied disclosure milestones, and `GameRoot` records
   completed games; the remaining wiring is to feed the compiled packet into
   Zero's dialogue prompts.
5. **Scheduler/validator:** implement `CommentaryOpportunity` production,
   cooldowns, stale cancellation, `SpeechBeatPlan` validation against evidence and
   lore, bounded repair, then wire TTS per beat. Semantic pose selection now
   covers question/reflection thinking, insight eureka and phase-specific talking
   cycles; the chat schema now accepts and validates a model pose choice. Remaining
   pose work is an animation host and GLB art, and audio-synced cue timing.
