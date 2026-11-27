# Phase 4 — Runtime Optimization, Reliability and Player Experience

Date: 2026-11-26. Scope: improve the existing Phase 3 Caissa vertical slice without
adding gameplay. No commit, push, deployment or publication was performed.

Phase 4 changed the existing coordinator, presentation, providers, chess state and
stage infrastructure in place. It did not add opponents, ELO changes, persistent
player memory, narrative branching, new character art or chess rules.

## 1. Hardware and configuration

| Item | Value |
| --- | --- |
| CPU | 12th Gen Intel Core i9-12900K, 16 cores / 24 threads |
| GPU | NVIDIA GeForce RTX 4070 Ti, 12,282 MiB reported by `nvidia-smi`; driver 32.0.16.1088 |
| System RAM | 66,840,120 KiB visible (63.74 GiB) |
| OS | Windows 11 Home, 10.0.26300 |
| Game | Godot 4.7.2 stable mono, C# / .NET 8 |
| LLM | Qwen3.5-4B Q4_K_M, llama.cpp b12651, CUDA backend, `-c 8192 -ngl 99 --jinja --parallel 1 --no-webui --no-agent` |
| TTS | Chatterbox Turbo 0.1.7, CUDA, voice `sam`, 24 kHz mono PCM16 |
| Chess | Caissa 2.0, separate UCI process, fixed node budgets |

The LLM context increase from 4096 to 8192 was required by long-game observation.
The observation is now bounded to the last 40 plies and the last 16 UI events;
the authoritative full game remains in `GameSession`/PGN.

## 2. Benchmark method and sample limits

- Startups were measured from process launch to the logged anchor/stage milestones
  by the existing startup harness; 3 runs per mode.
- LLM dialogue benchmark: 25 cases × 3 runs = 75 requests, using the exported
  five-bot catalog, schema validation and quality checks. Raw report:
  `artifacts/experiments/phase4_baseline_dialogue.json`.
- TTS length benchmark: 2 requests each for short (2 words), medium (18 words)
  and long (39 words) text, voice `sam`; raw report:
  `artifacts/experiments/phase4_tts_lengths.json`. Audio was not auditioned.
- Scheduling and segmentation reports are listed with their sample counts in
  section 6. These are small samples, not confidence-bounded population estimates.
- Frame, CPU, RAM and GPU samples during the stress runs are 5-second samples in
  `artifacts/phase4_stress_resources.csv` and
  `artifacts/phase4_stress_optimized_resources.csv`.
- Dedicated GPU memory is reported. This Windows driver did not expose reliable
  per-process shared GPU memory, so no shared-memory claim is made.

## 3. Baseline (before Phase 4 changes)

| Metric | Baseline |
| --- | --- |
| Headless startup, 3 runs | 766 / 948 / 949 ms (project baseline) |
| LLM ready after cold external launch | 5,980 ms |
| TTS ready after cold model load | 21,937 ms |
| LLM warm dialogue, 75 requests | 75/75 schema-valid, 70/75 quality checks; median 0.333 s, p95 0.424 s |
| LLM generation rate | median 110.9 tokens/s; median prompt processing 138.39 tokens/s |
| Dialogue GPU memory | 7,133 MiB before benchmark, 7,141 MiB after (TTS was not resident) |
| Real voice path (direct question) | generation 2,527 ms, voice preparation 4,497 ms, first audio 7,030 ms, total 11,349 ms |
| Session-start supersession | pre-load line cancelled at 886 ms by a direct question |
| 185 s stress, 4096 context | 45 moves, 13 questions, 2 matches; p50 6.06 ms, p95 6.25 ms, p99 6.94 ms, max 150 ms |
| Stress memory/CPU | static 64.0–71.6 MB, managed 9.6–24.6 MB; CPU 3.1–57.6% (mean 13.0%), free RAM 34.84–37.90 GiB |
| Stress GPU | 8,124–8,127 MiB used; utilization 4–99% |
| Context failure | llama.cpp rejected requests at 4,251 / 4,815 / 5,031 tokens against 4,096; fallback lines followed |

The 185 s baseline run exposed a real reliability defect: the request included the
full move history and up to 64 UI events, so a long session eventually exceeded the
4,096-token window. That was not a cosmetic warning: it produced repeated
`llm-invalid` authored fallbacks.

## 4. Optimized measurements

