# Zero interaction (Phase 3; Phase 5.2 curriculum section)

Status: **implemented and exercised end to end in `Main.tscn`** with scripted
providers, the real local Qwen model and real Chatterbox Turbo audio. This
document owns the dialogue transaction contract, the event policy, the playable
stage mount and the validation record. `docs/ZERO_PRESENTATION.md` owns the
character/pose layer.

The approved artwork, pose manifest, animation host, blockout room, camera
presets and chess rules were reused. No new artwork, skeletal animation, lip
sync, holographic effect, narrative branch or progression system was added.

## Boundaries

| Owner | Path | Owns | Must not do |
| --- | --- | --- | --- |
| Chess referee | `src/Caissa.Core/Chess` | legality, FEN/PGN, result, material, check | render, speak, call a model |
| Game adapter | `game/godot/src/GameRoot.Interaction.cs` | referee facts, training context, policy inputs, UI buttons, lifecycle of the game session | reimplement rules or inference |
| Coordinator | `game/godot/src/Interaction/CharacterInteractionCoordinator.cs` | one transaction at a time, queue, cancellation, validation, voice prep, playback, presentation phases | know chess, evaluate a position, call a model directly, touch scene nodes outside its audio player/presentation seam |
| Dialogue providers | `game/godot/src/Interaction/{Scripted,LocalLlm}DialogueProvider.cs` | produce an untrusted response | write game state, choose a move, bypass validation |
| Voice providers | `game/godot/src/Interaction/CharacterVoiceProviders.cs` | produce WAV bytes or a silent lifetime | start playback or change poses |
| Presentation | `CharacterPresentationController` | Idle/Listening/Processing/Speaking/Settling, registered pose resolution | accept unregistered pose ids |
| Stage view | `game/godot/src/Interaction/GameStageView.cs` | display the blockout viewport, mount Zero, mirror referee occupancy | input, chess simulation, independent board state |

The coordinator is character-agnostic: character id, session id, providers,
policy, presentation and voice player are injected. A second character needs a
new `CharacterId` and presentation/provider instances, not coordinator changes.

## Authored voice pack

The narrative authoring surface is `lore/zero/`:

- `personality.md` is the character, relationship, teaching and fact-firewall
  definition used to keep the local model in voice.
- `opening.json` divides the 75–90 second introduction into 11 separately
  synthesized beats. Each beat has a stable clip id, a semantic emotion/intent
  pair and an authored pause; no pose id or audio asset is invented.
- `commentary.md` is a selection bank whose entries are dormant until the
  backend supplies the named verified fact. It is deliberately not a prompt or
  a source of free-floating Stockfish claims.
- `reactions.json` holds 20 short authored reactions. They still require their
  gates; a move-quality reaction cannot fire merely because a move occurred.
  Phase 5 adds verified move-quality facts for excellent/good/inaccuracy/blunder/
  particularly-poor moves, so those reactions can be selected only when bounded
  before/after analysis established the label. The active/dormant matrix is in
  `docs/PHASE5_REPORT.md`.

`ZeroChatClient` now carries a compact version of the personality, relationship,
uncertainty and fact-firewall rules plus a few tone references. The tone
references are style only; none is a reusable chess claim. The full commentary
library stays out of the prompt so the model cannot quote an ungated line.

The opening and fixed scripted fallbacks are **authored and wired** in Phase
4.5. Candidate clips were generated for the intro, reactions and scripted lines,
but none is approved; without `CAISSA_ZERO_AUDITION=1` the engine synthesizes the
lines through Chatterbox. Approved clips, if added under `approved/`, take
precedence over live synthesis. No new pose was added.
Semantic cues resolve against the existing eleven-pose registry, for example
`surprised` + `insight` → `eureka` and `guarded` + `evaluate` → `arms_folded` for
the hesitation beat (`thinking` is registered but not speaking-compatible).

## Authored sequences and scoped evidence

`GameRoot.Authored.cs` loads the generated runtime data from
`assets/zero/opening.json`, `assets/zero/reactions.json` and
`assets/zero/scripted-lines.json`. The 11-beat first
meeting is submitted as 11 normal `AuthoredSequence` requests through the
existing coordinator, one clip per request. The runner owns pauses, skip,
interruption and resumption:

