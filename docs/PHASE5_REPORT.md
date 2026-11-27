# Phase 5 — deterministic chess intelligence and player assessment

Status: **implemented for the verified, supported subset; automated checks
passing; no manual playtest, commit, push, deployment or publication was
performed.** Phase 4.5 dialogue, authored audio, evidence scoping and interaction
ownership are preserved. Voice candidates remain unapproved.

The implementation reuses the existing referee, referee facts, Stockfish
analysis cache, scoped evidence ledger, authored-reaction registry and
`CharacterInteractionCoordinator`. It adds no chess engine, evidence system,
ledger or dialogue coordinator.

## 1. Architectural audit and implementation report

### Existing surfaces reused

| Surface | Existing responsibility | Phase 5 use |
| --- | --- | --- |
| `src/Caissa.Core/Chess/GameSession.cs` | sole legality/FEN/PGN/material/check authority | FEN, legal UCI moves, accepted move, side to move |
| `src/Caissa.Core/Engines/UciEngine.cs` | bounded Stockfish/UCI process | unchanged; one existing analysis path is reused |
| `src/Caissa.Core/Zero/ZeroStockfishAssessment.cs` | UCI → player-perspective score, mate kept separate | unchanged; now records FEN and completion status at the adapter |
| `src/Caissa.Core/Zero/ObservationSnapshot.cs` | immutable, versioned model observation | optional `verified_observations` and `player_assessment` blocks |
| `src/Caissa.Core/Zero/ZeroEvidence.cs` | scoped, session/revision-gated facts | observations and assessment become current-session/current-position evidence |
| `src/Caissa.Core/Zero/AuthoredReactions.cs` | fact-key-gated authored reactions | existing selection/cooldowns remain the activation boundary |
| `game/godot/src/GameRoot.Authored.cs` | evidence and authored playback | observation facts, assessment fact, move-quality hallucination gate |
| `game/godot/src/Interaction/CharacterInteractionCoordinator.cs` | one interaction/audio authority | unchanged; reactions and answers still use it |
| `src/Caissa.Core/Zero/ZeroChatClient.cs` | prompt and claim firewall | prompt now explains observation confidence and assistance boundaries |

### New focused files

| File | Responsibility |
| --- | --- |
| `src/Caissa.Core/Zero/ZeroObservations.cs` | deterministic FEN geometry detector and observation contract |
| `src/Caissa.Core/Zero/ZeroAssessment.cs` | opportunity aggregation, skill summaries and in-memory per-session ledger |
| `src/Caissa.Core/Zero/ZeroMoveQuality.cs` | configurable threshold classifier over two compatible analyses |
| `src/Caissa.Core/Zero/ZeroTeachingPolicy.cs` | assistance levels, disclosure boundaries and intervention cooldowns |
| `src/Caissa.Core/Zero/ZeroTeachingDisclosure.cs` | explicit six-level contracts, model-input filtering and authored guidance |
| `src/Caissa.Core/Zero/ZeroTacticalVerification.cs` | geometry, legality and bounded SEE evidence records |
| `src/Caissa.Core/Zero/ZeroAssistanceJournal.cs` | per-profile disclosure exposure and decision scope |
| `src/Caissa.Core/Zero/ZeroConceptCatalog.cs` | versioned en passant beats and deterministic rubric |
| `src/Caissa.Core/Zero/ZeroConceptLedger.cs` | introduction/recall facts, retention and profile persistence |
| `src/Caissa.Core/Zero/ZeroLessonSession.cs` | bounded lesson transitions, branching and resume |
| `game/godot/src/GameRoot.Observations.cs` | adapter from `GameSession`/Stockfish cache to observations |
| `tests/Caissa.Core.Tests/ZeroObservationTests.cs` | positive and negative detector/assessment fixtures |
| `tests/Caissa.Core.Tests/ZeroMoveQualityTests.cs` | threshold, mate, stale, interrupted and alternative tests |
| `tests/fixtures/zero/phase5_positions.json` | curated legal fixture catalog |