| Metric | Optimized |
| --- | --- |
| Windowed startup to Zero anchor | 1,214.4 / 1,252.9 / 1,273.3 ms |
| Windowed startup to stage mirror | 1,267.0 / 1,306.5 / 1,327.4 ms |
| Headless startup to Zero anchor | 638.6 / 683.5 / 707.7 ms |
| Headless startup to stage mirror | 728.0 / 769.8 / 769.9 ms |
| 180 s stress after context fix | 57 moves, 18 questions, 1 match; p50 6.06 ms, p95 6.25 ms, p99 8.33 ms, max 150 ms |
| Optimized stress memory/CPU | static 63.1–71.9 MB, managed 7.2–23.6 MB; CPU 2.1–69.9% (mean 16.3%), free RAM 31.54–38.73 GiB |
| Optimized stress GPU | 8,020–8,268 MiB used; utilization 9–94% |
| Optimized queue | 0; no context rejection and no LLM fallback in the run |
| Real TTS cache probe | first synthesis 1,783 ms; cache hit 5 ms; 2 entries, 1 hit, 2 misses, 412,888 bytes |
| Exported real TTS line | voice preparation 5,082 ms, playback 7,308 ms, first audio 5,171 ms, total 12,831 ms |
| Exported prerecorded WAV | playback 1,401 ms; `audio_prepared=True`, `playback_completed=True` |

The optimized stress run is a short reliability soak, not a 60-minute run. The
reported improvement is primarily the removal of context rejection; p50 and p95
are effectively unchanged, while this run's p99 is 1.39 ms higher. That difference
is not presented as a frame-time improvement.

### TTS request lengths

Measured through `POST /speak` with voice `sam`; wall time includes HTTP and
server synthesis.

| Class | Words | Wall time (2 runs) | Audio duration (2 runs) |
| --- | ---: | --- | --- |
| short | 2 | 0.655 / 0.601 s | 1.14 / 1.54 s |
| medium | 18 | 2.213 / 1.976 s | 7.06 / 5.98 s |
| long | 39 | 4.483 / 5.052 s | 13.18 / 15.34 s |

Audio durations vary independently of wall time because Chatterbox generation is
not deterministic; these are playback payload durations, not target lengths. The
response-length targets added in Phase 4 are word targets, not hard audio caps.

## 5. Runtime architecture changes

- `RuntimeReadiness` + `RuntimeTelemetry`: one registry for `Offline`, `Starting`,
  `Loading`, `WarmingUp`, `Ready`, `Busy`, `Degraded`, `Failed`, `Stopping`;
  frame/memory summaries enabled by `CAISSA_PERF_SAMPLE=1`.
- Every interaction now records `QueueDelayMs`, `TimeToFirstAudioMs` and `TotalMs`
  alongside generation, voice-preparation and playback time.
- `CharacterVoiceCache`: bounded in-memory LRU + byte cap (default 24 entries /
  24 MB), keyed by normalized text, character, voice, provider, model and voice
  configuration. Direct questions and assistance requests are not cacheable.
- Response word targets by trigger; startup SessionStart uses the authored line
  while the model warms, so a warm-up request cannot surface after a direct
  question superseded it.
- `CharacterResponseValidator` rejects unsupported result/losing-streak, check,
  evaluation/mate, tactical, illegal-move, contradictory last-move and material
  claims before playback; the authored fallback is used at the provider boundary.
- LLM context raised to 8192 and observation bounded to 40 plies / 16 UI events.
- `PrerecordedVoiceProvider` now loads the imported PCM `AudioStreamWav` when an
  exported PCK has no loose WAV; this fixed a real export-only fixture failure.
- The stage gained a generated warm radial wash behind Zero. The approved black
  silhouette was nearly invisible against the near-black wall; the wash changes no
  character art, pose, camera or room geometry.
- Existing coordinator, presentation, animation host, providers, stage viewport,
  chess referee and UCI analysis were reused; no duplicate systems were added.

## 6. Scheduling and voice strategy

Raw reports: `artifacts/experiments/phase4_scheduling.json` and
`artifacts/experiments/phase4_segmented_tts.json`.

Scheduling, 3 runs of an 18-word request:

| Run | Sequential LLM → TTS | Concurrent | GPU used | GPU utilization |
| --- | --- | --- | --- | --- |
| 1 | 4.599 s (LLM 0.192, TTS 4.407) | 4.197 s | 7,870 MiB | 34% |
| 2 | 4.839 s (LLM 0.286, TTS 4.553) | 4.601 s | 7,870 MiB | 32% |
| 3 | 4.537 s (LLM 0.184, TTS 4.353) | 4.689 s | 7,870 MiB | 36% |