- a direct question interrupts the current beat; after the answer the sequence
  resumes at the cut-off beat;
- skip stops the current beat and the remainder, and marks the introduction as
  delivered for this run;
- a new game cancels the old sequence and every callback is session-gated;
- the production path posts awaited continuations through a Godot main-thread
  `SynchronizationContext`, so presentation and logs are never touched from a
  provider thread.

The full intro plays once for a fresh training ledger (0 completed games). In
development, `CAISSA_ZERO_INTRO=1` forces it and `CAISSA_ZERO_INTRO=0` disables
it. F9 replays it; F11 skips it. The skip button is visible only while the
sequence is playing.

Debug builds also expose overrides for the en passant lesson, none of which
rewrite ledger provenance. `CAISSA_ZERO_START_FEN` starts the match from a legal
FEN and gives the player the side to move. `CAISSA_ZERO_REPLAY_EN_PASSANT=1` lets
the authored introduction play again for a profile that already recorded it. The
introduction is still queued by a real en passant capture, so
`CAISSA_ZERO_AUTO_MOVE=e5d6` can supply one. `CAISSA_ZERO_AUTO_MOVE` takes a
comma-separated list; every move after the first waits for an active lesson, so
`e5d6,g1f3` interrupts the introduction and exercises the stale-board re-queue.
A replayed introduction logs `authored-lesson: replayed` with the original
event, never a second `introduced` line. Release builds ignore these variables.

`AuthoredDialogueProvider` returns the authored line verbatim. Authored requests
carry `MaxSpeechCharacters=600` so the approved exposition is not truncated;
normal model replies keep the 280-character limit. The authored voice provider
tries `approved/<clip>.wav`, then `candidates/<clip>.wav` only in audition mode,
then the active live voice provider. `ScriptedVoicePack` applies the same rule to
fixed scripted lines, but looks up the clip by exact normalized speech text; a
changed line uses live synthesis instead of a stale recording. Fact-bearing
scripted lines remain live. Playback still belongs to the coordinator's single
audio player.

`DialogueSourceSelector` always chooses authored narrative first, hints as
scripted facts, verified authored reactions before the model, and silence when an
unsolicited line has no verified fact. A model never decides which authored event
is authoritative.

`CharacterDialogueFacts.Evidence` now carries stable, scoped facts. Current
position/match/session facts include the session id and board revision; training
history, identity, relationship and audible lore do not. `ZeroChatClient`
serializes the scopes and their rules, and the prompt explicitly forbids phrasing
history as the current result. Locked lore remains outside both the audible list
and the evidence ledger.

## Playable stage

`Main.tscn` remains a `Control` root. The left column now contains, top to
bottom, the stage panel, the existing 2D board and status. `GameStageView`
loads `res://scenes/Blockout.tscn` with:

```
CaptureOnReady = false
DisplayStage = false
MountZero = true
MirrorBoard = true
InitialPov = SeatedTrainer
```

The blockout already owns a dedicated `SubViewport` with `OwnWorld3D`; the view
displays `stage.ShotViewport.GetTexture()` through a `TextureRect`. Wrapping the
blockout in a new `SubViewportContainer` would create a second world or show an
empty outer viewport, so the existing viewport texture is the justified layout.
`TextureRect.StretchMode = KeepAspectCentered` preserves the 780x650 production
frame under resize; the panel uses `SizeFlags.ExpandFill` and the board keeps
52 px squares.

Zero is instanced by `Blockout` under the environment-owned `ZeroAnchor` at
`(0, 0, -1.90)` and uses the approved `ZeroProjection`/`CharacterPoseRegistry`
stack. `Main` does not create a character, camera or pose resources.

`MirrorBoard` empties the blockout's static piece set. `GameStageView.SyncBoard`
copies only `GameSession.PieceAt` occupancy into 64 proxy `MeshInstance3D` nodes;
`Blockout.SyncBoard` hides empty squares, assigns the ivory/ebony material and
updates the proxy mesh/position. It performs no legality, turn or result logic.
`BeginInteractionSession`, every accepted move and every new game call it. The
stage therefore cannot drift from the referee: it has no separate state.