The detector uses its own small FEN parser and pseudo-legal attack maps because
`GameSession` deliberately exposes only the referee operations. It never
replaces referee legality: legal captures and checks that require legality come
from `GameSession.LegalUciMoves`, and `GameSession` remains the only board
authority. No move generation is duplicated for game decisions.

### Runtime flow

1. On an accepted player move, the game captures the prior FEN and the last
   fresh analysis for that exact ply.
2. `ZeroObservationEngine.Observe` produces current geometry observations. It
   records material, development, central control, king safety/castling,
   attacked/defended pieces, legal captures, pawn structure, knight-fork geometry,
   absolute-pin geometry, discovered-line geometry and immediate legal threats.
3. If a before/after analysis pair is available for the same engine and adjacent
   board versions, `ZeroMoveQualityClassifier` produces one bounded move-quality
   observation. Missing, stale, interrupted or mixed mate/cp evidence produces an
   `insufficient` observation, never a fabricated quality.
4. Observations are retained by `ZeroAssessmentTracker` for the current match
   only. The tracker deduplicates by underlying opportunity key and keeps
   assisted and independent outcomes separate.
5. `BuildDialogueEvidence` adds current observation facts and one aggregate
   assessment fact. `ObservationSnapshot` carries the current observations and
   assessment. `BuildPerformanceSummary` uses the same aggregate for the existing
   Progress answer.
6. Existing authored reaction selection receives only facts produced by this
   path. It is not weakened to increase dialogue variety.

## 2. Verified observation catalog

| Kind | Method | Status | Skill category | Notes / limitation |
| --- | --- | --- | --- | --- |
| `material_balance` | FEN material count | verified | advantage preservation | P=1, N/B=3, R=5, Q=9; kings excluded |
| `material_change` | material difference vs previous FEN | verified | advantage preservation | emitted only when a previous FEN is supplied |
| `piece_development` | home-square occupancy | verified | opening fundamentals | counts knights/bishops off home squares |
| `central_control` | player attacks + occupancy on d4/e4/d5/e5 | verified | positional/opening | geometry only |
| `king_safety` | king attack map + castling home geometry | verified | king safety | no pawn-shield or long-term safety score |
| `castling` | king/rook home-square geometry | verified | king safety | a manually placed king on g1/c1 is a limitation |
| `attacked_pieces` | opponent pseudo-legal attack map | verified geometry | threat awareness/defence | attacked is not hanging |
| `defended_pieces` | player pseudo-legal defence map | verified geometry | defensive decision-making | count only |
| `capturable_pieces` | referee legal UCI moves filtered to captures | verified | tactics/threat awareness | legal capture is not proof it is favorable |
| `open_files` | no pawns on file | verified geometry | positional | no rook activity claim |
| `semi_open_files` | no own pawn, enemy pawn present | verified geometry | positional | no outpost/activity claim |
| `isolated_pawns` | no friendly pawn on adjacent files | verified geometry | positional | no weakness score |
| `passed_pawns` | no enemy pawn ahead on same/adjacent files | verified geometry | endgame/conversion | no promotion or win claim |
| `knight_fork_geometry` | knight attacks ≥2 valuable enemy pieces | geometric | tactical recognition | **not** a successful fork or winning tactic |
| `absolute_pin_geometry` | king–blocker–slider ray | geometric | tactics/defence | relative pins unsupported; no tactical outcome |
| `discovered_attack_geometry` | vacated from-square on a slider line | geometric | tactical recognition | no capture/pin/effectiveness claim |
| `immediate_threat` | opponent legal captures while opponent to move | verified | threat awareness/defence | legal capture, not favorable outcome |
| `move_quality` | adjacent compatible Stockfish snapshots | verified or insufficient | advantage preservation | bounded estimate; not a tactical-opportunity claim |

### Explicitly unsupported classifications

These are deliberately absent rather than guessed:

- whether a geometric fork, pin or discovered line is tactically winning;
- whether an attacked piece is hanging or a sacrifice is sound;
- relative pins;
- a full king pawn-shield/attack-race score;
- positional understanding, coordination, conversion, endgame technique,
  calculation quality and adaptability as scored skills;
- deliberate sacrifice, creativity, courage, resilience, intelligence or
  intention from a move;
