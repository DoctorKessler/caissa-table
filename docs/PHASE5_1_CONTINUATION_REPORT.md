# Phase 5.1 continuation report

Status: **functionally complete for Phase 5.1; presentation acceptance pending
human review.** All fourteen functional live steps were exercised in the real
windowed scene, including both feedback restarts and an interrupted
introduction. A release export was tested for debug isolation, and build, unit,
smoke, Python and authored-introduction suites pass. Visual pose, audio and
lip-sync inspection was not performed because voice ran as `silent`; the human
checklist is at the end. Phase 5.2 has not started.

## Implemented

### Tactical evidence

`src/Caissa.Core/Zero/ZeroTacticalVerification.cs`
`src/Caissa.Core/Zero/ZeroTacticalEvidence.cs`

- Fork geometry and referee-legal target checks.
- Pin geometry plus a complete check of every legal move the referee allows the
  pinned piece. A pin is `LegalThreat` only when the attacker is on the line and
  no legal move leaves it; the record never claims all opposing replies are
  illegal.
- Capture verification against the referee legal-move list.
- Bounded SEE approximation with a fixed depth, explicit limitations and no
  claim that a local exchange proves tactical correctness.
- Every fork, pin and capture records `ZeroReplyCoverage`: legal reply count,
  enumerated count, the 32-reply budget, whether enumeration was exhaustive, and
  how many replies recaptured or left a forked target capturable. A truncated
  enumeration is labelled `defensive-replies-truncated`.
- Fork reply coverage is scoped to the first legal capture: the summary names it,
  the limitation `reply-coverage-first-legal-capture-only` is added when more
  legal captures exist, and a supporting fact records the scope. Other legal
  captures are never described as searched.
- `ZeroTacticalEngineConfirmation` binds a Stockfish result to its request id,
  game generation, exact FEN, best move, depth, nodes and full search settings
  (`ZeroEngineSearchSettings`). UCI `lowerbound`/`upperbound` scores are retained
  as bounds and are never treated as exact; mate stays mate and is not converted
  to centipawns.
- A confirmation attaches to a verification only when the FEN matches, so a
  completion from a superseded search cannot land on the current board.
- `ZeroStockfishAssessment.Build` omits a bounded score from the model-facing
  evaluation rather than presenting a bound as an exact number.
- Material evidence and mate evidence are separate. No aggregate "verified win"
  property remains; fixed-node Stockfish scores alone never satisfy either
  stronger claim.

Not implemented: x-ray, en passant and promotion inside SEE. SEE remains an
approximation and the fork coverage budget is a fixed 32 replies.

### Assistance journal

`src/Caissa.Core/Zero/ZeroAssistanceJournal.cs`

- Per-profile, file-backed and idempotent by `event_id`.
- Lifecycle includes requested, validated, offered, delivered, exposed, rejected,
  cancelled and deferred.
- Exposure is scoped by game, position and optional decision id; a greeting or a
  different decision's hint cannot contaminate a later decision.
- Crash/duplicate callbacks cannot create a second event or rewrite the first
  exposure timestamp.
- `GameRoot` records exposure when content becomes available to the player and
  uses the journal when marking the next player move as assisted.

### Concept knowledge

`src/Caissa.Core/Zero/ZeroConceptCatalog.cs`
`src/Caissa.Core/Zero/ZeroConceptLedger.cs`

- Versioned `rule.en_passant` entry with introduction, quiz, correction,
  confirmation, assisted confirmation, clarification, application and
  assisted-practice beats.
- Deterministic rubric with aliases and explicit contradictions; no exact-string
  grading and no model-owned mastery.
- Per-profile atomic JSON ledger with concept revisions, introduction provenance,
  attempts, independent recall, reinforcement and next-eligible game counters.
- Assisted, early, skipped, ambiguous and technical attempts never award
  independent recall; a later failure preserves prior success while marking
  reinforcement.
- Duplicate attempt and introduction events are idempotent; profile separation is
  enforced.

### Lesson controller and live wiring