The stage texture ignores mouse input and has no input handlers. Chess clicks
remain owned by the existing board buttons and the existing `_busy`/`_finished`
gates, so the 3D panel cannot duplicate input or a chess simulation.

## Event policy

`DialogueEventPolicy` is deterministic and uses no randomness, wall clock or
model output. Priorities are derived from the trigger:

| Trigger | Priority | Cooldown/interruption |
| --- | ---: | --- |
| Inactivity | 10 | idle 30 s, repeat 60 s; disabled unless `CAISSA_ZERO_INACTIVITY=1` |
| Player move | 40 | 12 s per delivered player-move comment; only significant moves |
| Session start | 80 | once per session |
| Match completion | 90 | once per terminal result |
| Assistance request | 95 | bypasses commentary cooldown; can interrupt with margin 5 |
| Direct question | 100 | highest; interrupts lower-priority work |

Routine piece selection, deselection, mouse movement, voice toggle, opponent
selection and ordinary UI never call the coordinator. `PlayerMove` requires
`Significant == true`; `IsSignificantMove` accepts capture, check, mate,
promotion, ply <= 4 and every eighth ply. A routine move is denied with
`policy:routine-move` and creates no transaction.

Commentary policy is deliberately stable rather than immediate. When the player
makes a significant move, `GameRoot` records it as a pending comment. The
comment is requested only after the opponent's reply has been applied, at the
current board revision. This is an explicit policy permitting the line to
describe the player's move after the reply; it is not stale commentary: the
request is built from the stable post-reply position. If the player moves again
before it completes, the revision advances and the coordinator cancels it as
`stale-board-revision`. If a player move ends the game, the pending comment is
cleared and match completion owns the line.

`BoardStateRevision` increments on every accepted move. A revision-sensitive
transaction is cancelled when the revision advances. Direct questions and
assistance requests are not revision-sensitive, but they still cannot be
applied by a superseded transaction.

## Transactions

`CharacterDialogueRequest` carries the interaction id, character id, session id,
trigger, question kind, significance, player question, prompt, board revision,
referee facts, allowed poses/emotions/intents, provider preference, revision
requirement, voice id and an opaque provider context. The coordinator assigns
the id when the caller leaves it empty.

Phases: `Queued`, `Generating`, `PreparingVoice`, `Playing`, `Settling`,
`Completed`, `Cancelled`, `Failed`, `Denied`. `Completed`, `Cancelled`, `Failed`
and `Denied` are terminal. A transaction also records provider ids, validated
speech/pose/cue, generation/voice/playback durations, audio-prepared/started/
completed flags, cancellation reason and failure text.

Each transaction has its own `CancellationTokenSource` and completion source.
Public members run on Godot's main thread. Provider and voice work is awaited
off the main thread; every continuation is marshalled back with
`Callable.CallDeferred` before it touches transaction or scene state. No
inference runs on the render/input thread. `InteractionSmoke` asserts that the
Godot frame counter advances during a slow provider request.

Every continuation re-checks that it still owns the active transaction and the
current session. `Finish` releases the active slot before waking a waiter, so a
new request can start immediately. Stale callbacks complete nothing, change no
presentation and cannot revive a cancelled transaction. `BeginSession` cancels
all active and queued work with `new-session`, clears the queue, restores the
presentation and starts a fresh policy session; a late request from the old
session is denied with `session-mismatch`.

Failure paths call `Presentation.RestoreIdle()` (through `EndSpeaking(true)` when
a speech had started) and complete the transaction as `Failed`; they never leave
Zero in Processing or Speaking. Policy-denied requests are terminal `Denied`
results and do not touch presentation.

Queue depth is capped at two. A lower-priority request queues behind the active
transaction; a higher-priority request that clears the interruption margin
cancels the active one with `superseded:<trigger>`. A queued request that is
superseded by a newer session or revision is completed as cancelled and removed.

## Providers

Dialogue:

- `ScriptedDialogueProvider` uses only the supplied facts and question kind. It
  is deterministic, model-free, and the production fallback.
- `LocalLlmDialogueProvider` reuses the existing `ZeroChatClient`. The game
  builds the already-sanitized `ZeroChatRequest` and passes it as
  `ProviderContext`; the provider does not know chess or the scene tree. It
  returns the model line and the first validated beat pose. Cancellation is
  forwarded to the HTTP request.