- cross-game recurring-mistake persistence (the tracker is current-match only);
- long-term relationship or narrative memory.

## 3. Observation and assessment schema

### `ZeroObservation`

Serialized inside `ObservationSnapshot.verified_observations`:

```json
{
  "observation_id": "obs_knight_fork_12_e5",
  "kind": "knight_fork_geometry",
  "session_id": "game-20261126-120000-abc123",
  "board_revision": 12,
  "ply": 12,
  "move_uci": "e5f7",
  "move_san": "Nxf7",
  "actor": "player",
  "side": "white",
  "supporting_facts": ["position_legal_move_count"],
  "detection_method": "knight attack rays from the current FEN",
  "analysis": null,
  "status": "geometric",
  "skill_categories": ["tactical_recognition"],
  "eligible_reaction_keys": [],
  "summary": "Knight on e5 geometrically attacks two or more valuable pieces...",
  "limitations": ["Geometry only: this is not proof of a successful tactical fork..."],
  "underlying_key": "knight_fork_e5_...",
  "assisted": false,
  "assistance_level": "none",
  "ply": 12
}
```

| Field | Meaning |
| --- | --- |
| `observation_id` | stable within the session/revision; used as evidence id |
| `kind` | enumerated detector category |
| `session_id`, `board_revision`, `ply` | scope; current observations must match the snapshot |
| `move_uci`, `move_san` | relevant accepted move, when applicable |
| `actor`, `side` | player/opponent/position and chess colour |
| `supporting_facts` | referee/evidence ids that support the statement |
| `detection_method` | reproducible rule, not an engine opinion |
| `analysis` | optional engine/depth/nodes/confidence/version/status/FEN provenance |
| `status` | `verified`, `geometric`, `insufficient` or `unsupported` |
| `skill_categories` | possible dimensions; no score is implied |
| `eligible_reaction_keys` | authored fact keys that may be selected |
| `summary`, `limitations` | inspectable statement and uncertainty |
| `underlying_key` | duplicate-suppression identity for an opportunity |
| `opportunity_outcome` | optional successful/alternative/missed/ambiguous/insufficient |
| `assisted` | the decision had disclosed assistance |
| `assistance_level` | highest disclosed level at the decision: none, guiding question, directional hint, tactical explanation, recommended move or full solution |
| `mistake_category` | optional move-quality category used for recurring-mistake counts |

`ObservationSnapshot.Validate` rejects a child observation whose session differs
from `game_id`, whose revision is newer than the snapshot, or whose required
collections are null. `ObservationSnapshot.HasEvidence` now recognises observation
ids and their supporting facts, so a model cannot cite a decorative id.

### `ZeroAssessmentSummary`

Serialized as `ObservationSnapshot.player_assessment`:

- `skills`: per-dimension opportunity/success/alternative/missed/unsuccessful/
  ambiguous/insufficient/assisted counts and observation ids;
- `observed_strengths`, `observed_weaknesses`: dimension names only, never
  personality traits;
- `recurring_mistake_categories`: verified move-quality error categories in this
  match;
- `examples`: up to three verified current-match examples;
- `recommended_training_focus`;
- `opportunity_count`, `assisted_opportunities`, `independent_opportunities`;
- `strategic_observations`: optional bounded patterns (`pattern`, `summary`,
  supporting observation ids and limitations), never psychological traits;
- `limitations` and `sufficient_evidence`.

An empty ledger reports `insufficient_evidence`, not zero skill. Historical
observations are retained in the in-memory tracker for recalculation; only
current observations and the aggregate are put in the current snapshot.

## 4. Authored reaction eligibility matrix

The existing registry still requires the named fact key, current revision,
cooldowns, repeat policy and prohibited conditions. Phase 5 does not bypass any
of those gates.

