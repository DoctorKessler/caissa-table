# Phase 5.2 report: adaptive curriculum

## November 27 lesson UI follow-up

Windowed functional acceptance passed in four separate 1280×820 Godot debug
windows with disposable profiles, scripted dialogue and silent voice. En passant
and castling completed the retention quiz and independent retry. Hanging pieces
and forks completed their application exercises without awarding verbal recall.
These four runs used the debug answer driver through the normal chat handler.

Native mouse input clicked **Dismiss lesson** in two different game sessions on
one disposable profile. Both events persisted. A third session logged
`recently-dismissed` for unsolicited tutoring. Typing “Teach me castling” into
the rendered chat box still selected and delivered that explicit lesson.

The first interruption test exposed two issues. The exercise prompt accompanied
the live match board, and closing the window during feedback left the attempt
in the ledger with no checkpoint. The player now sees a labelled practice board
with the actual grading fixture, and the generic instructions no longer give
away the en passant answer. After rebuilding, native input submitted a correct
move and a legal but incorrect move in separate windows. Closing each window
during feedback and reopening the same profile replayed the correct authored
beat from its checkpoint. The terminal state was retained and each attempt
appeared once. The feedback checkpoint cleared after delivery. The failed
attempt could subsequently qualify for a new recommendation with its own
checkpoint in the new game.

Evidence for this follow-up is under `artifacts/lesson-ui/`, run
`20261127-001635`. The concept logs end in `-v2.log`; the dismissal sequence
uses `-dismiss.log`, `-dismiss2.log` and `-dismiss3.log`; the interruption
sequence uses `-feedback-v2*.log` and `-feedback-wrong-v3*.log`. The production
concept ledger hash matched before and after. Human presentation and voice
quality review remain open.

## Original Phase 5.2 verification

Status: **Phase 5.2 functional closure passes; human presentation review remains
pending.** The four production concepts, deterministic selector, pacing, authored
lessons, detectors, exercises, practical-reinforcement producer, bounded
dismissal adaptation and strict-assessment gate are implemented. The final run
passes a clean build, **281 core tests**, 221 Python tests, headless interaction
smoke, the authored-introduction verifier, retained live Scenarios F, G, H and I,
and a fresh Windows release export/package/verify/probe. It also passes two
windowed unsolicited-lesson checks: the dismissal control logged Visible=False at
the real `Complete` and `Deferred` transitions, and neither disposable profile
contains a dismissal journal. The production educational ledger is unchanged,
disposable profile data is not in the release, and the release binary ignores
every debug hook. The remaining unverified area is a human visual, audio,
expression and lip-sync review, plus a literal human click on the new dismissal
button; the policy, terminal-state guard and persistence path behind that button
are covered by tests and the windowed observation. No commit, push, deployment
or publication was made.

## Files added or modified

Added:

- `src/Caissa.Core/Zero/ZeroCurriculum.cs`
- `src/Caissa.Core/Zero/ZeroConceptCatalog.Tactics.cs`
- `src/Caissa.Core/Zero/ZeroConceptObservations.cs`
- `src/Caissa.Core/Zero/ZeroPracticalReinforcement.cs`
- `src/Caissa.Core/Zero/ZeroReceptiveness.cs`
- `game/godot/src/GameRoot.Curriculum.cs`
- `tests/Caissa.Core.Tests/ZeroCurriculumTests.cs`
- `tests/Caissa.Core.Tests/Phase52VerificationTests.cs` (adaptive histories and
  all requested pacing checks)
- `tests/Caissa.Core.Tests/Phase52ModelFreeAcceptanceTests.cs` (all four
  concepts through the shared lesson, exercise and checkpoint paths)
- `tests/Caissa.Core.Tests/Phase52ClosureTests.cs` (practical evidence,
  dismissal persistence/recovery/profile isolation, explicit requests and the
  terminal-state dismissal-control regression)
- `artifacts/phase5_2/scenario-f-final3.log`,
  `strict-eval-last.log`, `strict-request-final.log`,
  `budget-explicit.log`, `castling-quiz-hold.log`,
  `castling-quiz-restart-answer.log`, `hanging-window-final.log`,
  `release-export-post-dismiss.log`, `release-package-post-dismiss.json`,
  `release-verify-post-dismiss.json`, `release-probe-post-dismiss.log`,
  `dismiss-control-complete-ui.log`, `dismiss-control-deferred-ui.log`,
  `dismiss-complete-profile.json`, `dismiss-deferred-profile.json`,
  `final-checks/dismiss-ui-build.log`,
  `final-checks/dismiss-closure-tests.log`,
  `final-checks/core-tests-ui.log`,
  `final-checks/pytest-ui.log`,
  `final-checks/interaction-smoke-ui.log`,
  `final-checks/zero-intro-post-dismiss.json`
- `docs/PHASE5_2_REPORT.md`, `docs/ZERO_CURRICULUM.md`,
  `docs/ZERO_EDUCATIONAL_CONTENT.md`, `docs/ZERO_CONCEPT_AUTHORING.md`
- `artifacts/phase5_2/*.log` (live, strict, windowed, smoke, intro and release
  evidence)
- `artifacts/phase5_2/debug-ledger-before-presentation.json` (preserved copy of
  the disposable debug ledger before the presentation reset)

Modified:

- `src/Caissa.Core/Zero/ZeroLessonSession.cs` (terminal-state dismissal guard)
- `game/godot/src/GameRoot.Lessons.cs` (immediate control refresh after answer and
  introduction transitions)