Voice:

- `SilentVoiceProvider` returns a silent, text-length lifetime.
- `PrerecordedVoiceProvider` loads `res://assets/voice/zero_prerecorded.wav`
  (1.4 s mono 24 kHz tone fixture). It is a timing fixture, not a performance.
  The editor reads the raw file; an exported PCK reads the imported PCM
  `AudioStreamWav` fallback so the fixture remains available without a loose WAV.
- `ChatterboxVoiceProvider` reuses `TtsClient` and the existing Chatterbox
  service; it never starts a second inference stack. The service is probed
  before use and every request is cancellable.

The scripted and prerecorded providers require no model. Selection is:

- `CAISSA_ZERO_DIALOGUE=auto|scripted|local` (default `auto`; local only after
  the readiness probe, scripted otherwise).
- `CAISSA_ZERO_VOICE=auto|silent|prerecorded|chatterbox` (default `auto`;
  Chatterbox only after the TTS health probe, silent otherwise).

Hints force `ProviderPreference.Scripted`. The model's contract forbids
recommending a specific move; the hint text is the deterministic Stockfish
candidate fact. This keeps the move recommendation authoritative and auditable.

## Presentation integration

The coordinator binds the existing `CharacterPresentationController` through
`IInteractionPresentation`:

| Interaction point | Presentation |
| --- | --- |
| session start / question accepted, before work | `BeginListening` (or Idle for unsolicited) |
| provider request outstanding | `BeginProcessing` (Thinking pose) |
| validated text, before voice is ready | text is emitted; `BeginSpeaking` only when audio starts, otherwise text lifetime holds the speaking phase |
| actual `AudioStreamPlayer.Playing` | `BeginSpeaking(cue, poseId)`; playback owns the duration |
| audio finished or text lifetime ended | `EndSpeaking` -> Settling -> Idle |
| cancellation/failure | `EndSpeaking(true)`/`RestoreIdle` |

The coordinator creates one dedicated `CharacterVoice` player and calls
`BindVoice(player, IsCurrentAudioTransaction)`. The controller ignores
`AudioStreamPlayer.Finished` unless that predicate says the callback belongs to
the active transaction. The interaction smoke checks that the predicate is false
after completion. The coordinator also checks the transaction id before it
accepts its own audio-finished signal.

The model-facing contract is validated twice: `Caissa.Core` resolves model beats
to registered pose ids and the Godot `CharacterResponseValidator` strips
unregistered poses, emotions and intents, rejects rating-bearing speech and
sanitizes markup. A missing pose becomes the registered cue fallback; an invalid
cue stays an empty/wildcard cue. Unknown text still has to pass
`DialogueClient.Sanitise`.

## Player interface

The right panel adds Evaluate, Hint, Last move and Progress buttons beside the
existing free-form input. Each maps to an explicit context policy:

| Request | Context and reveal policy |
| --- | --- |
| Free-form | Bounded question plus the sanitized `ZeroChatRequest` observation; no hidden facts or ratings |
| Evaluation | Stockfish analysis only when `PositionVersion == session.Ply`; otherwise null and an explicit unavailable line. Reports score, depth and node count |
| Hint | Same freshness gate; the first Stockfish candidate only, delivered by the scripted provider. No model-selected move |
| Last move | The player's own last move only; before the player has moved it reports that fact instead of borrowing the bot's move |
| Performance | Completed-game ledger (`ZeroNarrativeBackend.Progress`) and optional rating snapshot; zero games returns null and an explicit "not enough evidence" line. No invented grade or numeric character rating |

The evaluation and hint facts are built from `ZeroAnalysisFacts`; a stale
analysis is not presented as current. The performance facts require
`games_played == wins + draws + losses` and are null when the ledger is
inconsistent. The model interprets these strings but cannot change their
underlying values or classifications.

## Diagnostics

`CharacterInteractionDiagnostics` is a debug-only `CanvasLayer`, hidden by
default and toggled with F10. In release builds it creates no UI and accepts no
input. It shows session id, active/last interaction id, trigger, board revision
and latest revision, phase, queue depth, priority, dialogue/voice provider,
generation/voice/playback durations, audio flags, pose/emotion/intent,
presentation state/cue/resolution, last cancellation reason and last failure.