| Reaction | Fact key | Prerequisite now | Status | Reason / test |
| --- | --- | --- | --- | --- |
| `excellent_move` | `move_quality.excellent` | compatible adjacent Stockfish snapshots; cp loss ≤10 or mate improvement | eligible, not auto-fired | good moves stay silent to avoid per-move chatter; quality test |
| `good_move` | `move_quality.good` | compatible snapshots; cp loss ≤40 | eligible, not auto-fired | same interruption policy |
| `unusual_move` | `move_quality.unusual` | novelty classification | **dormant** | no reliable novelty classifier |
| `inaccuracy` | `move_quality.inaccuracy` | compatible snapshots; cp loss 41–100 | active | auto-selected for verified inaccuracies; negative fixtures ensure no analysis/no fact |
| `major_blunder` | `move_quality.blunder` | compatible snapshots; cp loss 301–600 | active | auto-selected; bounded estimate caveat retained |
| `repeated_mistake` | `mistake_pattern.repeated` | repeated verified tactical pattern | **dormant** | assessment counts categories, but no per-position repeated-pattern fact |
| `particularly_poor_move` | `move_quality.particularly_poor` | compatible snapshots; cp loss >600 | active | auto-selected; line is explicitly framed as an experiment |
| `evaluation_request` | `request.evaluation` | explicit request | **dormant** | existing scripted answer path is not an authored reaction request |
| `hint_request` | `request.hint` | explicit request | **dormant** | same; hint disclosure stays scripted |
| `unexpected_question` | `question.unexpected` | classified out-of-context question | **dormant** | no deterministic question classifier |
| `challenge` | `question.challenge` | player challenges reasoning | **dormant** | no deterministic challenge fact |
| `correction` | `question.correction` | verified correction | **dormant** | no verified correction flow |
| `insufficient_analysis` | `analysis.insufficient` | no fresh/usable evidence | eligible, not auto-fired | emitted for unclear quality; normal insufficient-answer path remains |
| `player_hesitates` | `player.hesitation` | tracked threshold | **dormant** | inactivity policy exists, but no fact is emitted |
| `player_improves` | `training.improvement` | verified cross-game improvement | **dormant** | no cross-game assessment persistence in this phase |
| `player_catches_trap` | `tactic.trap_avoided` | verified threat neutralisation | **dormant** | no tactical effectiveness detector |
| `player_sets_trap` | `tactic.trap_set` | verified created threat | **dormant** | no tactical effectiveness detector |
| `new_game` | `session.new_game` | new session actually starts | active | existing Phase 4.5 wiring |
| `processing_failure` | `service.processing_failure` | accepted request fails/times out | **dormant** | no verified event key wired in this phase |
| `player_returns` | `session.player_returns` | real absence/resume | **dormant** | no absence fact |

No candidate voice asset was approved, overwritten or moved. Reactions that do
not have a reliably produced fact remain dormant even if a suitable clip exists.

## 5. Skill assessment methodology and limitations

### Opportunity rule

A skill is assessed only when an observation carries an
`opportunity_outcome`. Geometry-only observations carry none. Move quality is the
only Phase 5 detector that currently creates an opportunity, because it is the
only one where the player's decision can be compared with a bounded reference.
It supports **advantage preservation**, not tactical recognition: a general move
comparison does not prove that a tactical opportunity existed.

The same `underlying_key` and dimension are counted once. A later revision of the
same position therefore cannot inflate the count. A player is not penalised when
there was no opportunity; an empty or all-insufficient ledger reports
`sufficient_evidence = false`.

### Move-quality thresholds

`ZeroMoveQualityThresholds` defaults (centipawns of player-perspective loss):

| Label | Default upper bound |
| --- | --- |
| excellent | ≤10 |
| good | ≤40 |
| inaccuracy | ≤100 |
| mistake | ≤300 |
| blunder | ≤600 |
| particularly poor | >600 |

Thresholds are configurable. They are heuristics, not a universal
centipawn-to-skill conversion. The classifier requires:

- the same engine name;
- both searches `completed`;
- adjacent board versions (`after = before + 1`);
- depth ≥8 and non-zero nodes;
- both scores from the player perspective;
- no conversion between mate and centipawn scores.

A move matching the engine's first choice is not automatically excellent; the
score change also has to fit the thresholds. A good non-best move is reported as
`successful_alternative`. Inaccuracy, mistake and blunder observations are
`unsuccessful`; unclear evidence is `insufficient`. The observation keeps the
engine/depth/nodes/version provenance and the explicit limitation that bounded
search is evidence, not proof.