Both models remain resident. LLM and TTS coexist at roughly 7,870–8,268 MiB
(7.7–8.1 GiB) used; the dialogue benchmark recorded 7,133 MiB before its first
request, and after the LLM was stopped the TTS service alone held 4,547 MiB.
Concurrent overlap saved only about 0.24–0.40 s in two of three runs, was slower in
the third, and slowed the LLM; it does not reduce resident memory and makes the
single authoritative speech lifecycle harder to reason about.
**Selected default: persistent model residency and sequential LLM → TTS within one
dialogue.** Concurrent inference is left as an optional experiment, not a default.

Segmented TTS, 2 runs:

| Run | Full preparation | First segment prep | Segmented total prep | Full audio | Segmented audio total |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 4.382 s | 1.351 s | 4.585 s | 5.78 s | 6.12 s |
| 2 | 4.632 s | 1.392 s | 5.227 s | 6.46 s | 6.64 s |

Segmentation reduces time to first segment, but total preparation and total audio
length are slightly worse, and no audio quality, vocal consistency, prosody or
audible-gap audition was performed. **It is not the default.** The coordinator
still owns one speaking lifecycle; the experiment was not allowed to create a
second playback authority.

## 7. Startup and service reliability

- The playable table and Zero's projection initialize independently of model
  readiness. The authored SessionStart line is available while models warm.
- Both services are marked `WarmingUp` before their probes complete, then
  independently move to `Ready` or `Degraded`. A direct request can supersede the
  startup line.
- Service processes are owned by the application: llama.cpp is the bundled child
  in a kill-on-close job object; the TTS service is external and is not terminated
  by the game. The exported-game verifier proves owned child stop and closed port.
- Degraded capture: `CAISSA_UI_REVIEW=degraded` with dead loopback URLs rendered
  `llm: degraded · voice: degraded`, kept the authored fallback, and did not block
  the board. See `artifacts/phase4_ui/degraded_startup.png`.
- Restart recovery: the final exported CPU verifier with `--restart-smoke` killed
  the first owned child, observed its PID and port gone, started a distinct
  replacement, received a model-authored line, and stopped it cleanly. Receipt:
  `old_pid=25168 new_pid=25156 backend=cpu ordered=True replacement_dialogue=True`.

## 8. Chess evidence integrity

Adversarial coverage is exercised by `InteractionSmoke` and the validator. The
smoke run covers misleading questions, illegal moves, fabricated tactical
opportunities, insufficient assessment evidence, stale board revisions,
interruption, cancellation, provider failure and a full Fool's-mate match.

| Risk | Result |
| --- | --- |
| Illegal move claimed as legal | Rejected by validator; deterministic facts keep legal SAN/UCI authoritative |
| Fabricated check, mate, engine score or tactic | Rejected unless the matching verified fact exists; fallback line used |
| Unsupported current-game result or losing-streak | Rejected when the evidence is absent |
| Contradictory last move or material count | Rejected; referee material/SAN wins |
| Stale revision applied to a newer board | Revision-sensitive transaction cancelled before playback |
| Hint move chosen by the LLM | Prevented: hints force the deterministic Stockfish/referee path |
| Supported but misleading framing | Remains possible; the validator checks facts, not rhetoric |
| Omitted older moves | Remains possible by design; the model receives the last 40 plies and current FEN, not every historical move |
| General advice not grounded in a tactic | Allowed; the prompt asks for coaching, not a fabricated concrete claim |

Observed example: the model said “You've lost eleven straight” during a fresh
board position. That is supported by the training ledger and therefore not a
chess-state lie, but it can read as a current-game claim. It is documented as a
framing limitation rather than hidden by weakening the validator.

## 9. Rendered-window review

Captures are in `artifacts/phase4_ui/`; logs are
`artifacts/phase4_ui_review_final4.log`, `artifacts/phase4_ui_review_1024.log` and
`artifacts/phase4_ui_degraded2.log`.

Reviewed at 1280×820 and 1024×656 (window content after title bar):

- `01_startup.png` — startup, authored greeting, readable board and status.
- `02_piece_selection.png` — e2 selected, legal-target highlighting.
- `03_gameplay.png` — accepted e4, opponent reply, conversation log.
- `04_freeform_input.png` — free-form text present in the real LineEdit.
- `05_dialogue_playback.png` — processing state, talking pose, disabled Ask.
- `06_answer_complete.png` — completed answer, restored Ask, readable transcript.
- `07_assistance.png` — deterministic Stockfish hint.
- `08_match_completion.png` — resignation result 0–1, counted training game,
  no false current-result model claim.