`src/Caissa.Core/Zero/ZeroLessonSession.cs`
`game/godot/src/GameRoot.Lessons.cs`

- The controller is now the sole owner of live lesson state in `GameRoot`; the
  old `_lessonAwaitingAnswer`/`_lessonClarifications` flags are gone.
- Authored intro → quiz → confirmation/correction transitions are controller
  transitions. `LessonAwaitingAnswer` is derived from the controller node, so the
  chat input gate cannot disagree with lesson state.
- `ZeroLessonFlow.ApplyAnswer` is the one shared grade-to-transition path used by
  the live UI and the headless acceptance harness.
- Clarification attempts are capped at two; branch depth is capped at three with
  a return stack. Return and resume entries preserve both the node and the parent
  question id.
- A lesson in flight is suspended when its session ends and resumes only after
  the concept revision and board position are revalidated. A failed revalidation
  closes it; durable introduction evidence can reconstruct a fresh complete state
  without awarding anything.
- The controller state keeps the pending question, attempt id, branch depth,
  clarification count and independent-credit decision.
- Authored lesson requests keep their full text (`MaxSpeechCharacters = 600`) so
  the validator cannot truncate a teaching line.

### En passant integration

- `MoveOutcome.IsEnPassant` is derived from the authoritative pre-move en passant
  target, the diagonal capture and the referee's accepted move.
- A verified en passant move queues one authored introduction after the opponent's
  reply. The ledger marks `Introduced` only after the authored interaction
  completes; a scheduled or cancelled interaction does not.
- An introduction cancelled by `stale-board-revision` is re-queued, so the
  channel-free retry delivers it at the new revision instead of dropping it.
  Verified in a windowed run with the two-move debug list
  `CAISSA_ZERO_AUTO_MOVE=e5d6,g1f3`: the introduction started at revision 2, was
  cancelled at revision 3, logged `authored-lesson: re-queued`, and completed at
  revision 4. The replay logged `authored-lesson: replayed` with the original
  event id, not a second `introduced` line.
- `CAISSA_ZERO_START_FEN` (player takes the side to move) and
  `CAISSA_ZERO_REPLAY_EN_PASSANT=1` are debug-only hooks for replaying the live
  lesson; the ledger write stays idempotent and keeps original provenance.
- Due reviews are offered as authored quizzes at a session boundary. Free-text
  answers are graded by the deterministic rubric; the model is not asked to decide
  the result.
- Wrong independent answers play the authored correction and schedule
  reinforcement. Correct assisted answers use the assisted-practice confirmation
  and never award independent recall. Partial answers use the authored
  clarification beat, capped at two.

### Evidence classification

`ZeroTacticalVerification` reports four independent claims instead of one:

| Property | Meaning | Requires |
| --- | --- | --- |
| `HasLegalTacticalOpportunity` | a referee-legal tactic exists | `Claim == LegalThreat` |
| `HasVerifiedMaterialGain` | the bounded exchange is favorable and every legal reply fitted the budget | `FavorableExchange`, `LocalNetPawns > 0`, exhaustive `ZeroReplyCoverage` |
| `HasEngineSupport` | an exact engine search confirmed this candidate | matching FEN and `BestMove`, `ConfirmsBestMove` |
| `ReportsForcedMate` | the exact search reports mate for the side playing the candidate | `ScoreKind == Mate`, `MateIn > 0` |

- A material-winning tactic no longer requires checkmate: `HasVerifiedMaterialGain`
  stands alone, and `ReportsForcedMate` is the strictly stronger, separate claim.
- A negative mate score never satisfies `ReportsForcedMate`.
- **Consumer audit:** `IsVerifiedWin` had no production consumer (only tests and
  documentation referenced it), so it was removed rather than kept as a general
  success signal. Commentary and assessment never select on material+mate; a
  material tactic can qualify through `HasVerifiedMaterialGain`, and engine
  support never implies material gain.
- `WithEngine` refuses a confirmation whose `BestMove` is not the verification's
  `CandidateMove`, whose FEN differs, whose game generation is not expected, or
  whose search settings do not match the expected `ZeroEngineSearchSettings`.
  The request id is checked at ingestion and can also be supplied to `WithEngine`.