- `game/godot/src/GameRoot.EducationContinuation.cs` (immediate control refresh
  after exercise completion/deferral; debug-only wrong-answer acceptance switch)
- `src/Caissa.Core/Zero/ZeroConceptCatalog.cs` (definition metadata, validation)
- `src/Caissa.Core/Zero/ZeroConceptLedger.cs` (application context, observed
  gameplay evidence, Windows-safe atomic replace)
- `src/Caissa.Core/Zero/ZeroTacticalVerification.cs` (generic fork verification)
- `src/Caissa.Core/Chess/GameSession.cs` (`MoveOutcome.IsCastle`)
- `game/godot/src/GameRoot.cs` (load poses before validation, ensure four
  concepts, coaching control, explicit educational request routing)
- `game/godot/src/GameRoot.Lessons.cs`, `GameRoot.Interaction.cs`,
  `GameRoot.Observations.cs`, `GameRoot.EducationContinuation.cs`,
  `GameRoot.EducationDebug.cs` (generic lesson/pacing/debug/autopilot paths;
  debug strict-assessment context, Hint suppression, the `STRICT_HINT` and
  `STRICT_ASK` probes, seeded practical/quiz acceptance, a debug profile-directory
  override and the production practical/dismissal/revalidation paths)
- `game/godot/src/GameRoot.Curriculum.cs` (production practical-reinforcement
  producer, dismissal journal/UI action, queued-delivery revalidation, debug-only
  dismissal-control visibility trace)
- `game/godot/src/GameRoot.cs` (dismissal control, education control refresh)
- `src/Caissa.Core/Zero/ZeroCurriculum.cs` (explicit requests bypass the
  dismissal gate)
- `src/Caissa.Core/Zero/ZeroCurriculum.cs` (evidence-based basic-instruction
  priority and redundant-introduction rejection)
- `game/godot/src/Interaction/CharacterResponseValidator.cs` (authored lesson
  context only for the model-facing tactic-name gate)
- `docs/ZERO_INTERACTION.md` (Phase 5.2 section)

## Implemented

### Four concepts, no more

`src/Caissa.Core/Zero/ZeroConceptCatalog.Tactics.cs` adds exactly:

- `rule.castling`;
- `tactic.hanging_piece`;
- `tactic.fork`.

`rule.en_passant` remains the fourth production concept. All four are
declarative and use the existing lesson controller, ledger, checkpoint and
exercise grader. `ZeroConceptCatalog.Validate` rejects duplicate ids, missing
beat roles, bad feedback references, empty criteria, invalid prerequisites or
cycles, invalid fixtures, illegal expected moves, missing/duplicate choice
answers, exercises claiming verbal recall, and unregistered poses, emotions or
intents. Startup validation uses the live pose registry and the cue vocabulary
from `assets/poses/zero/registry.json`.

### Curriculum and pacing

`src/Caissa.Core/Zero/ZeroCurriculum.cs` defines the opportunity contract, fixed
priority, hard gates, deduplication, expiry, per-game pacing, frequency settings
and knowledge projection. Defaults are two introductions per game, one retention
quiz/reinforcement per game, three player moves and 45 seconds between deliveries,
at most three queued unsolicited candidates, and a four-move same-concept
cooldown. The clock is injected. A budget is consumed only by delivered authored
content; a stale introduction that is re-queued keeps its reservation.

Selection is deterministic and traced. Priority cannot override profile,
concept, evidence, duplicate, expiry, prerequisite, strict-assessment,
assistance, interaction-channel, promotion, time-pressure or pacing gates.
Rejection traces are now logged outside debug builds as well, throttled to a
changed trace. A first-exposure opportunity for an already-introduced concept is
rejected as `already-introduced`; the live lesson path already refused the
duplicate, so this removes a misleading candidate without changing delivery.
Evidence-based priority is deliberately narrow: two or more independent
application successes lower the unsolicited basic-instruction priority, and
demonstrated verbal recall plus repeated independent application failures lower
it further. It never creates a new category, introduction, recall milestone or
mastery claim. The production observation layer now creates
`StructuredExerciseRecommendation` through `ZeroPracticalReinforcement`: an
introduced concept with demonstrated recall, two independent `Incorrect`
application attempts on the same registered application exercise across at least
two distinct games, and all existing gates permitting the interaction. The
thresholds live in `ZeroPracticalReinforcementPolicy` and are configurable. The
producer does not start dialogue; the existing selector selects the opportunity
and `TryOfferPracticalRecommendationAsync` routes it into the existing lesson
controller. A later independent application success clears the practical need,
so the recommendation is not repeated.

`game/godot/src/GameRoot.Curriculum.cs` is the only adapter. It observes
committed moves, records natural application evidence, queues candidates, waits
for the player's turn and an idle interaction channel, and records delivery.
It does not create a second lesson or mastery state.

### Evidence and content

- `MoveOutcome.IsCastle` is derived from an accepted king move of two squares.
- Hanging-piece evidence requires `VerifyCapture` plus a verified material gain.
- Fork evidence requires the generic `VerifyForkThreat`, complete bounded reply
  coverage, no reply capturing the forking piece, and a remaining capturable
  target.
- Natural application uses `ZeroConceptEvidenceMode.ObservedGameplay` and
  `EvidenceKind.Application`; it never awards verbal recall.