`ZeroStage`, `Sprite3DPosePreview` and the production `ZeroProjection` remain
unchanged and available for pose inspection. The diagnostics are not referenced
by a release scene.

## Validation

All commands run from the repository root with
`Godot_v4.7.2-stable_mono_win64_console.exe` (`GODOT` below).

### Automated, model-free

```bash
dotnet build game/godot/CaissaGame.csproj --nologo
$GODOT --headless --path game/godot res://scenes/dev/InteractionSmoke.tscn
$GODOT --headless --path game/godot res://scenes/dev/ZeroPresentationSmoke.tscn
$GODOT --headless --path game/godot res://scenes/dev/CharacterAnimationHostSmoke.tscn
$GODOT --headless --path game/godot --quit-after 90 res://scenes/dev/ZeroStage.tscn
$GODOT --headless --path game/godot --quit-after 30 res://scenes/dev/Sprite3DPosePreview.tscn
$GODOT --path game/godot --resolution 640x320 res://scenes/dev/PoseRendererComparisonSmoke.tscn
```

Observed on 2026-11-26:

- Build: **0 warnings, 0 errors**.
- `InteractionSmoke`: **PASS**. Covers routine-move denial, significant-move
  allowance, cooldown expiry, direct-question interruption, validator stripping
  of unregistered poses/tags and rating speech, scripted session/direct/
  evaluation/hint/last-move/performance/free-form transactions, honest
  empty-evidence responses, provider failure recovery, new-session cancellation,
  old-session denial, stale-board cancellation, all five question kinds, a full
  Fool's-mate match (`f2f3 e7e5 g2g4 d8h4`), the 3D stage mirror (32 starting
  proxies, 31 after `e2e4 d7d5 e4xd5`), the audio callback gate, and the
  prerecorded WAV. The prerecorded path measured **1434 ms** playback.
- `ZeroPresentationSmoke`, `CharacterAnimationHostSmoke`, `ZeroStage` and
  `Sprite3DPosePreview`: **PASS/exit 0**; the production projection remains at
  `(0, 0, -1.9)`, with the 500x700 texture at `(0, 0.95, -1.9)`.
- `PoseRendererComparisonSmoke` (windowed, real Vulkan renderer) — **PASS**;
  two-sprite mid-fade min alpha 0.490, single-plane 1.000. The renderer was not
  changed in Phase 3.

### Scripted + silent in the real Main scene

```bash
CAISSA_LLM_URL=http://127.0.0.1:18080 CAISSA_TTS_URL=http://127.0.0.1:18765 \
CAISSA_ZERO_DIALOGUE=scripted CAISSA_ZERO_VOICE=silent \
$GODOT --headless --path game/godot --resolution 1280x820 res://scenes/Main.tscn
```

Observed: the stage mounted at the production `SeatedTrainer` POV, Zero resolved
under `ZeroAnchor` at `(0, 0, -1.9)`, the board mirrored 32 referee pieces, the
session-start line completed through Idle, and a gameplay check
(`CAISSA_ZERO_AUTO_MOVE=e2e4`) produced one player-move line after the opponent's
reply (`revision=2`) that completed through Speaking and Idle. No duplicate
greeting or TTS call remained after the legacy dialogue path was removed.

### Scripted + prerecorded

`InteractionSmoke` loads the real WAV through `AudioStreamPlayer`. It measured
**1434 ms** (headless) and **1407 ms** windowed for the 1.4 s fixture. This
verifies that playback, not an estimated text timer, owns the speaking lifetime.

### Real LLM without voice

```bash
CAISSA_ZERO_DIALOGUE=local CAISSA_ZERO_VOICE=silent \
CAISSA_ZERO_AUTO_ASK="What should I focus on in this opening position?" \
CAISSA_ZERO_AUTO_QUIT=1 \
$GODOT --headless --path game/godot --resolution 1280x820 res://scenes/Main.tscn
```

Observed: bundled llama.cpp selected the **GPU** backend (`owned=True`), the
readiness probe reported `llm=True`; the direct question returned
`from_model=True` from `local-llm` with pose `talking_3`, generation **1560 ms**
and a text lifetime of **4001 ms**. The pre-load session-start request fell back
to the authored offline line, as designed. No Chatterbox process was required.