### Initial dimensions

| Dimension | Evidence in this phase | Status |
| --- | --- | --- |
| opening fundamentals | development/central geometry | observed; **not scored** without an opportunity |
| tactical recognition | geometric fork/pin/discovered + legal captures | geometry and legal captures are observed, but no verified tactical opportunity outcome exists; **insufficient evidence** |
| immediate threat awareness | attacked/capturable/threat geometry | observed; not scored as a decision |
| king safety | castling/check geometry | observed; not scored as a decision |
| defensive decision-making | attacked/defended/threat geometry | observed; not scored as a decision |
| advantage preservation | material change + move quality | move quality supplies bounded outcomes |
| positional understanding | files/center/pawns | observed; insufficient evidence for a score |
| piece coordination | unsupported | insufficient evidence |
| advantage conversion | passed pawns only, no conversion detector | insufficient evidence |
| endgame technique | passed pawns only | insufficient evidence |
| calculation quality | no calculation trace | insufficient evidence |
| adaptability | no cross-game comparison | insufficient evidence |

The aggregate is separate from Glicko-2. It cannot feed rating calculations.
Assisted outcomes are counted separately and are never independent proof of
recognition.

### Bounded strategic behaviour observations

The assessment also exposes three descriptive patterns when their evidence is
present:

| Pattern | Evidence rule | Wording boundary |
| --- | --- | --- |
| `recovery_after_error` | an unsuccessful classified decision followed by a successful/alternative classified decision within two board revisions | describes outcomes, not resilience or intent |
| `effective_alternative` | at least one successful alternative to the engine's first choice | the engine's first choice is not the only reasonable move |
| `assistance_mix` | at least one assisted and one independent classified decision | assisted work is not independent proof |

Advantage maintenance, continued engagement in losing positions, changes after
instruction and repeated mistakes across games are not claimed because the
current in-memory ledger does not carry a sufficiently reliable supporting fact.
They remain Phase 6 candidates rather than inferred traits.

### Teaching policy and disclosure enforcement

`ZeroAssistanceLevel` orders the six levels from observation only through full
solution. `ZeroTeachingPolicy` answers which facts each level may disclose and
owns a per-session cooldown/repetition guard. The game captures the **highest** level disclosed at the start of the current
player move, before later commentary can reset the disclosure context. The
existing scripted hint remains the only path that may name the engine's first
choice; it records `RecommendedMove`. Evaluate and Last Move disclose tactical geometry at
`TacticalExplanation`. Free-form questions receive no restricted move.

`ZeroTeachingDisclosure` expands the six levels into explicit allowed and denied
information categories. `ZeroChatClient.ModelObservation` filters the structured
snapshot before serialization and before evidence ids are exposed; the game also
filters observation/evidence facts with the same contract. `CharacterResponseValidator`
receives the active level and rejects move, tactic, square and evaluation
disclosures below their permitted level, including an unrecommended move at
`RecommendedMove`; the existing legal-move, tactic, material and evaluation
checks still apply. This is backend enforcement, not a prompt instruction. See
`docs/PHASE5_1_TEACHING_LEVELS.md` for the level matrix and the remaining
Phase 5.1 scope.

## 6. Curated fixtures and regression tests

`tests/fixtures/zero/phase5_positions.json` contains the legal positive and
negative fixture catalog:

- genuine geometric knight fork and the ineffective-fork case;
- attacked piece with no supplied legal capture;
- absolute pin geometry;
- opponent legal capture/immediate threat;
- discovered-line geometry with before/after FEN;
- material/pawn structure;
- empty assessment.

`tests/Caissa.Core.Tests/ZeroObservationTests.cs` exercises the catalog rules and
explicitly asserts false positives as well as true positives. `ZeroFixtureTests`
loads this JSON catalog and checks every listed positive/negative expectation.
`ZeroMoveQualityTests` covers opposite perspective normalization, mate/cp
separation, stale and interrupted analysis, best versus acceptable alternative,
and missing analysis. Existing Phase 4.5 tests remain unchanged and passing.