- Each concept has the ten authored roles, assisted confirmation, resume beat,
  rubric and exercises. The exercises are listed in
  `docs/ZERO_EDUCATIONAL_CONTENT.md`.
- Authored lesson requests are exempt from the model-facing tactic-name gate
  because they are curated catalog text. Free-form model replies are not exempt.
  All other content and disclosure checks remain active.

### Practical reinforcement

`ZeroPracticalReinforcement` is a pure policy over the durable concept record
and attempt journal. Only independent `Incorrect` attempts with
`EvidenceKind.Application` and live `EvidenceMode.StructuredExercise` or
`ObservedGameplay` qualify; assisted attempts, verbal answers, recognition
checks, partial answers, duplicate decisions, unknown exercises and same-game
failures do not. The exact registered exercise named by the qualifying failures
is the only one the producer offers. The adapter records delivery and applies
the existing introduction/retention budgets, disclosure, assistance, profile,
strict-assessment, pacing and queue gates. The selector owns the objective; the
observation layer never starts dialogue. The first live result
(`scenario-f-final3.log`) seeded only historical introduction, recall and
application failures; the recommendation, selection, offer, completion and
subsequent-success decision all came from the production path. The completed
exercise produced an `Application` attempt with no independent verbal-recall
credit.

### Bounded dismissal adaptation

`ZeroReceptivenessStore` persists intentional dismissal events in a separate
per-profile `dismissal-events.json` journal with the existing atomic-write
convention. Event ids are stable and duplicate events are idempotent. The policy
uses a configurable recent-game window, dismissal threshold and recovery games;
the default is two dismissals, a three-game window and two recovery games. Recent
repeated dismissal feeds the existing `PlayerRecentlyDismissed` selector gate;
it never becomes a permanent trait and does not write introduction milestones,
recall milestones, application evidence, ratings or coaching settings. Explicit
requests and `ExplicitRequest` opportunities bypass the gate. The UI control is
shown only for an unsolicited live lesson whose state still has an interaction
the player could decline (`IntroOffered`, `IntroExposed`, `QuizOffered`,
`AwaitAnswer`, `ExerciseOffered` or `ExerciseAwaiting`). `Complete`, `Deferred`,
feedback, suspended and closed states are not dismissible. The recording action
rechecks the same `ZeroLessonController.AllowsPlayerDismissal` guard before it
writes anything, so a click that arrives during a transition cannot turn a
completed or deferred lesson into a dismissal. Board revision, shutdown,
provider failure, interruption, debug automation, suspension and explicit
requests do not call the recording method. The deterministic closure test proves
two persisted dismissals suppress an
unsolicited candidate, recovery clears it, duplicate events do not increment,
profile mismatch is rejected and reduced-coaching settings remain unchanged.

### Player surface

A `Coaching` option button offers `normal`, `reduced unsolicited` and
`requested only`; the choice is persisted in the per-profile frequency settings
file. An unsolicited live lesson also exposes a `Dismiss lesson` control; it is
not shown for explicit requests, is hidden as soon as the lesson reaches
`Complete` or `Deferred`, and records a dismissal only through the player's
press while the shared interactive-state guard still permits it. The debug education panel shows introduced concepts, pending intro,
candidates, mode, budgets, assistance and the last curriculum trace, and lets a
tester load any of the four fixtures, replay, schedule a quiz, offer an exercise,
suspend/resume and reset the disposable profile. Release builds construct no
panel and ignore every debug hook. Debug profile state is normally under
`data/zero/debug/`; `CAISSA_ZERO_DEBUG_PROFILE_DIR=<child>` selects a relative
child such as `phase5_2/fork-hold`. Absolute paths and `..` segments are
rejected. The override is debug-build-only and is used for the concept ledger,
assistance journal, lesson checkpoint, coaching settings and dismissal journal.
Release builds ignore the override and use the normal production directory.

### Windowed dismissal-control check

Two real windowed `Main.tscn` runs used the disposable debug profile, the
en-passant fixture and the production practical-recommendation path. Both ran
with `CAISSA_ZERO_SEED_PRACTICAL=1`, `CAISSA_ZERO_AUTOPILOT=practical` and
`CAISSA_ZERO_AUTOPILOT_QUIT=1`, with scripted dialogue and silent voice. The
deferred run additionally set `CAISSA_ZERO_AUTOPILOT_ANSWER=wrong`. A debug-only
trace logs the actual `Button.Visible` value whenever the lesson/control state
changes; it is absent from release builds.

Complete run (`artifacts/phase5_2/dismiss-control-complete-ui.log`, profile
`data/zero/debug/phase5_2/dismiss-complete-ui`):

```text
education-dismiss-control: visible=True node=ExerciseOffered unsolicited=opportunity:practical:en-passant.exercise.move:3021cf35e2793296
education-dismiss-control: visible=True node=ExerciseAwaiting unsolicited=opportunity:practical:en-passant.exercise.move:3021cf35e2793296
acceptance-practical: offered ... node=ExerciseAwaiting answer=e5d6
education-dismiss-control: visible=False node=Complete unsolicited=opportunity:practical:en-passant.exercise.move:3021cf35e2793296
authored-lesson: exercise ... outcome=Correct ... node=Complete
acceptance-practical: done ... node=Complete recommendation_eligible=False reason=subsequent-application-success
```

Deferred run (`artifacts/phase5_2/dismiss-control-deferred-ui.log`, profile
`data/zero/debug/phase5_2/dismiss-deferred-ui`):