### Real LLM + real Chatterbox

Chatterbox was started separately and verified before the run:

```bash
services/tts/.venv/Scripts/python.exe services/tts/app.py
curl http://127.0.0.1:8765/health
# {"ready":true,"model":"chatterbox-turbo","device":"cuda","mock":false,...}
```

Then, in the real Main scene:

```bash
CAISSA_ZERO_DIALOGUE=local CAISSA_ZERO_VOICE=chatterbox \
CAISSA_ZERO_AUTO_MOVE=e2e4 CAISSA_ZERO_AUTO_QUIT=1 \
$GODOT --path game/godot --resolution 320x200 res://scenes/Main.tscn
```

Observed: GPU llama.cpp plus real Chatterbox, a player move against The
Collector, and one gameplay line:

```
zero interaction: trigger=PlayerMove provider=local-llm from_model=True
  pose=talking_1 cue=neutral/calm
  speech="You've opened with e4, a solid choice against Zero."
finish phase=Completed voice=chatterbox gen_ms=1529 voice_ms=2059 play_ms=3199
```

A separate free-form run produced a model line with `gen_ms=1507`,
`voice_ms=4585`, `play_ms=4482`; a second free-form run measured `voice_ms=6664`,
`play_ms=6169`. Every completed real-audio run reported `phase=Completed` with a
non-zero `play_ms`; `InteractionSmoke` separately asserts `AudioPrepared` and
`PlaybackCompleted` on the prerecorded path. A direct question submitted while
the pre-load session-start line was still pending cancelled that line as
`superseded:DirectQuestion`; it did not resume.

These are single-session measurements on this machine, not a soak or a claim
about every GPU. They establish that the production providers and the real audio
path work together, not that model prose is always correct.

## Phase 5.2 curriculum and authored teaching

Phase 5.2 keeps the Phase 3 transaction contract unchanged. The curriculum is a
separate deterministic layer that proposes a concept; the existing lesson
controller turns the proposal into an authored introduction, quiz or structured
exercise through the same coordinator. See `docs/ZERO_CURRICULUM.md`,
`docs/ZERO_EDUCATIONAL_CONTENT.md` and `docs/ZERO_CONCEPT_AUTHORING.md`.

- `GameRoot.Curriculum.cs` observes committed moves and queues opportunities. It
  starts nothing while the interaction channel is busy, a lesson is pending, it
  is not the player's turn, or pacing says no.
- The player-facing `Coaching` option button selects `normal`, `reduced
  unsolicited` or `requested only`; the frequency settings are stored separately
  from the concept ledger and contain no evidence or mastery.
- An explicit concept request in chat may bypass frequency pacing and recent
  dismissal adaptation, never the assistance or strict-assessment gates. A
  concept introduction may be replayed without writing a second introduction
  receipt.
- A selected practical recommendation reuses the authored exercise controller;
  its qualifying evidence is the exact registered exercise that failed on two
  independent games. Completion records application evidence, not verbal recall.
- A `Dismiss lesson` control records only an intentional player dismissal of an
  unsolicited live lesson while it is still interactive. It is hidden and the
  recording action is refused once the lesson is `Complete` or `Deferred` (and
  for feedback, suspended and closed states). A windowed disposable-profile
  check logged `visible=True` at `ExerciseAwaiting` followed by `visible=False`
  at both terminal nodes, with no dismissal journal in either profile. The
  separate per-profile journal drives bounded, temporary frequency adaptation;
  explicit requests remain available. Board revision, shutdown, provider
  failure, interruption, debug automation, suspension and explicit requests are
  not dismissals.
- Before a queued planned or practical lesson starts, the adapter revalidates
  profile, concept, position, assistance and receptiveness. Exact authored
  catalog matching is authenticity, not authorization to deliver in the current
  context.
- Authored lesson requests carry `AuthoredLessonContext`. The response validator
  exempts that context from the model-facing tactic-name and tactic-claim gates,
  because the text is curated catalog content rather than a model reply. A
  free-form model response still obeys the full assistance policy. All other
  validation (revision, cues, poses, result/check/evaluation/move claims) still
  applies to authored requests.
- Fresh live lesson beats are logged as `authored-lesson: introduced`; a replay
  logs `authored-lesson: replay override`, never a second introduction.
