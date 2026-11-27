# Phase 4.5 — authored first meeting and scoped evidence

Status: **implementation complete; automated checks passing; human audition and
clean-target packaging remain unverified.** No commit, push, deployment or
publication was performed.

Phase 4.5 keeps the validated Phase 4 architecture: one
`CharacterInteractionCoordinator` owns scheduling and the single
`AudioStreamPlayer`, presentation stays behind `IInteractionPresentation`, chess
facts come from `GameSession`, and live inference stays behind
`ZeroChatClient`. The new authored layer runs through that same coordinator
rather than opening a second audio or dialogue path.

## What changed

### Authored sequences

| Surface | Change |
| --- | --- |
| `lore/zero/opening.json` | Authoring source; unchanged 11 beats, 254 words, semantic cues. |
| `game/godot/assets/zero/opening.json` | Generated runtime copy with stable `pose_id`, clip id and pause per beat. |
| `scripts/sync_zero_runtime_data.py` | Deterministic lore → runtime sync; `--check` is used by tests. Every beat text is copied verbatim. |
| `src/Caissa.Core/Zero/AuthoredDialogue.cs` | `AuthoredSequence`, `AuthoredBeat` and the deterministic `AuthoredSequenceSession` runner. |
| `game/godot/src/Interaction/AuthoredContent.cs` | Runtime loader, `AuthoredDialogueProvider`, authored clip preference and source selector. |
| `game/godot/src/GameRoot.Authored.cs` | Production sequence runner, skip, resume, reaction wiring and evidence construction. |
| `InteractionContracts.cs` | `DialogueTrigger.AuthoredSequence` (priority 85), `AuthoredReaction` (55) and `DialogueProviderPreference.Authored`. |

The intro is eleven separately spoken requests, not one concatenated file. The
engine owns the authored pause after each beat. A player question interrupts the
current beat; after the answer, the runner resumes the cut-off beat and the
remaining beats. A skip stops the current beat and the remainder. Starting a new
game cancels the sequence and invalidates its callbacks.

Resolved poses are the approved mapping already documented in `voice-pack.md`:
`eureka, talking_2, talking_5, talking_1, talking_1, talking_5, arms_folded,
hands_clasped, neutral_1, talking_2, talking_2`. No pose was added and
`thinking` is not used for a speaking beat.

Authored beats keep their full approved text. The chat sanitiser's 280-character
limit is now a request field (`MaxSpeechCharacters`); only authored requests raise
it to 600. Model and scripted replies keep the 280-character default. Two beats
(intro-03 and intro-04) needed this so they are not silently truncated.

### Reactions and deterministic sources

- `game/godot/assets/zero/reactions.json` is generated from `reactions.json`
  with pose id, priority, cooldown, weight, repeat policy, max-per-session,
  prohibited conditions and current-revision requirement.
- `AuthoredReactionRegistry` requires the reaction's fact key for every
  activation, including session/service events. It enforces prohibited
  conditions, the current board revision, cooldowns and once-per-session limits.
- Selection is deterministic: priority descending, weight descending, stable
  reaction id ascending. No model participates.
- `DialogueSourceSelector` fixes the order: authored narrative, scripted
  instruction, verified authored reaction, scripted facts, live model, silence.
  Hints always stay scripted; unsolicited commentary with no verified fact is
  silence.
- The new-game reaction is wired. Other reactions remain dormant until the
  backend supplies their named fact; no tactical classification was invented to
  make dialogue eligible.

### Evidence scopes

`CharacterDialogueFacts` now carries `IReadOnlyList<ZeroEvidenceFact>`.
`ZeroEvidenceFact` has a stable fact id, scope, statement, provenance, and (for
current facts only) session and board revision. `ZeroEvidence.Validate` rejects a
current fact without session/revision and rejects a historical or lore fact that
carries a board revision, so an old fact cannot masquerade as current.

| Scope | Source | Current? |
| --- | --- | --- |
| `current_position` | `GameSession` ply, material, check, phase, legal-move count, fresh Stockfish | yes |
| `current_match` | `GameSession.Result`, only after the game is over | yes |
| `current_session` | narrative training focus | yes |
| `training_history` | completed-game ledger and rating snapshot | no (no revision) |
| `character_identity` | canon identity | no |
| `relationship_knowledge` | authored relationship rules | no |
| `narrative_knowledge` | audible lore ledger only | no |

`ZeroChatClient.RequestJson` groups evidence by scope, includes the scope rule
and each fact's provenance/session/revision, and the system prompt now says that
training history is earlier games. The performance fact was reworded from
"You have …" to "In earlier completed games …". Locked lore is still filtered
before serialization.

### Narrative filter

The initial prompt still receives only `AudibleFacts` whose `PlayerMayHear` flag
is true. `ZeroEvidence.FromAudibleLore` repeats that filter, so a locked fact is
absent from both `audible_lore` and the evidence ledger. No progression state was
added to the model prompt; the existing disclosure task and phase gates are the
only narrative authority.