```text
education-dismiss-control: visible=True node=ExerciseOffered unsolicited=opportunity:practical:en-passant.exercise.move:3021cf35e2793296
education-dismiss-control: visible=True node=ExerciseAwaiting unsolicited=opportunity:practical:en-passant.exercise.move:3021cf35e2793296
acceptance-practical: offered ... node=ExerciseAwaiting answer=a2a3
education-dismiss-control: visible=False node=Deferred unsolicited=opportunity:practical:en-passant.exercise.move:3021cf35e2793296
authored-lesson: exercise ... outcome=Incorrect ... node=Deferred
acceptance-practical: done ... node=Deferred recommendation_eligible=True reason=qualified-application-difficulty
```

Both profile ledgers report `profile_id=debug-profile`, three seeded historical
attempts and one terminal exercise attempt with `origin=automated_acceptance`:
Correct/Complete in `dismiss-complete-profile.json`, Incorrect/Deferred in
`dismiss-deferred-profile.json`. Neither profile contains
`dismissal-events.json`. The production ledger was not written. This live check
exposed no gap in the terminal-state rule, so no additional UI-level test was
added; the existing `Phase52ClosureTests` regression remains the automated
state-level check. The literal button was not human-clicked, so this observes the
actual control property in a windowed run rather than proving a rendered press.

## Live and headless evidence

Logs are preserved under `artifacts/phase5_2/`.

| Scenario | Result | Evidence |
| --- | --- | --- |
| A. Castling observed, taught, quizzed | **Pass (functional)** | `castling.log`: observation at ply 1, authored intro, new session, wrong answer `Incorrect`, new session, correct answer `RecallDemonstrated`, `independent=True` |
| B. Hanging capture observed, taught, exercised | **Pass (functional)** | `hanging.log`: `d2d5` application, intro, `hanging.exercise.capture` correct, `verbal_recall=False` |
| C. Fork observed, taught, exercised | **Pass (functional)** | `fork.log`: `c4e5` application, intro, `fork.exercise.knight` correct, `verbal_recall=False` |
| D. Competing opportunities | **Pass (functional)** | `competing.log`: one `c4d6` produced both verified observations; hanging selected at priority 30/severity 2; fork deferred first by lower priority, then by `move-cooldown`; only one intro |
| E. Restraint | **Pass (targeted live + deterministic)** | `restraint.log` establishes requested-only suppression. `budget-explicit.log` sets the introduction budget to zero, observes the live fork candidate as `suppressed reason=introduction-budget`, then sends an explicit fork request; the explicit opportunity is selected and the authored introduction starts. All ten requested gates pass deterministic tests in `Phase52VerificationTests`. |
| F. Adaptive reinforcement | **Pass (live production path + deterministic)** | `scenario-f-final3.log`: seeded introduction, verbal recall and two application failures across games 5/6; production producer emits `StructuredExerciseRecommendation`; selector selects it; `castling.exercise.kingside` is offered and completed; application evidence is recorded; final eligibility is `False reason=subsequent-application-success`, `introduced=True recall=True`. The earlier failed-retention live branch and the core histories also pass. |
| G. Restricted assistance | **Pass (live Hint, Evaluation, Last Move and explicit request)** | `strict-request-final.log`: a strict-context fork request is deferred `decision-uncommitted` before the move. `strict-final.log`: Hint is suppressed, the decision commits, and the retrospective fork lesson is introduced. `strict-eval-last.log`: real Evaluation and Last Move requests are both suppressed before commitment (`strict-assessment: evaluation suppressed` / `last-move suppressed`). |
| H. Persistence/regression | **Pass (live interrupted quiz restart + core)** | `castling-quiz-hold.log` holds a live castling quiz at `AwaitAnswer`; `castling-quiz-restart-answer.log` reopens the same disposable profile, loads the checkpoint, replays the same question, answers it through the real chat path and reaches `Complete` with `independent=True`. Core tests prove idempotent introductions, duplicate rejection, checkpoint identity and replay/no-duplicate resume. |
| I. Model unavailable | **Pass (windowed hanging path + core)** | `hanging-window-final.log` runs the real `Main.tscn` (windowed scene) with scripted dialogue and silent voice: hanging-piece application, authored introduction, `hanging.exercise.capture` offer and correct completion, `verbal_recall=False`. `Phase52ModelFreeAcceptanceTests` runs all four concepts through the shared controller without a model. A rendered UI run covering all four is still not claimed. |

The live runs used `CAISSA_ZERO_AUTO_MOVE` for triggering moves and
`CAISSA_ZERO_AUTOPILOT` for answers. Answers still travelled through
`OnZeroChatSubmitted` and the real deterministic grader; moves used the same
referee commit path as a click, but the board was not clicked by hand. Scenario F
used `CAISSA_ZERO_SEED_PRACTICAL=1` only to write historical introduction,
recall and application-failure records through the ledger API; it did not insert
the recommendation. The producer, selector, exercise offer and completion were
live. Scenario H used `CAISSA_ZERO_SEED_QUIZ=1` only to establish the castling
introduction, then held and reopened a real quiz checkpoint; it did not seed the
answer or completion. Scenario E used `CAISSA_ZERO_INTRO_BUDGET=0` only as a
debug pacing override and `CAISSA_ZERO_AUTO_REQUEST` to submit the player's
explicit request through the normal request path. Scenario G used
`CAISSA_ZERO_STRICT=1`, `CAISSA_ZERO_STRICT_HINT=1`,
`CAISSA_ZERO_STRICT_ASK=evaluation,last-move` and a strict explicit request.
These are debug hooks, not production player controls. The release probe
confirmed the hooks are ineffective in the exported binary.