- Debug builds expose `CAISSA_ZERO_CONCEPT`, `CAISSA_ZERO_COACHING`,
  `CAISSA_ZERO_STRICT=1`, `CAISSA_ZERO_AUTOPILOT=concept|practical`,
  `CAISSA_ZERO_AUTOPILOT_ANSWER=wrong` (a legal wrong exercise answer for the
  practical Deferred path) and the acceptance probes; these are absent from
  release behavior. Strict assessment
  withholds the current Hint, Evaluation and Last Move requests and defers
  explicit concept requests until the player's move is committed. The debug-only
  `CAISSA_ZERO_STRICT_HINT=1` and `CAISSA_ZERO_STRICT_ASK` probes exercise those
  refusals before a `CAISSA_ZERO_AUTO_MOVE` trigger.

## Known limitations

- **Warm-up fallback.** A session-start request made before the local model is
  healthy uses the authored offline line. In `auto` mode the coordinator is
  scripted until the probe succeeds; in explicit `local` mode the session start
  may show the fallback. No retry is attempted after warm-up.
- **Model correctness.** The model receives bounded facts and its response is
  sanitized, but it can still make an unverified chess claim; the existing
  quality review caveat remains. Hints never come from the model.
- **Chatterbox cost.** The real path took 2.1-6.7 s of voice preparation and
  used the CUDA service. CPU-only TTS was not measured; the silent provider is
  the fallback.
- **Stage framing.** The production trainer shot is head-to-waist by design. The
  stage panel is wide and short, so the 780x650 frame is letterboxed with
  `KeepAspectCentered`; the full-body review lens is still development-only.
- **Visual layout.** This phase verified stage mounting, anchor coordinates,
  texture size, board mirror counts and runtime logs. It did not add a
  screenshot/visual-layout assertion for `Main`, and did not click through every
  button in a rendered window.
- **No release build in the Phase 3 review.** These Phase 3 measurements were
  taken from the editor project. The later Phase 5.2 release probe is recorded
  separately in `docs/PHASE5_2_REPORT.md`.
- **Scope.** No lip sync, skeletal animation, new artwork, holographic effects,
  narrative branching, persistent emotion or progression was added; no approved
  asset was regenerated.
- Inactivity commentary is implemented but disabled by default and was not
  exercised in a live match.
- Changes are uncommitted; no commit, push or deployment was made.

## Files

New in Phase 3:

- `game/godot/src/Interaction/InteractionContracts.cs`
- `game/godot/src/Interaction/DialogueEventPolicy.cs`
- `game/godot/src/Interaction/CharacterResponseValidator.cs`
- `game/godot/src/Interaction/ScriptedDialogueProvider.cs`
- `game/godot/src/Interaction/LocalLlmDialogueProvider.cs`
- `game/godot/src/Interaction/CharacterVoiceProviders.cs`
- `game/godot/src/Interaction/CharacterInteractionCoordinator.cs`
- `game/godot/src/Interaction/CharacterInteractionDiagnostics.cs`
- `game/godot/src/Interaction/GameStageView.cs`
- `game/godot/src/Interaction/InteractionSmoke.cs`
- `game/godot/src/GameRoot.Interaction.cs`
- `game/godot/scenes/dev/InteractionSmoke.tscn`
- `game/godot/assets/voice/zero_prerecorded.wav`
- `docs/ZERO_INTERACTION.md`

Modified: `GameRoot.cs` (stage, input/layout, session hooks, removal of the
legacy duplicate dialogue/audio path), `Blockout.cs` (shot viewport access,
mirror proxies and count), `CharacterPresentationController.cs`
(`IInteractionPresentation`, gated `BindVoice`, `RestoreIdle`).

Unchanged but relevant: `export_presets.cfg` already includes `*.json` and
`export_filter="all_resources"`, which covers the WAV fixture in a packaged
build; no export was produced in this phase.

## Conversation context and stage navigation

Zero receives up to eight recent displayed lines from the local dialogue transcript,
including his own previously spoken responses and earlier matches. The current
question is not repeated in that history. The prompt treats that history as
untrusted dialogue, not verified chess evidence or authority to disclose locked
lore; the existing gated canon and referee evidence remain authoritative. This
short window complements the longer-term semantic player-statement index. If the
transcript cannot be read, a warning is logged and the current request continues
without recent dialogue. Retrieval and model responses are still fallible.

