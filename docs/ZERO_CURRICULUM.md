# Zero curriculum (Phase 5.2)

Status: **implemented and exercised**. The curriculum is deterministic, local
and inspectable. It selects at most one teaching opportunity at a time; it never
changes a move, a rating, a match result or mastery. Authored content owns what
is said. The observation layer owns what is true. The player owns the answers.

This document owns the opportunity contract, selection gates, pacing and the
knowledge projection. Content authoring is in `docs/ZERO_CONCEPT_AUTHORING.md`;
the four production concepts are in `docs/ZERO_EDUCATIONAL_CONTENT.md`.

## Ownership

| Owner | Path | Owns | Must not do |
| --- | --- | --- | --- |
| Observation layer | `src/Caissa.Core/Zero/ZeroConceptObservations.cs` | castling, hanging-piece and fork evidence from committed moves | infer intent, start dialogue, award mastery |
| Evidence verifier | `src/Caissa.Core/Zero/ZeroTacticalVerification.cs` | legal-move/referee checks, bounded reply coverage, material facts | call a model or claim an unverified win |
| Opportunity selector | `src/Caissa.Core/Zero/ZeroCurriculum.cs` | eligibility, priority, deduplication, expiry, trace | mutate the ledger or speak |
| Pacing | `ZeroEducationalPacing` | per-game budgets, cooldowns, queue bound, injected clock | decide which concept is educationally right |
| Lesson controller | `src/Caissa.Core/Zero/ZeroLessonSession.cs` | introduction/quiz/exercise state machine | own chess truth or select itself |
| Game adapter | `game/godot/src/GameRoot.Curriculum.cs` | observe, enqueue, select when idle, start the lesson, record delivery | create a second lesson state |
| Authored provider | `AuthoredDialogueProvider` | return catalog text and cues verbatim | add facts not in the catalog |
| Ledger | `src/Caissa.Core/Zero/ZeroConceptLedger.cs` | attempts, introductions, recall/retention counters | let the model write a result |

## Data flow

```
committed move
  -> ZeroConceptObservation (authoritative, evidence ids)
  -> ZeroEducationalOpportunity (proposal, never content)
  -> ZeroCurriculumSelector (hard gates, then fixed priority)
  -> ZeroEducationalPacing (budget/cooldown reservation)
  -> existing lesson controller (introduction, quiz or exercise)
  -> ledger attempt (only after the authored content was delivered)
```

An opportunity is not an instruction. Detecting a castling move, a favorable
capture or a fork does **not** start a lesson. The adapter may queue a candidate
and the selector may still reject, defer or suppress it.

## Opportunity contract

`ZeroEducationalOpportunity` carries:

- stable `OpportunityId`, profile, concept, source observation, game/session,
  ply and board revision;
- `PositionFen` and `Retrospective`/`PositionDependent`;
- category, evidence ids, required assistance level, severity and
  `CouldAssistUnresolvedDecision`;
- optional `ExpiresAtRevision` and an explicit-request flag.

A retrospective observation of an already committed move is not expired by the
opponent's reply. A prospective, position-dependent proposal is valid only for
its exact session, revision and FEN; anything else is `revision-expired` or
`position-changed`. Duplicate ids and already-consumed ids are rejected before
priority is considered. Before a queued authored introduction or practical
recommendation starts, the adapter revalidates its profile, concept, position,
assistance and receptiveness; exact catalog authenticity alone is not delivery
authorization.

## Hard gates

The selector evaluates candidates in stable id order. Priority is applied only
to survivors:

1. profile match;
2. registered, active concept and supported observation type;
3. non-empty source observation and evidence ids;
4. duplicate/consumed id;
5. revision/FEN expiry;
6. declared prerequisite introductions;
7. strict assessment/competitive deferral when the proposal could assist an
   unresolved decision;
8. assistance level sufficiency;
9. interaction channel availability;
10. promotion selection, higher-priority interaction, time pressure,
    recent dismissal and same-concept explanation;
11. pacing mode, budgets, queue bound, move cooldown, wall-clock cooldown and
    same-concept cooldown.