## Adaptive and pacing verification (final run)

The six requested evidence histories are covered in
`tests/Caissa.Core.Tests/Phase52VerificationTests.cs`. The tests assert both the
selected decision and the absence of fabricated introduction/recall milestones.

| History | Result | What was demonstrated |
| --- | --- | --- |
| Correct verbal recall plus repeated verified application difficulty | **Pass (live + deterministic)** | The production producer creates `StructuredExerciseRecommendation` from two independent application failures across distinct games. The selector chooses it, the exact exercise is offered and completed live, and a later application success clears the recommendation. The deterministic test also covers assisted, partial, recognition, same-game and unregistered evidence exclusion. |
| Successful application with weak verbal recall | **Pass (deterministic)** | One independent application plus an ambiguous verbal answer leaves `Retention=false`; first exposure remains eligible and no introduction or recall timestamp is invented. |
| Repeated independent successful application reducing basic instructional priority | **Pass (deterministic)** | Two independent application successes lower the competing first-exposure priority from 30 to 10; the other concept wins, and the evidence record remains unseen with no recall milestone. |
| Failed retention producing reinforcement | **Pass (live + deterministic)** | `castling.log` shows `NeedsReinforcement`, a new session, a `Reinforcement` selection and a correct independent retry. The core test preserves the earlier qualified recall timestamp. |
| Repeated lesson dismissal affecting instructional frequency | **Pass (deterministic)** | The production `ZeroReceptivenessStore` records two intentional dismissals, rejects a duplicate, suppresses unsolicited selection through `PlayerRecentlyDismissed`, recovers after the bounded window and leaves reduced-coaching settings and concept records unchanged. The literal button click was not automated; the production UI action and gate are compiled and inspected, and the persistence/selection policy is executed by the test. |
| Inconclusive tactical evidence producing no unsupported assessment | **Pass (deterministic)** | The neutralized fork fixture produces no observation; the empty assessment reports zero opportunities and insufficient evidence rather than a strength or weakness. |

Pacing uses the injectable clock in `ZeroEducationalPacing`; no real delay was
introduced for verification. These checks all pass:

| Gate | Test evidence |
| --- | --- |
| Move-count cooldown | `Move_cooldown_is_independent_of_real_time_cooldown` |
| Real-time cooldown | `Real_time_cooldown_is_independent_of_move_cooldown` |
| Per-game introduction budget | `Introduction_and_retention_budgets_are_separate` |
| Per-game retention budget | `Introduction_and_retention_budgets_are_separate` |
| Queue capacity | `Queue_capacity_defers_without_consuming_delivery` |
| Same-concept cooldown | `Same_concept_cooldown_does_not_block_a_different_concept` |
| Reduced coaching | `Reduced_and_requested_only_modes_suppress_only_unsolicited_teaching` |
| Requested-only coaching | `Reduced_and_requested_only_modes_suppress_only_unsolicited_teaching` |
| Explicit request after unsolicited budgets exhausted | `Explicit_request_is_allowed_after_all_unsolicited_budgets_are_exhausted` |
| Cancellation without exposure | `Cancellation_does_not_consume_an_introduction_or_retention_budget` |

## Disclosure audit

`AuthoredLessonContext` is the only authored bypass in
`CharacterResponseValidator`. It skips only the model-facing tactic-name and
tactic-claim gates; result/check claims, evaluation numbers, unplayed squares,
move recommendations/notation and legal-move checks still run. The exemption is
now explicitly authorized: the context must name a registered concept and an
exact authored beat id/text; a forged context or substituted text falls back to
the normal tactic gate. The headless smoke adds four direct checks: a curated
lesson may say “fork”; a forged context cannot; the lesson is rejected for naming
an unplayed square; and a historical line may name the played `e4` but is
rejected when it also recommends the unresolved `Nf3`.

Authenticity and authorization are separate. Exact catalog matching establishes
that a context is a legitimate authored beat; it does not establish that the beat
may be delivered now. Before a queued introduction or practical recommendation
starts, the adapter revalidates its profile, concept revision, position and
live assistance/receptiveness permissions. The selector and lesson path also
keep the strict-assessment and assistance gates. A queued position-dependent
lesson whose board revision changed is rejected; the smoke suite retains its
stale-revision and historical-explanation/next-move checks. `strict-request-final.log`
shows a legitimate authored fork request deferred in an unauthorized strict
context. Evaluation and Last Move were exercised live in
`strict-eval-last.log`, not merely code-inspected. No authored text was observed
leaking a next-move recommendation in the exercised flows. The authored provider
speaks catalog text, and its output remains subject to the same validator before
presentation.

## Presentation review windows

Two windowed `Main.tscn` instances were relaunched from the debug build with
separate disposable profiles, `CAISSA_ZERO_DIALOGUE=scripted`,
`CAISSA_ZERO_VOICE=chatterbox` and `CAISSA_ZERO_ACCEPTANCE_HOLD=intro` (no
`CAISSA_ZERO_AUTOPILOT`):