## 7. Performance comparison against Phase 4.5

Phase 4.5 had no observation engine. Phase 5 adds:

- one in-memory FEN parse and pseudo-legal attack-map pass per accepted move;
- one move-quality comparison only when the already-cached before/after
  Stockfish analyses are available;
- **no new Stockfish request**, no second engine, and no new process;
- no additional interaction transaction; observations are built synchronously
  before the existing dialogue request.

Measured on this workstation with the focused
`Observation_engine_measurement` benchmark (2,000 observations of the opening
position): **394.940 ms total, 0.197 ms per observation**, with about **6.99 MB**
managed allocation growth over the loop. The run is a bounded local microbenchmark,
not a claim about every machine. No speedup is claimed because Phase 4.5 had no
equivalent work. The move-quality path adds no engine request; it only compares
analyses the existing cache already has. Interaction latency was not instrumented
separately, so no end-to-end voice/LLM latency claim is made.

## 8. Remaining unsupported classifications and blockers

| Remaining item | Reason / blocker |
| --- | --- |
| tactical effectiveness of fork/pin/discovered line | needs legal reply search or a verified engine judgement; geometry alone is insufficient |
| hanging/sacrifice soundness | needs favorable legal capture and engine evidence |
| relative pins | not implemented; absolute rays only |
| immediate-threat favorability | legal capture only, not a winning-capture classifier |
| king pawn shield/attack race | not implemented |
| cross-game repeated mistakes | no persistent assessment ledger in this phase |
| advantage maintenance / losing-position engagement / post-instruction change | no reliable in-memory fact and no cross-game comparison |
| scored positional/endgame/calculation/adaptability skills | no reliable detectors/opportunities |
| authored request/hesitation/return/service reactions | corresponding verified event keys are not wired |
| voice approval | human audition remains outstanding; candidates unchanged |
| manual playtest | not performed; only automated build/tests/verifier |
| resource impact on low-end hardware | not measured on a low-end target |

No blocker prevents the implemented supported subset from running.

## 9. Recommendations for Phase 6

1. Add a gated **tactical effectiveness** layer only after defining a legal-reply
   or engine-evidence contract; keep geometry observations as its inputs rather
   than overwriting them.
2. Add multi-candidate Stockfish (`MultiPV`) only if the comparable-budget policy
   and UI cost are measured; do not mix results from different search budgets.
3. Add persistent, explicitly scoped per-match assessment storage if recurring
   mistake evidence across games is wanted; do not turn it into narrative/relationship memory.
4. Add an in-match observation review screen only if the existing Progress answer
   proves insufficient; show insufficient-evidence dimensions explicitly.
5. Wire request/hesitation/return facts only when the actual event is verified and
   tested; keep their authored reactions dormant until then.
6. Re-run the human audition and approval workflow before any public build; no
   candidate is approved by this phase.

## Verification record

Checks run after the implementation:

```text
dotnet build game/godot/CaissaGame.sln
  Build succeeded. 0 Warning(s), 0 Error(s)

dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj
  Passed: 209, Failed: 0

./.venv/Scripts/python.exe -m pytest tests -q
  exit 0 (221 tests, all passing)

./.venv/Scripts/python.exe scripts/verify_zero_intro.py
  overall: PASS (completion 11/11, skip 1/11, interrupt then resume 11/11)

Godot --headless --path game/godot res://scenes/dev/InteractionSmoke.tscn
  PASS policy/cooldown/interrupt/validation/transactions/questions/failure/
  cancellation/stale-revision/full-match/stage-mirror/authored-content/
  lesson-path/prerecorded

dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj \
  --filter FullyQualifiedName~Observation_engine_measurement
  phase5-observation-benchmark iterations=2000 elapsed_ms=394.940
  managed_delta_bytes=6992944 observations_last=4
```

No commit, push, deployment or publication was performed. The manual playtest,
end-to-end runtime inspection, low-end hardware measurement and voice audition
remain outstanding. The automated checks above are compile/unit/regression
checks; they do not prove that a human saw the new observation text in the game.