### Fresh-eyes simplification

After the acceptance runs, the Phase 4.5 surface was reduced to what is read:

- `AuthoredSequenceSession` exposes only `TotalBeats`, `CompletedBeats`,
  `IsResumable` and `Skip`/`Cancel`/`RunAsync`; unused sequence accessors and the
  redundant `IsPlaying` flag are gone. An unexpected pause failure now ends the
  run as `Failed` instead of escaping as an exception.
- `AuthoredReactionRegistry` has one delivery record per reaction instead of two
  parallel dictionaries, validates through the constructor once, and keeps its
  query type private. Runtime reaction data no longer carries the unused `gate`
  or `interruptible` fields; the authoring source still keeps the gate prose.
- The runtime intro copy keeps only playback fields; `performance` and
  `replay_note` remain in the authoring source for the voice actor.
- Authored clip choice is resolved by one `ResolveClip` call used for both
  logging and playback, so those two answers cannot diverge. The context records
  carry only the sequence id, clip directory and beat/reaction.
- Evidence now rejects a session id or board revision on a historical fact, uses
  the shared snake_case check, and no longer has an unused rating-summary
  parameter.

## Voice workflow

`scripts/generate_zero_voice_pack.py` reads the authored sources, calls the local
Chatterbox service once per clip, and writes:

- `game/godot/assets/voice/zero_intro/candidates/<clip_id>.wav`
- `game/godot/assets/voice/zero_reactions/candidates/<clip_id>.wav`
- `game/godot/assets/voice/zero_scripted/candidates/<clip_id>.wav`
- `lore/zero/voice-manifest.json` with asset id, kind, source id, clip id,
  source text, SHA-256 of the text, provider/model/config, voice, path, duration,
  status and approval flag.

Approved clips live under a separate `approved/` directory. The generator never
overwrites an approved clip and never marks a candidate approved. The export
preset excludes all three `candidates/` trees, so candidates cannot ship by
accident.

The 40 candidates (11 intro, 20 reactions, 9 fixed scripted lines) were generated
on 2026-11-26 with `sam.wav`, Chatterbox Turbo, CUDA, `pcm16-24k-v1`. Nothing is
approved. The nine scripted-line candidates total 39.26 s and are matched by
exact normalized speech text, so a changed fallback line does not reuse a stale
recording. The measured intro candidate audio is
**91.62 s**; with the authored 6.55 s of pauses the sequence is about **98.2 s**,
above the 75–90 s target. The read is intelligible and complete, but a human
audition must decide whether to retake at a brisker pace; no pauses or words were
changed to force the target.

Audition in game:

```bash
# Candidates only; approved clips still take precedence when present.
CAISSA_ZERO_AUDITION=1 CAISSA_ZERO_INTRO=1 <godot> --path game/godot
```

`F9` replays the intro in a debug build; `F11` skips it (F10 remains the
interaction diagnostics toggle). Each beat logs its clip
id, `clip_status=approved|candidate|missing`, resolved pose and pause. The
scripted voice path logs `scripted-voice: clip=<id> status=candidate` when it
serves a fixed fallback. The manifest is the approval record, not the file's
presence in `candidates/`.

## Verification

| Check | Result |
| --- | --- |
| `dotnet build game/godot/CaissaGame.sln` | 0 warnings, 0 errors |
| `dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj` | 143 passed, 0 failed |
| `pytest tests` | 221 passed |
| `python scripts/sync_zero_runtime_data.py --check` | current |
| `InteractionSmoke` headless | PASS, including authored-content checks |
| `scripts/verify_zero_intro.py` headless | PASS: completion 11/11, skip 1/11, interruption 0/11 then resume 11/11 |
| Intro production run, candidate playback | 11/11 beats, outcome `Completed`, all poses resolved |
| Interrupt with a free-form question | `Interrupted`, then resumed to 11/11 `Completed` |
| Player skip | stopped at 1/11 with outcome `Skipped` |
| Post-simplification rerun | completion 11/11 with 11 candidate clips; skip 1/11; interrupt 0/11 then resume to 11/11 |
| Fixed scripted-line playback | direct question resolved `zero_scripted_direct_question` candidate; 8390 ms playback, `Completed` |
| 10-minute automated soak (real local LLM + Chatterbox) | 608.9 s, 120 moves, 31 questions, 5 matches; first run exposed the dotted-evidence-ID bug |
| Post-fix 3-minute soak | 180.0 s, 49 moves, 14 questions, 20 model-backed lines, 1 safe fallback, queue 0 |
| Post-topic-schema confirmation | 54.0 s, 18 moves, 7 questions, 7 model-backed lines, 0 fallbacks, 0 rejections |
| Windows release export | succeeded; `opening.json` present, candidate WAV names absent |