- fork window: profile directory `phase5_2/fork-hold-final`,
  `CAISSA_ZERO_START_FEN='8/3q1k2/8/8/2N5/8/8/4K3 w - - 0 1'`,
  `CAISSA_ZERO_AUTO_MOVE=c4e5`; held at
  `acceptance-hold: intro concept=tactic.fork`.
  Log: `artifacts/phase5_2/window-fork-hold-final.log`.
- castling window: profile directory `phase5_2/castling-hold-final`,
  `CAISSA_ZERO_START_FEN='r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1'`,
  `CAISSA_ZERO_AUTO_MOVE=e1g1`; held at
  `acceptance-hold: intro concept=rule.castling`.
  Log: `artifacts/phase5_2/window-castling-hold-final.log`.

Each window wrote only its own concept ledger, assistance journal, checkpoint
and coaching settings under its own directory. The fork ledger contains only its
fork application; the castling ledger contains only its castling application.
The production ledger was not written during the presentation run. Both windows
held at the introduction and were open at the last check; neither lesson nor quiz
was allowed to run to completion. Chatterbox reported `ready:true`
(`chatterbox-turbo`, CUDA, `mock:false`) and both interaction logs show
`voice=authored+chatterbox` with real synthesis and playback timings. The service
exposes only the `sam` voice sample, so the audible voice is Chatterbox's default
voice. This verifies the provider path, not audio quality, visual quality,
expression or lip sync.

Reproducible launch template for any registered concept (run from the repository
root after `scripts/start_tts.py --check`):

```bash
CAISSA_ZERO_DEBUG_PROFILE=1 \
CAISSA_ZERO_DEBUG_PROFILE_DIR=phase5_2/<concept>-hold \
CAISSA_ZERO_ACCEPTANCE_HOLD=intro \
CAISSA_ZERO_DIALOGUE=scripted \
CAISSA_ZERO_VOICE=chatterbox \
CAISSA_VOICE_CACHE=0 \
CAISSA_ZERO_START_FEN='<fixture>' \
CAISSA_ZERO_AUTO_MOVE=<trigger> \
"C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64.exe" \
  --path game/godot --position 40,40
```

| Concept | Fixture | Trigger |
| --- | --- | --- |
| `rule.en_passant` | `rnbqkbnr/ppp1pppp/8/3pP3/8/8/PPPP1PPP/RNBQKBNR w KQkq d6 0 3` | `e5d6` |
| `rule.castling` | `r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1` | `e1g1` |
| `tactic.hanging_piece` | `4k3/8/8/3q4/8/8/3Q4/4K3 w - - 0 1` | `d2d5` |
| `tactic.fork` | `8/3q1k2/8/8/2N5/8/8/4K3 w - - 0 1` | `c4e5` |

Use a different `CAISSA_ZERO_DEBUG_PROFILE_DIR` for each window. The held
introductions are not a visual/audio acceptance verdict. The earlier autoplay
runs remain preserved in `window-fork.log` and `window-castling.log`; they are
historical evidence, not the current review surface.

## Persistence isolation

The two presentation windows originally shared `data/zero/debug/concept-ledger.json`,
`assistance-journal.json` and `lesson-checkpoint.json`. That was a real concurrent
write hazard. The debug-only `CAISSA_ZERO_DEBUG_PROFILE_DIR` override now gives
each window its own child directory under `data/zero/debug/`. The final fork and
castling windows used `phase5_2/fork-hold-final` and
`phase5_2/castling-hold-final`; each ledger contains one application for its own
concept and no record from the other window. The original shared debug files were left untouched, and the production
ledger remains at `updated_at_utc=2026-11-27T01:20:57.8962628+00:00` with
`attempts=[]`. Its three new records are defaults only:

- `rule.castling`: `unseen`, no introduction, no attempts;
- `tactic.fork`: `unseen`, no introduction, no attempts;
- `tactic.hanging_piece`: `unseen`, no introduction, no attempts.

The existing `rule.en_passant` introduction record is preserved. No production
educational history was modified during verification.

## Model-free acceptance

`Phase52ModelFreeAcceptanceTests` runs each of the four concepts through the
shared `ZeroLessonController`, `ZeroLessonFlow`, `ZeroExerciseGrader` and
`ZeroLessonResumePlanner`: introduction, quiz, correction, confirmation,
structured exercise and restart revalidation. All eight parametrized cases pass
without a model, voice provider or scene tree. The headless authored smoke adds
the real en passant lesson path through the interaction coordinator and authored
provider. `hanging-window-final.log` adds a real windowed `Main.tscn` hanging
introduction and exercise with no model; fork and castling have held windows.
No visual UI flow for all four was exercised.

## Verification