In the board view, hover Zero and click the prompt to open conversation. In the
trainer view, hover and click the board to return to play; this first click only
changes view and does not move a piece. The hover prompts respect HUD controls.

## Journal and delivery receipts

The Journal uses reviewed sections keyed to completed authored introduction,
prologue story and lesson delivery events. The coordinator emits the source id only after the full
line finishes in the voice or text-fallback lifecycle; cancelled and untrusted
model responses cannot unlock an entry. After completion, a blue journal-update
link appears in chat. Sections of one page unlock independently. The journal
voice option synthesizes reviewed text only on explicit player request.

Profile-scoped receipts live in `user://zero/journal-receipts-v1.json` and are
written atomically. Existing conversation transcripts are retained and are not
imported as proof of delivery. Migration recognizes completed lesson introductions
in the current player's concept ledger only when their match is supported by a
valid active checkpoint or matching archived metadata and PGN hash. Unverifiable
history stays in the original transcript. Corrupt or mismatched journal state
fails closed without overwriting it. Narrative lines still appended directly to
chat are not treated as completed delivery events and require the separate
story-delivery work before they can unlock new lore pages.

The reviewed catalog covers the introduction, selected prologue reflections,
four authored chess lessons and their associated pieces. Other lore, opening and piece pages require
additional reviewed content and stable, actually delivered source events; they
are not inferred from generated dialogue. Chess illustrations remain examples,
not the live board. The journal retains its small conversation input and optional
on-demand voice reader.

The prologue bank's selected story lines use `sequence:prologue-story:<bank-id>`
receipts and remain text-only; no new voice assets are generated. Legacy story
receipts are retained for save compatibility but do not prove journal delivery.
The authored bank is a set of independent candidates: unreleased variants,
unverified memory anomalies and claims about player performance are not queued.
`lore/zero/chess-sources/PROLOGUE_CHESS_REFERENCE.md` contributes selected
general explanations to the generated chess index; it does not register lessons,
grade recall, or supply evidence about a live position.

## Typed hint requests

### Recall credit and practice feedback

Each new verbal attempt stores its graded result separately from
`independent_recall_eligible`, the lesson controller's pre-answer decision.
The ledger awards delayed recall or records a retention failure only when that
field is explicitly true, the introduction and delay gates are satisfied,
and no assistance was used. An absent field fails closed for new attempts;
historical attempts and their existing milestones are not rewritten. Correct
practice remains `Correct` but does not earn independent recall, and receives
the existing authored practice confirmation.

Answer-bearing clarification/correction and assistance mark the active quiz
contaminated when playback or text display begins, not when the interaction is
queued. The checkpoint records this exposure for interrupted/restarted lessons.
A branch alone is not exposure. Unknown model-generated related answers do not
yet have a general semantic exposure classifier; question identity and full
pre-exposure revalidation remain separate follow-up work.

The deterministic recall grader uses word-boundary matching rather than
arbitrary substrings and treats recognizable questions, quotations, uncertainty
and certain conflicting formulations as ambiguous. Ambiguous answers receive a
neutral, text-only clarification that contains no answer; it does not itself
contaminate independent recall. Existing concept-specific partial and incorrect
feedback remains unchanged. The grader is still a bounded lexical rubric, not a
complete semantic verifier: unrecognized paraphrases may require clarification,
and unrecognized contradictions may still be misclassified. The model cannot
award recall or independently validate its own interpretation.

Both the main chat and journal chat route recognized requests such as “can I have
a hint?” and “any tips?” through the scripted, engine-backed assistance path.
The first response names a piece and square to consider; an explicit request for
a move, or a short “yes” immediately after Zero offers one, supplies the
referee-validated engine candidate in plain language. The offer applies only
to the same match and board and is cleared by other dialogue.

If analysis is still running, the game waits up to 20 seconds. It checks the
match, FEN, revision, engine status and legal move before responding; changed
positions, unavailable analysis and timeouts produce a notice instead. Hints
are revision-bound during voice preparation. Strict-assessment rules and active
lesson handling remain in force.