The production intro run used `CAISSA_ZERO_INTRO=1` because this workspace's
training ledger already had 13 completed games. A fresh ledger (0 games) plays
the intro without the override; `CAISSA_ZERO_INTRO=0` disables it. The force flag
is a development/acceptance path, not a second narrative rule.

## Soak

The 600-second automated session ran for **608.9 s**: 120 moves, 31 questions,
5 matches, queue depth 0 at exit, and 16 MB managed memory. It used the bundled
GPU llama.cpp and real Chatterbox; no human played.

That first run exposed a real evidence-ID bug: 19 lines were model-backed and 31
free-form lines fell back because the model cited dotted JSON keys or dotted
fact ids that the reply contract rejects. The evidence ids were changed to
snake_case, `evidence.available_ids` was added to the prompt, and the response
schema now enumerates those ids, so constrained decoding cannot select a dotted
field name. After the fix, a single live free-form probe produced a model-backed
line ("Start building your opening choices...").

The post-fix soak ran for **180.0 s**: 49 moves, 14 questions, 1 match,
11.3 MB managed memory, queue 0. It produced **20 model-backed lines and 1 safe
fallback**. The one rejection used valid evidence ids but a topic with a space
(`coaching middlegame`), so the response schema now enforces the same stable
topic pattern as the validator. A 54-second confirmation run produced 7/7
model-backed lines, 0 fallbacks and 0 rejections. These are short soaks, not a
60-minute human session.

## Packaging and licensing audit

- The export still contains the Godot runtime/PCK, C# assemblies and project
  assets; JSON and WAV are included by the preset. Candidate voice directories
  are now excluded. A release export to `build/phase45-export/CaissaGame.exe`
  succeeded; the embedded PCK contains `assets/zero/opening.json` and no
  `zero_intro_01_uncle_rad.wav` or `zero_react_new_game.wav` candidate name.
- `build/windows` still needs `config/game-bots.json`, `config/zero-poses.json`,
  `engines/caissa/caissa.exe`, `lore/zero/facts.json`, the pinned GGUF, and both
  llama.cpp runtime trees. `package_windows_export.py` copies these and records
  hashes in `COPY_MANIFEST.json`.
- Chatterbox is **not vendored**. It remains a separate Python 3.11 environment
  with `chatterbox-tts==0.1.7` and Hugging Face weights under `models/hf`.
  `SOURCE_LEDGER.md` records the MIT package, the pinned weight revision and the
  requirement to vendor and test the exact snapshot before shipping it.
- The rating path is still the Python CLI (`RatingClient` → `python -m rating.cli`
  → `data/rating.sqlite3`). A C# Glicko-2 port was investigated only: it would
  need the same scale/pool inputs, the same rounding and a parity test over the
  frozen match archive before replacing the Python authority. No port was made,
  so no parity claim is made.
- Stockfish remains an optional separate GPLv3 executable; llama.cpp is MIT;
  Gera.Chess and Godot are MIT. `docs/SOURCE_LEDGER.md` and
  `game/ATTRIBUTION.md` carry the notices.
- **Not self-contained and not clean-target tested.** A clean Windows machine
  would still need the external Chatterbox environment/weights for voice and
  Python for ratings. llama.cpp and the GGUF are bundled and supervised; the
  game degrades to authored/scripted text and no rating panel if the others are
  absent. No publishing was attempted.

## Human acceptance still required

`docs/PHASE4_5_PLAYTEST.md` is the step-by-step manual checklist for the intro,
skip/interrupt, audition, evidence regressions and captures. It is not a record
of completed human testing.

- Audition all 40 candidates (intro, reactions, fixed scripted lines), decide on
  retakes/pacing, and move only approved clips into `approved/`.
- Play the intro in a windowed build with real audio and confirm the pauses,
  interruptions and skip feel right.
- Physical mouse/keyboard/resize testing, two-account isolation and a true
  60-minute human session were not performed.
- Export and run on a clean target before any self-contained claim.

## Known limitations

- The measured candidate intro is about 98 s including pauses, not 75–90 s.
- The automated soak is not a substitute for a 60-minute human session; the
  longest run in this phase was 608.9 s and the post-fix runs were 180 s and
  54 s.
- Only the new-game reaction is wired to a live event. The other 19 authored
  reactions have complete gates but remain dormant until new verified fact kinds
  exist; this is deliberate, not a claim that every reaction can fire.
- The first 10-minute soak predates the evidence-ID fix: 19 model-backed lines
  and 31 safe fallbacks. The fallback never invented a chess claim and TTS still
  spoke, but that run's free-form rate was not acceptable. The post-fix probe,
  3-minute soak and 54-second confirmation are the relevant measurements for the
  current code.
- No commit, push, deploy or publication was made.