- Settings provenance is a value comparison (`Matches`/`Mismatches`), not a stored
  label: nodes, MultiPV, hash, threads and settings id must all match. A mismatch
  test asserts the confirmation is rejected.
- Exact engine scores retain the limitation
  `engine-score-is-not-a-game-theoretic-proof`; a bounded score is never exact.
- Tactical limitations (`reply-budget-*`, truncated enumeration, first-capture
  scope, bounded SEE, material-not-proven) are merged into
  `ZeroObservation.Limitations`, so structured consumers carry the coverage scope
  rather than only the prose summary.

### Rubric audit

| Input | Result | Test |
| --- | --- | --- |
| Complete natural-language paraphrase | Correct | `Grader_accepts_a_natural_language_correct_answer` |
| Answers the asked question but omits legality | Correct; `legal_capture` is optional-missing | `Grader_scores_the_criteria_the_quiz_actually_asks_for` |
| Negated criteria | Incorrect, contradictions recorded | `Grader_treats_negated_criteria_as_contradictions` |
| Irrelevant, prompt injection, fake-system text | Ambiguous, nothing satisfied | `Grader_keeps_irrelevant_and_injected_answers_ambiguous` |
| Verbatim authored correction | Correct | `Grader_accepts_a_verbatim_authored_correction_as_complete` |
| Partial answer | Partial, clarification scheduled; exercise after the cap | `Grader_returns_partial_for_a_missing_criterion`, `Lesson_flow_defers_to_exercise_after_two_partial_answers` |

- `legal_capture` is `Required: false` because the authored quiz asks *when* the
  capture exists and *how long* it lasts. It still counts when present.
- Negation is handled by explicit per-criterion contradiction phrases, not a
  general natural-language parser. A copied authored correction is factually
  complete, so it grades Correct; the ledger cannot distinguish copying from
  knowledge, and the grader itself never grants mastery.
- Unknown or ambiguous answers continue through the authored clarification beat
  and `ContinueClarification`; they never become Correct or Incorrect.

### Educational debug surface

`game/godot/src/GameRoot.EducationDebug.cs` (debug builds only)

- Panel actions: load the en passant fixture, replay the authored introduction,
  move the disposable profile to the review boundary, offer the due quiz, show
  criteria and the last grade, suspend/resume the lesson, and switch or reset the
  disposable profile.
- The fixture is `ZeroConceptDefinition.FixtureFen`, validated by
  `En_passant_fixture_is_legal_and_exposes_the_trigger`.
- The disposable profile is a separate `ZeroConceptLedger` and
  `ZeroAssistanceJournal` under `data/zero/debug/`. Mutating actions refuse to
  run unless it is active, so production mastery, counters and introduction
  provenance are untouched.
- Start-up hooks for automated runs: `CAISSA_ZERO_DEBUG_PROFILE=1` selects the
  disposable profile and `CAISSA_ZERO_DEBUG_ELIGIBLE=1` moves its completed-game
  counter to the review boundary. Both and the panel are ignored in release
  builds.

### Active lesson checkpoints

`ZeroLessonCheckpointStore` writes one versioned (`caissa/zero-lesson-checkpoint/v1`)
file per profile through a temporary file and atomic replace. It stores only the
minimum state needed to restore an unfinished interaction: profile, concept id
and revision, rubric version, lesson and session ids, question id and authored
quiz-beat id with a question hash, current node, clarification count, return
stack, assistance contamination/events, pending feedback beat, pending attempt
id, active exercise id, board FEN, game number, suspension reason, delivered
beat receipts and timestamp. The ledger remains the only fact and mastery owner;
the checkpoint references committed attempt ids rather than duplicating them.

On restart `ZeroLessonResumePlanner` validates profile, concept, catalog revision,
rubric version, question hash, pending-attempt commit and the introduction's
position dependency. It then resumes only at an authored boundary: re-deliver the
quiz, replay a whole feedback or clarification beat, replay the exercise prompt,
or re-queue the introduction. Audio is never resumed from a timestamp.
Impossible restorations abandon and clear the checkpoint without touching the
ledger.