| Gate | Result |
| --- | --- |
| `dotnet build game/godot/CaissaGame.sln` | **0 warnings, 0 errors** (`final-checks/dismiss-ui-build.log`) |
| `dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj` | **281 passed, 0 failed, 0 skipped** (`final-checks/core-tests-ui.log`) |
| `python -m pytest tests -q` | **221 passed, exit 0** (`final-checks/pytest-ui.log`) |
| Headless `InteractionSmoke` | **PASS**, including authored-lesson disclosure checks, the en passant lesson path and prerecorded voice (`final-checks/interaction-smoke-ui.log`) |
| `scripts/verify_zero_intro.py --no-build` | **PASS**: completion 11/11, skip 1/11, interrupt resumed 11/11 (`final-checks/zero-intro-post-dismiss.json`) |
| `git diff --check` | exit 0 (only pre-existing CRLF warnings) |
| Scenario F production path | `scenario-f-final3.log`: producer, selector, offer, completion, application evidence, subsequent success |
| Scenario G strict Evaluation/Last Move | `strict-eval-last.log`: both suppressed before commitment |
| Scenario G strict authored request | `strict-request-final.log`: legitimate authored fork request deferred in unauthorized context |
| Scenario H interrupted quiz | `castling-quiz-hold.log` + `castling-quiz-restart-answer.log`: checkpoint restored, same question replayed, `independent=True` |
| Scenario I model-free windowed hanging | `hanging-window-final.log`: introduction, offered exercise and correct completion with `verbal_recall=False` |
| Scenario E budget/explicit request | `budget-explicit.log`: `introduction-budget` suppression, explicit request selected and authored intro started |
| Windowed introduction holds | **Pass (isolation)** | isolated fork/castling logs both contain `acceptance-hold: intro`; each profile contains only its own application; production ledger unchanged |
| Chatterbox provider path | **Pass (provider only)** | health `ready:true`; held logs show `voice=authored+chatterbox` and synthesis/playback timings; quality not reviewed |
| Release export/package/verify | **Pass (model hash skipped)** | fresh export/package from current source; `release-verify-post-dismiss.json` `ok=true` with GPU llama, model size, engine, attribution and model-authored smoke dialogue; `--skip-model-hash` was used, so the 3 GB model SHA-256 was not recomputed |
| Release isolation probe | **Pass** | `release-probe-post-dismiss.log`: hooks ignored, `profile=local-player`, `education-debug: panel unavailable in this build`, concepts=4, authored introduction starts normally; no escape directory and no `data` directory in the packaged layout |
| Windowed dismissal control | **Pass (actual windowed property)** | `dismiss-control-complete-ui.log`: `visible=True` at `ExerciseAwaiting`, then `visible=False node=Complete`; `dismiss-control-deferred-ui.log`: `visible=True` at `ExerciseAwaiting`, then `visible=False node=Deferred`; neither disposable profile has `dismissal-events.json` |
| Debug-directory escape guard | **Pass (debug build)** | `debug-dir-escape-final.log`: `../../../../escape/release-probe` was rejected and the debug profile stayed under `data/zero/debug`; no escape directory was created |

This closure adds eight `Phase52ClosureTests`: four practical-evidence cases,
two dismissal persistence/recovery/isolation cases, one repeated-dismissal
frequency case, and one terminal-state dismissal-control regression case. The
total is 281 tests; the previous 280-test baseline was not weakened or skipped.
The test run's only analyzer warning is the pre-existing `xUnit2031` warning in
`ZeroTacticalEvidenceTests.cs`; the game build itself is clean.

### Release isolation detail

The final release was exported from the current source, packaged, and verified.
`release-verify-post-dismiss.json` reports `ok=true`: the staged exported game started,
loaded `concepts=4` for the `local-player` profile, started its owned GPU
llama.cpp, obtained a real model dialogue, stopped the child and closed its
loopback port. The packaged layout contains the exported executable, engine,
config, model/runtime and attribution, and no `data` directory or disposable
profile journal.

`release-probe-post-dismiss.log` launched that same exported binary with every debug
hook set (`CAISSA_ZERO_DEBUG_PROFILE`, a relative profile-directory override,
`AUTOPILOT`, `START_FEN`, `AUTO_MOVE`, `STRICT`, `DEBUG_ELIGIBLE`, both seed
hooks and `ACCEPTANCE_HOLD`). It logged `profile=local-player`, no debug-profile
or autopilot selection, no seeded recommendation/quiz and
`education-debug: panel unavailable in this build`; all four concepts loaded and
the normal authored introduction still started. The debug profile-directory
override did not create or select a directory. The panel was not visually
inspected, but it is not constructed in release and the probe produced the
release guard message rather than a panel.

## Data and regression

- No ledger schema version change. `EnsureConcept` adds unseen records for the
  three new concepts without touching the existing en passant record.
- The production ledger remains at `updated_at_utc=2026-11-27T01:20:57.8962628+00:00`
  with `completed_games=0` and `attempts=[]`. The earlier migration added the
  three unseen records; this closure added none. `rule.en_passant` retains its
  original introduction timestamp, event id and review boundary; no production
  attempt, recall result or mastery changed. The new dismissal journal does not
  exist in the production directory because no production dismissal was
  recorded.
- Debug actions are isolated under `data/zero/debug/` with the `debug-profile`
  id. A final debug-only override (`CAISSA_ZERO_DEBUG_PROFILE_DIR`) isolates
  concurrent presentation windows. The production
  `data/zero/concept-ledger.json` was not used for any live scenario, and its
  final timestamp and attempt list are unchanged from before the presentation
  run.
- A Windows file-system filter rejected `File.Move(..., overwrite: true)` for
  the debug ledger after the first write. `ZeroConceptLedger.Save` now falls
  back to `File.Replace`, which is still an atomic replacement; the failure was
  reproduced and the fix was exercised by all live runs. The new coaching
  settings store uses the same fallback; the existing assistance-journal,
  checkpoint and narrative stores were not changed.

## Deviations and limitations

- **No visual/audio/expression/lip-sync acceptance.** The isolated fork and
  castling windows hold at the authored introduction and use Chatterbox, but no
  human verdict on the UI, audio, expression or lip sync has been recorded. The
  logs verify the hold and provider path, not presentation quality.