- `09_new_game.png` — New game reset with fresh board.
- `10_opponent_muted.png` — opponent picker changed to The Drill Sergeant, voice
  toggle off.
- `degraded_startup.png` — both services degraded, board remains playable.

Targeted visual correction: the stage silhouette was almost indistinguishable from
the wall. A generated warm radial wash now sits behind Zero; the head, shoulders
and foot placement are legible without changing the approved character art. No
other layout redesign was made. The 1024×656 review shows the panel still fits and
the left column does not overlap; the right transcript scrolls rather than clips.
Pose changes between idle and talking are visible across captures. There is no
lip sync or skeletal animation in this layer.

Control exercise in the final debug harness: piece selection, a real move, the
rendered Ask button, Hint/Evaluate/LastMove/Performance, Resign, New game,
opponent selection and the voice toggle. These were driven programmatically through
the real handlers; physical keyboard focus traversal, mouse hit-testing and
interactive resize dragging were not independently exercised. That is a limitation,
not a claim of manual UI testing.

Release-mode control exclusion: UI review, stress, auto-ask and voice-cache probe
paths are guarded by `OS.IsDebugBuild()` and environment flags. The release export
does not include a visible review overlay.

## 10. Sustained and reliability testing

The available sustained run is 180 s. It exercised repeated direct questions,
rapid gameplay input, cancelled/superseded speech, stale revisions, match restart,
provider fallback and application shutdown. It is too short to establish a
60-minute memory or queue trend.

- Optimized 180 s: 57 moves, 18 questions, 1 match, queue 0, no context rejection,
  no fallback; p99 8.33 ms and max 150 ms.
- 60 s diagnostic after the fix: 12 moves, 3 questions, 1 match, no fallback.
- Across 5-second samples, free RAM ranged 31.54–38.73 GiB and managed memory
  stayed between 7.2 and 23.6 MB after warm-up; there is no upward trend in this
  window, but this does not prove a 60-minute ceiling.
- The earlier 185 s run showed 45 moves, 13 questions and 2 matches but repeatedly
  hit the 4,096-token limit. That defect is fixed by 8192 context plus bounded
  observation, and the later 180 s run contains no such rejection.

## 11. Windows development export

Commands used:

```bash
GODOT="C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64_console.exe"
"$GODOT" --headless --path game/godot --export-release "Windows Desktop" \
  build/windows-phase4/CaissaGame.exe
python scripts/package_windows_export.py --build-dir build/windows-phase4 --hardlink-model
python scripts/verify_windows_export.py --build-dir build/windows-phase4 --backend cpu --skip-model-hash
python scripts/verify_windows_export.py --build-dir build/windows-phase4 --backend gpu --skip-model-hash
python scripts/verify_windows_export.py --build-dir build/windows-phase4 --backend cpu --restart-smoke --skip-model-hash
```

Results:

- Export succeeded; `CaissaGame.exe` is 184 MB with embedded PCK/.NET.
- Packaged layout is 4.5 GiB locally with a hardlinked 3,032,091,584-byte GGUF;
  a portable copy adds the model bytes.
- CPU export smoke: **PASS** — config 5 bots, Caissa UCI ok, pinned model size,
  attribution authors ok, owned CPU LLM child, model-authored dialogue, child
  stopped, port closed.
- GPU export smoke: **PASS** — same checks with the bundled CUDA runtime.
- Restart smoke: **PASS** — old child and port gone before a distinct replacement
  produced a model line and was stopped.
- Poses: 11 registered poses and the stage projection were present in the exported
  run; the pose manifest is included in the PCK.
- Prerecorded WAV: exported run completed `play_ms=1401`,
  `audio_prepared=True`, `playback_completed=True`. The first export attempt
  exposed a real bug (loose `FileAccess` path missing in the PCK); the provider now
  falls back to the imported PCM resource and the import is PCM, not compressed.
- Real TTS in the export: `voice_ms=5082`, `play_ms=7308`, `first_audio_ms=5171`,
  `total_ms=12831`, `phase=Completed`, `cancel=none`. This proves the exported
  executable reached the external Chatterbox service and completed playback; it
  does not prove audible quality or that a human heard it.
- Clean shutdown: the verifier observed owned child gone and loopback port closed.
  The development export still requires separately installed TTS, Python rating
  runtime and optional Stockfish; it is not a self-contained distributable.