| Scenario | Status | Evidence |
| --- | --- | --- |
| Pending question restart | **Passed (live)** | `artifacts/acc-restart-quiz-after.log`: `ReplayQuiz`, question id preserved, attempts 7 → 7 |
| Correction restart | **Passed (live)** | `artifacts/acc-restart-feedback-after.log`: `ReplayFeedback`, node ReinforcementScheduled, attempts 8 → 8 |
| Confirmation restart | **Passed (live)** | `artifacts/acc-restart-confirm-after.log`: node Complete, attempts 9 → 9, one recall timestamp |
| Interrupted introduction | **Passed (live)** | `artifacts/acc-intro-hold2.log` + `acc-intro-restore.log`: ledger `unseen` before restart; introduced once only after replayed delivery |
| Foreign profile / changed revision / changed question / moved position | Passed (unit) | `Checkpoint_resume_rejects_foreign_profile_changed_revision_and_position`, `Checkpoint_round_trip_is_versioned_and_validates_question_identity` |
| Corrupt or foreign-schema checkpoint | Passed (unit) | `Checkpoint_rejects_a_malformed_or_foreign_schema` |
| Branch to a related topic and return | Passed (unit) | `Lesson_controller_caps_branching_and_resumes_only_revalidated_state`, `Return_and_resume_restore_the_parent_question` |
| New-game cancellation | Passed (headless smoke + live abandon) | `new session cancels the active transaction`; explicit New Game clears the checkpoint |
| Duplicate completion callbacks | Passed by design + restart checks | event/attempt ids are idempotent; no duplicate attempt or recall across all four restarts |

### Answer provenance and the unexplained attempts

Every new `ZeroConceptAttempt` records: profile id, session id, lesson instance
id, concept id/revision, rubric version, question id, unique attempt id, input
origin (`production_player`, `debug_player`, `automated_acceptance`; `replay` is
rejected), submitted answer, assistance flag and events, evidence kind, rubric
criteria/contradictions, resulting lesson node, and timestamps. The ledger
rejects an attempt with a foreign profile, missing identity, empty answer, a
replay origin, a stale revision, or a duplicate attempt id. `SubmitLessonAnswerAsync`
further rejects a submission when the controller is not awaiting an answer, the
authored question beat is absent, or the catalog revision changed, and logs
`authored-lesson: answer-rejected reason=…`. Text arriving while a quiz is active
is not enough: it must match the live question/session and carry a current origin.

**Previous attempts.** The archived ledger (`artifacts/acc-debug-ledger-before.json`)
contains three attempts with no origin field because the old schema had none:

| Attempt | Time (UTC) | Question | Result |
| --- | --- | --- | --- |
| `lesson-attempt-game-20261126-221330-98657d-3` | 22:14:05 | `quiz:…:0:2` | ambiguous |
| `lesson-attempt-game-20261126-221948-6ac587-3` | 22:20:20 | `quiz:…:0:2` | partial |
| `lesson-attempt-game-20261126-221948-6ac587-4` | 22:20:33 | `quiz:…:0:2` | ambiguous |

No automated answer hook existed in those runs (`CAISSA_ZERO_AUTOPILOT` was not
read), the two attempts 13 seconds apart match a person typing after a partial
clarification, and the log shows an unrelated manual `a4` move. The origin
**cannot be proven** from the old records: the submitted text was not logged and
no origin field existed. The most likely cause is interactive input in the
visible window, not a stray harness. The new origin field, rejection logging and
checkpoint pending-attempt id make a recurrence attributable.

### Structured exercises

- `ZeroExerciseDefinition` / `ZeroExerciseSubmission` / `ZeroExerciseEvaluation`
  support single-choice recognition and referee-validated legal-move application.
- The en passant move exercise uses the validated fixture and expected `e5d6`;
  the choice exercise asks when the opportunity exists. Both have authored success
  and correction beats. Invalid or illegal submissions are rejected without an
  attempt; a legal wrong move is an Incorrect attempt.