- **Rendered acceptance used isolated windows.** The November 27 follow-up
  covers each concept in a separate fixture window and clicks the dismissal
  button through native input. A single human playthrough remains outstanding.
- **No player-facing competitive mode.** Strict assessment is a debug-only
  acceptance context (`CAISSA_ZERO_STRICT=1`), not a menu or a competitive-mode
  UI. The live Scenario G run proves the request, Hint, Evaluation and Last Move
gates, not a tournament shell.
- **No live position-stale queued lesson demonstration.** `InteractionSmoke`
  retains stale-revision coverage and the adapter now revalidates queued
  profile, concept, position and assistance before delivery; the specific
  queued authored-beat board revision was not run as a separate live log.
- **No live historical-explanation/actionable-next-decision run.** The existing
  validator smoke covers a historical line that may name a played move but is
  rejected when it recommends the unresolved next move. The new strict request
  and Evaluation/Last Move logs cover authorization; they are not a separate
  historical-explanation UI run.
- **One competing concept per run.** Scenario D selected hanging and deferred
  fork at the move cooldown; it did not teach both in the same game.
- **Exercise feedback checkpointing.** The November 27 follow-up adds and
  verifies replay of interrupted confirmation and correction for committed
  exercise attempts.
- **Authored lesson cue exception.** The response validator skips the
  model-facing tactic-name and tactic-claim gates when the provider context is
  `AuthoredLessonContext`. This is limited to curated catalog text; result,
  square, move, evaluation and legal-move checks still apply. Model replies are
  not exempt. The new smoke checks cover the allowed concept name, forged-context
  rejection, and the rejected unplayed square/next move.
- **No new dependency.** No package, service, account or network integration was
  added.

## Requirement traceability

| Directive requirement | Status | Evidence |
| --- | --- | --- |
| Exactly four production concepts | Complete | catalog test, startup `concepts=4` |
| Deterministic, inspectable curriculum | Complete | selector tests, trace logs |
| Hard gates before priority | Complete | gate tests including strict assistance, prerequisites and redundant introductions |
| Deduplicate and expire opportunities | Complete | duplicate/stale/consumed tests |
| Log selection and rejection reasons | Complete | curriculum trace and scenario logs |
| Pacing defaults and injectable clock | **Pass (deterministic + targeted live)** | all ten requested gates in `Phase52VerificationTests`; `budget-explicit.log` adds a live introduction-budget suppression followed by an explicit request |
| Adaptive evidence histories | **Pass (live practical + deterministic dismissal)** | practical producer/offer/completion live in Scenario F; repeated-dismissal persistence and selector suppression tests pass |
| Assistance restrictions never bypassed | **Pass (live)** | strict request deferred; Hint, Evaluation and Last Move suppressed before commitment; after-commit retrospective lesson starts |
| Authored disclosure authorization | **Pass (tested cases)** | exact catalog authenticity is separate from queued-delivery revalidation; only tactic-name/claim exempted; square/move/history smoke checks pass |
| Structured exercises authoritative, non-mutating | Complete | all four concepts in `Phase52ModelFreeAcceptanceTests`; private referee session |
| Definition validation | Complete | catalog tests and startup validation with cue tags |
| Persistence isolation | **Complete** | per-window debug directories, profile-scoped dismissal journal, production ledger unchanged; idempotency/checkpoint tests |
| Live scenarios A-I | **Pass for targeted closure** | A-D retained; E/F/G/H/I have live production-path or windowed evidence above; literal dismissal button click remains unautomated |
| Model-free acceptance | **Pass (core + hanging windowed)** | all four controller flows pass; en passant smoke; hanging full windowed path; fork/castling intro holds |
| Required docs | Complete | this report plus the three authoring/content/curriculum docs and `ZERO_INTERACTION.md` |
| Presentation acceptance | **Pending** | held castling/fork windows use Chatterbox; no human visual/audio/expression/lip-sync verdict |
| Commit/push/deploy | **Not performed** | user authorization absent |
| Phase 5.3 | **Not started** | no production concept or architecture was added |

## Human presentation checklist

1. Open a debug build and confirm the two isolated held windows are the ones
   under review; do not use the production profile for this check.
2. Review the fork and castling introduction windows; confirm the authored
   introduction is visually complete and sounds correct. Chatterbox is already
   running. Advance the lesson manually if the review needs the quiz or exercise.
3. Launch the en passant and hanging fixtures with the template above and review
   their introduction and exercise prompts.
4. Confirm a quiz accepts a natural correct answer and that correction and
   confirmation beats are not truncated.
5. Change `Coaching` to `requested only`, play a trigger, and confirm no
   unsolicited lesson appears; then ask for the concept explicitly.
6. While an unsolicited authored lesson is live, press `Dismiss lesson` twice
   across separate games and confirm a subsequent unsolicited opportunity is
   withheld; confirm an explicit request still starts it. Separately, let a
   lesson reach `Complete` or `Deferred` and confirm the button has disappeared
   and the dismissal journal did not grow. The policy, terminal-state guard and
   journal are tested, but these literal UI checks are the remaining manual
   checks.
7. Restart each isolated profile and confirm only its own concept evidence,
   coaching settings and dismissal journal are present. Confirm the production
   ledger and en passant introduction are unchanged.
8. Record any visual, audio, expression or lip-sync verdict separately; the
   automated checks do not establish those qualities.