Remaining packaging requirements:

- Decide whether to vendor Chatterbox 0.1.7, its Python 3.11 environment, CUDA
  wheels, weights and `sam` reference, or document TTS as an external prerequisite.
- Bundle a Python rating runtime or port Glicko-2 to C#, and vendor the rating
  ledger if shipped.
- Ship Stockfish only as a separate GPLv3 executable with source/notice
  obligations; Caissa remains the default engine.
- Recheck the exact asset/voice licences and hashes before any release.
- Run a clean-cache launch on the target machine and a 60-minute soak.

## 12. Verification summary

| Check | Result |
| --- | --- |
| `dotnet build game/godot/CaissaGame.csproj --nologo` | 0 warnings, 0 errors |
| `InteractionSmoke` | PASS: policy/cooldown/interrupt/validation/transactions/questions/failure/cancellation/stale-revision/full-match/stage-mirror/prerecorded |
| `dotnet test tests/Caissa.Core.Tests` | 124 passed, 0 failed |
| `pytest tests -q` | 202 collected, exit 0 |
| Windows export CPU/GPU smoke | PASS |
| Windows export restart smoke | PASS |
| UI captures inspected | 10 full + degraded at 1280×820; 10 at 1024×656 |
| 60-minute soak | **Not run** (180 s instead) |
| Human audio/prosody audition | **Not performed** |
| Physical mouse/keyboard/resize interaction | **Not independently performed** |
| Commit/push/deploy/publish | **Not performed** |

Artifacts: `artifacts/experiments/phase4_*.json`, `artifacts/phase4_ui/`,
`artifacts/phase4_smoke_final2.log`, `artifacts/phase4_dotnet_test2.log`,
`artifacts/phase4_pytest.log`, `artifacts/phase4_stress_optimized2.log`,
`artifacts/phase4_export_verify_{cpu,gpu}_final.log`,
`artifacts/phase4_export_verify_restart.log`, `artifacts/phase4_export_voice_final.log`
and `artifacts/phase4_export_wav_final.log`.

## 13. Known limitations and unresolved blockers

1. The 60-minute sustained run was not feasible in this session. The 180 s result
   is a short soak and must not be presented as a 60-minute stability proof.
2. Shared GPU memory is not exposed by `nvidia-smi` on this Windows driver; only
   dedicated memory is reported. TTS and LLM coexist in roughly 8.0–8.3 GiB, but
   the split is inferred from start/stop deltas, not per-process accounting.
3. Chatterbox and its weights, Python rating runtime, Stockfish and licensed voice
   references are not bundled in the 4.5 GiB development export. The build is not
   a self-contained distributable.
4. Segmented TTS was not auditioned for quality, vocal consistency, prosody or
   audible gaps. Its first-segment latency improved, but total preparation and
   audio length were slightly worse; it remains non-default.
5. The model can make supported-but-misleading framing statements (for example, a
   training-ledger losing streak in a fresh game). Facts are validated; rhetoric is
   not proven. Older than 40 plies are intentionally omitted from the observation.
6. UI controls were exercised programmatically, not by a human with a physical
   keyboard and mouse. Window-resize behavior was sampled at two content sizes, not
   dragged continuously. Audio playback completion was measured, not auditioned.
7. The small benchmarks (3 runs, 2 runs per TTS length, 180 s soak) do not establish
   confidence intervals or a population-level performance claim.
8. Debug-only code remains guarded by `OS.IsDebugBuild()`/environment flags; release
   verification covered launch, services, poses, WAV/TTS path and shutdown, not every
   debug path.

## 14. Recommended next implementation phase

1. Packaging: decide TTS distribution and rating runtime; vendor exact licences,
   hashes and notices; make the export self-contained or explicitly external.
2. Run a 60-minute soak with periodic questions, matches, interruptions and
   service restart, recording the same telemetry and memory/GPU samples.
3. Human audio review of Chatterbox and segmented playback: consistency, prosody,
   gaps and cancellation; adopt segmentation only if it wins on experience.
4. Add physical input/focus/resize acceptance and optionally a deterministic
   keyboard-driven UI review harness.
5. Strengthen evidence with stable fact IDs and explicit “current game” versus
   “training ledger” labels so supported performance framing cannot be mistaken for
   the current result.
6. Only after those are measured, consider streaming or concurrent scheduling;
   neither is justified by the current small-sample evidence.

No Phase 4 work was committed, pushed, deployed or published.