- Grading applies the move to a throwaway `GameSession`. It never changes the
  active match, its history or ratings.
- Evidence kinds are distinct: `verbal_recall`, `recognition`, `application`.
  Only unassisted, uncontaminated `verbal_recall` can set `recall_demonstrated`;
  a correct exercise is application evidence and cannot grant delayed recall.
  Correct answers after clarification, correction or a branch are contaminated
  and award no independent credit.
- When verbal clarification reaches its cap, the controller moves to `Deferred`
  with `clarification-limit`; the live path offers the authored application
  exercise. The exercise can complete, skip/cancel, or be abandoned by a new game.

Live evidence: `acc-full3.log` shows clarification-limit → exercise offered →
`e5d6` → correct application → Complete. Single-choice, skip and cancellation
are unit-tested and exposed on the debug panel, but were not played live.

### Semantic extraction boundary

Not implemented for closure. The deterministic grader plus structured exercises
provide a complete functional loop. If added later, the model may only propose
evidence referencing verbatim player-answer spans; the authoritative grader must
validate it, contradictions and assistance still block credit, and invalid or
unavailable output falls back to clarification or a structured exercise. The
model must never own mastery or become a second state machine.

### End-to-end acceptance (live game)

Run on the disposable profile with the real windowed scene and the actual chat
input path (`CAISSA_ZERO_AUTOPILOT=full`). See `artifacts/acc-full3.log`.

| Step | Status | Evidence |
| --- | --- | --- |
| 1. En passant capture | **Passed** | `zero auto-move: committed exd6` |
| 2. Authored introduction | **Passed** | `authored-lesson: introduced`; debug ledger only |
| 3. Eligible retention quiz | **Passed** | authored quiz, `pose=talking_2 cue=warm/coach` |
| 4. Incorrect answer | **Passed** | `result=Incorrect status=NeedsReinforcement` |
| 5. Authored correction | **Passed** | correction beat delivered |
| 6. Assisted correct, no recall | **Passed** | `assisted=True … independent=False` |
| 7. Independent correct with recall | **Passed** | `assisted=False status=RecallDemonstrated independent=True` |
| 8. Failed retention check | **Passed** | `Incorrect … reinforcement_count=1` |
| 9. Reinforcement scheduling | **Passed** | node `ReinforcementScheduled`, next review boundary set |
| 10. Ambiguous → structured exercise | **Passed** | two ambiguous answers → `clarification-limit` → exercise offered |
| 11. Successful structured exercise | **Passed** | `exercise … outcome=Correct … node=Complete` |
| 12. Restart during pending question | **Passed** | quiz replayed, attempts unchanged |
| 13. Restart during correction/confirmation | **Passed** | both beats replayed, attempts unchanged, no double recall |
| 14. Resume without duplicate mutations | **Passed** | attempt counts 7/8/9 unchanged across restarts; intro introduced once |

Voice was forced to `silent`. Text, pose ids and cue names in logs were
inspected; audio playback, lip-sync and the rendered window were **not**
inspected.

## Reaction audit

`docs/PHASE5_1_REACTION_AUDIT.md` documents all 20 existing reactions. Four are
active only from verified move-quality/session paths; sixteen remain dormant with
reasons. No new reactions were enabled.

## Verification

- `dotnet build game/godot/CaissaGame.sln` — **0 warnings, 0 errors**.
- `dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj` — **231 passed,
  0 failed**.
- Headless `InteractionSmoke` — **PASS**, including `lesson-path`: authored en
  passant introduction, wrong answer + correction, assisted correct answer with
  practice confirmation, and independent correct answer awarding recall, all
  through the real coordinator and ledger.
- `./.venv/Scripts/python.exe -m pytest tests -q` — **exit 0** (all tests passed).
- `./.venv/Scripts/python.exe scripts/verify_zero_intro.py --no-build` —
  **overall PASS** (completion 11/11, skip 1/11, interrupt → resume 11/11).