No priority or pacing decision can override gates 1-10. A recent repeated
dismissal suppresses unsolicited candidates, but an explicit request bypasses
that reception gate as well as frequency pacing; strict assessment and
assistance still apply. A proposal that could assist an unresolved decision is
deferred in a strict assessment, and every proposal still waits for the
interaction channel and active-lesson gate.

## Fixed priority

| Category | Priority | Use |
| --- | ---: | --- |
| Explicit request | 100 | player asked for a concept |
| Continuation | 90 | resume an interrupted teaching flow |
| Immediate special rule | 80 | castling after it was played |
| Reinforcement | 70 | repair a wrong or partial recall |
| Due retention review | 60 | session-boundary recall check |
| Verified missed opportunity | 50 | post-decision, evidence-backed |
| Successful application | 40 | recognition only; not a new lesson |
| Structured exercise recommendation | 35 | practice, never verbal credit |
| First exposure | 30 | a new concept was observed |

Ties are broken by severity, whether the concept was already introduced, concept
id and opportunity id. The decision contains every candidate's priority, status
and reason, plus a stable trace used in tests and logs.

## Pacing defaults

`ZeroCoachingSettings` defaults, all overridable per profile:

| Setting | Default | Meaning |
| --- | ---: | --- |
| `Mode` | `Normal` | `Normal`, `Reduced`, `RequestedOnly` |
| `IntroductionsPerGame` | 2 | unsolicited introductions |
| `RetentionQuizzesPerGame` | 1 | due reviews and reinforcement |
| `MinPlayerMovesBetween` | 3 | player moves after a delivery |
| `MinSecondsBetween` | 45 | wall-clock spacing |
| `MaxQueuedUnsolicited` | 3 | bounded proposal queue |
| `SameConceptCooldownMoves` | 4 | per-concept repeat guard |

A budget is consumed only by `RecordDelivered`, which the adapter calls after the
authored content actually reached the player. A queued, suppressed, cancelled or
failed proposal does not consume an introduction or retention budget. A stale
introduction that is re-queued keeps its reservation; if it ultimately fails, the
reservation is released.

`Reduced` suppresses first exposure and application recognition, but permits
reinforcement and due review. `RequestedOnly` suppresses all unsolicited
coaching; explicit requests still work. The player can change this from the
`Coaching` selector in the right-hand panel. Settings live in
`data/zero/education-settings.json` in the editor and `user://zero/education-settings.json`
in a release; the file contains frequency only, never evidence or mastery.

## Practical reinforcement

`ZeroPracticalReinforcement` derives `StructuredExerciseRecommendation` from
persistent evidence; the observation layer does not start dialogue. Eligibility
requires an introduced concept with demonstrated verbal recall, at least two
independent `Incorrect` application attempts on the **same** registered
exercise across at least two distinct games, and all existing curriculum gates.
Only `Application` attempts in `StructuredExercise` or `ObservedGameplay` mode
count. Assisted, verbal, recognition, partial, duplicate, skipped, unknown and
same-game evidence do not. The default thresholds are configurable; a later
independent application success clears the recommendation. The adapter routes
the selected recommendation into the existing lesson controller, so exercise
completion records application evidence and never awards verbal recall.

## Bounded dismissal adaptation

`ZeroReceptivenessStore` keeps intentional unsolicited-lesson dismissals in a
separate per-profile `dismissal-events.json`. Event ids are stable and duplicate
recording is idempotent. The default policy adapts after two dismissals in a
three-game window and recovers after two games. The adapter feeds recent
repeated dismissal into the existing `PlayerRecentlyDismissed` gate; explicit
requests bypass it. This is a temporary reception adaptation, not a player
trait: it never writes introduction/recall/application evidence, ratings or
coaching settings. Only the player's `Dismiss lesson` press records an event,
and only while the lesson state is still interactive: the control is hidden and
the recording action is refused once the lesson is `Complete` or `Deferred`.
A windowed disposable-profile check logged the actual button state changing from
`visible=True` at `ExerciseAwaiting` to `visible=False` at both terminal nodes and
left no `dismissal-events.json` in either profile. Board revision, shutdown,
provider failure, interruption, debug automation, lesson suspension and explicit
requests do not record dismissals.

## Integration rules

`GameRoot.Curriculum.cs` is the only adapter:

- `OnBoardChanged` observes the committed move and records natural application
  evidence. Hanging-piece evidence requires a complete favorable capture check;
  fork evidence requires the bounded reply check; castling requires the
  referee's `MoveOutcome.IsCastle`.
- Candidates are queued, not taught. `TickCurriculum` selects only when it is
  the player's turn, the interaction channel is idle, no lesson is pending and
  the pacing state allows it.
- The intro is revision-bound. If an opponent reply arrives during delivery, the
  lesson is re-queued at the new revision; the budget reservation is retained.
- A due review is proposed with a position-independent opportunity and must pass
  the same selector. It is not started immediately after the introduction;
  retention starts at a new game boundary.
- `TryHandleEducationRequest` recognizes an explicit concept request in chat.
  It can replay an authored introduction for an introduced concept without
  writing a second introduction receipt.
- The existing `ZeroLessonController`, checkpoint store and exercise grader are
  reused. This layer never writes a second lesson or mastery store.

## Knowledge projection

`ZeroConceptKnowledge` keeps four dimensions separate:

- recognition (choice/recognition evidence);
- application (structured exercise or observed gameplay);
- retention (qualified independent verbal recall);
- declarative understanding.

Natural gameplay application is recorded with
`ZeroConceptEvidenceMode.ObservedGameplay` and `EvidenceKind.Application`; it can
improve the application projection but cannot award verbal recall. A correct
castling or fork can be evidence of behaviour without claiming the player can
explain it.

## Debug and automated checks

Debug builds expose the curriculum status in the education panel: introduced
concepts, pending intro, candidate count, coaching mode, strict state, budgets,
last trace and the disposable-profile marker. `CAISSA_ZERO_CONCEPT` chooses the
debug fixture focus; `CAISSA_ZERO_COACHING=normal|reduced|requested-only`
overrides frequency for a run without saving it. `CAISSA_ZERO_STRICT=1` enters a
debug strict-assessment context for the current unresolved decision: Hint,
Evaluation and Last Move requests are withheld and explicit concept requests are
deferred; a committed player move clears the boundary so retrospective teaching
is eligible. `CAISSA_ZERO_STRICT_HINT=1`
sends the real `Hint` request before the first `CAISSA_ZERO_AUTO_MOVE` trigger to
exercise that refusal; `CAISSA_ZERO_STRICT_ASK=evaluation,last-move` sends those
real request paths. `CAISSA_ZERO_AUTOPILOT=concept|practical|restart-quiz|restart-answer`
drives the real chat/answer or checkpoint path for acceptance;
`CAISSA_ZERO_AUTOPILOT_ANSWER=wrong` makes the practical driver submit a legal
wrong exercise move, which exercises the `Deferred` terminal path. Debug builds
also log `education-dismiss-control` whenever the actual dismissal button's
`Visible` value or lesson node changes. `CAISSA_ZERO_INTRO_BUDGET`
overrides the per-game introduction budget and `CAISSA_ZERO_AUTO_REQUEST` submits
a player-style explicit request after a scripted move. `CAISSA_ZERO_SEED_PRACTICAL`
and `CAISSA_ZERO_SEED_QUIZ` write only historical ledger evidence, never the
recommendation or quiz answer. Release builds ignore all of them.

## Tests

`tests/Caissa.Core.Tests/ZeroCurriculumTests.cs` covers:

- exactly four concepts, required beat roles and cue/pose registration;
- every fixture and exercise answer against the referee;
- castling/hanging/fork detectors, including neutralized forks and defended
  captures;
- competing observations, hard gates, duplicate/expired/consumed candidates;
- priority, mode, budget, cooldown and explicit-request pacing;
- `ObservedGameplay` never awarding verbal recall;
- settings round-trip and old en passant records surviving the catalog extension;
- practical recommendation exclusions, distinct-game threshold, stable id and
  success clearing;
- dismissal persistence, duplicate rejection, profile isolation, bounded
  recovery and explicit-request bypass.

## Non-goals

Phase 5.2 does not add a fifth concept, opening theory, tablebases, arbitrary
model lessons, psychological profiling, a semantic extractor, or model-owned
mastery. The model never selects the curriculum.