- `git diff --check` — exit 0.
- Full live acceptance on the disposable profile (`acc-full3.log`): all 14 steps,
  including independent recall, failed retention, clarification-limit exercise,
  and the three feedback/question restarts plus interrupted introduction.
- Production ledger `updated_at_utc` remained `2026-11-26T21:16:00.9119093+00:00`
  throughout the debug-profile live runs.

### Release isolation

Exported with the checked-in `Windows Desktop` preset to
`build/release-check/CaissaGame.exe`, then run headless with every debug hook set
(`acc-release4.log`):

| Check | Result |
| --- | --- |
| Debug panel | `education-debug: panel unavailable in this build`; never constructed |
| Debug profile override | Ineffective; `profile=local-player`, not `debug-profile` |
| Eligibility override | Ineffective; no completed-game advance |
| Start FEN / auto-move / replay hooks | Ineffective; no rejection, move or replay log |
| Autopilot and feedback holds | Ineffective; no `acceptance-*` output |
| Disposable debug data | None in the export or PCK |
| Normal education | `zero education: concepts=1 attempts=0 …`; catalog validated |

The panel was not visually clicked in the release window; its construction path
is guarded and logged as unavailable, and all hooks were exercised against the
exported binary. A human should still confirm the release HUD once.

## Requirement traceability

| Directive area | Functional status | Verification | Remaining limitation | Human acceptance? |
| --- | --- | --- | --- | --- |
| 1. Tactical evidence consumers | Complete | `IsVerifiedWin` audit found zero production consumers and it was removed; material claim stands alone; settings match test; stale FEN/generation guards | No commentary consumer exists yet, so material commentary itself is not exercised | No |
| 2. Attempt provenance | Complete | New fields + rejection tests; live attempts show profile/session/lesson/question/origin/answer/transition | Historical attempt origin cannot be established | No |
| 3. Checkpoint persistence | Complete | Versioned atomic checkpoint; four real restarts; unit validation tests | Exercise feedback is not checkpointed | No |
| 4. Structured exercises | Complete | Referee move exercise, choice exercise, deterministic grading, evidence kinds, clarification-limit offer | Choice/skip/cancel not played live | No |
| 5. Semantic extraction boundary | Intentionally not implemented | Deterministic loop is complete; boundary documented | Model-proposed evidence is unavailable | No |
| 6. Live educational acceptance | Functional 14/14 | `acc-full3.log` and four restart logs | Pose/voice/lip-sync not inspected | **Yes** |
| 7. Release isolation | Complete | Export + headless probe with every debug hook set | Panel not visually clicked in release window | **Yes, once** |
| 8. Regression and report | Complete | build 0/0, 231 tests, smoke PASS, pytest exit 0, intro verifier PASS, diff check 0 | — | No |

## Presentation acceptance (human)

These are not architectural gaps; they require eyes and ears:

1. Start the debug fixture, trigger the introduction, and confirm Zero's pose,
   expression, lip-sync and voice match the authored line.
2. Answer the quiz incorrectly and confirm the correction pose/voice; answer
   correctly (assisted and independent) and compare the two confirmations.
3. Reach clarification-limit, complete the move exercise, and confirm the
   authored exercise prompt/success line and the chat input affordance.
4. Restart during a pending quiz, correction and confirmation; confirm the
   replayed line is visually/audibly complete and not truncated.
5. Open the release build and confirm no education debug panel or debug controls
   are visible anywhere.

## Explicitly not complete

- Visual pose, audio and lip-sync inspection (voice ran as `silent`).
- Single-choice exercise, skip and cancel played live; they are unit-tested and
  available on the debug panel.
- Exercise feedback is not checkpointed; only quiz, introduction and
  correction/confirmation feedback restore across a restart.
- LLM semantic extraction with verbatim span validation (intentionally out of
  Phase 5.1 closure).
- A live branch-question UI: the controller supports branching, but no scene
  surface offers a related question.
- An engine-confirmed winning proof: engine confirmation and settings validation
  are wired, but Phase 5.1 does not construct a win claim from it.
- The release lesson was not played interactively; only its education backend and
  debug isolation were verified.

No commit, push, deployment or publication was performed.
