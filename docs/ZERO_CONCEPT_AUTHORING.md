# Authoring a Zero concept

Status: **Phase 5.2 contract**. This is the checklist for adding or changing a
declarative concept. Phase 5.2 has exactly four production concepts; a change
that adds a fifth is a later phase, not an authoring shortcut.

The implementation entry points are:

- `src/Caissa.Core/Zero/ZeroConceptCatalog.cs` and
  `ZeroConceptCatalog.Tactics.cs` — definitions and validation;
- `src/Caissa.Core/Zero/ZeroConceptObservations.cs` — authoritative detectors;
- `src/Caissa.Core/Zero/ZeroTacticalVerification.cs` — chess evidence;
- `src/Caissa.Core/Zero/ZeroCurriculum.cs` — opportunities, selection, pacing;
- `src/Caissa.Core/Zero/ZeroLessonSession.cs` and
  `ZeroStructuredExercise.cs` — state machine and grading;
- `game/godot/src/GameRoot.Curriculum.cs` and `GameRoot.Lessons.cs` — integration.

## 1. Define the concept

Add a `ZeroConceptDefinition` with:

- stable `ConceptId` in `category.name` form, a positive revision, and a versioned
  rubric id;
- `Title`, `RuleSummary` and `Trigger`;
- `Category` and `Difficulty`;
- one or more supported `ObservationTypes`;
- `RelatedConceptIds` and any declared `Prerequisites`;
- a legal `FixtureFen`;
- at least the ten authored beat roles;
- explicit `AssistedConfirmationBeatId` and `ResumeBeatId`;
- exercises, each with a unique id, kind, evidence kind, feedback beat ids and a
  complete answer.

The lesson, quiz, correction, clarification, application, resume and exercise
paths are generic. Do not add a concept-specific controller, ledger or prompt.

## 2. Author the beats

Every concept needs:

| Role | Count | Purpose |
| --- | ---: | --- |
| Introduction | 1+ | teach the rule/pattern |
| Quiz | 1+ | ask for independent recall |
| Correction | 2+ | incorrect quiz and incorrect exercise |
| Confirmation | 3+ | independent, assisted and exercise success |
| Clarification | 1+ | partial or ambiguous answer |
| Application | 1+ | structured exercise prompt |
| Resume | 1 | return to the game after suspension |

Each beat needs text, a registered emotion, a registered intent and a registered
pose. The cue vocabulary comes from
`game/godot/assets/poses/zero/registry.json`; the pose list comes from
`config/zero-poses.json`. Do not invent a pose or a tag. Do not use a beat to
describe a move, evaluation or tactic that has not been verified.

Authored beats are spoken verbatim. They are not model replies. The response
validator exempts authored lesson context from the model-facing tactic-name gate,
but all other content checks still apply. Keep authored claims inside the
concept's declared rule.

## 3. Write the rubric

Use `ZeroConceptCriterion` entries with descriptions, aliases and explicit
contradictions. Required criteria determine `Correct`; contradictions produce
`Incorrect` before the required set is considered. Add natural phrasings as
aliases instead of relying on one exact sentence. A rubric is a deterministic
grader, not a semantic parser.

Test at least one natural correct answer and one contradiction per concept.
Never make an exercise whose answer is only "the model will recognize it".

## 4. Add the authoritative detector

A detector takes the committed move and referee/legal-move data. It must return
`null` unless the fact is established. It must not infer intention, read the
clock, call a model or write the ledger.

- Castling: use `MoveOutcome.IsCastle`.
- Capture evidence: use `ZeroTacticalVerifier.VerifyCapture` and require
  `HasVerifiedMaterialGain`; a bounded exchange is not a strategic proof.
- Fork evidence: use `ZeroTacticalVerifier.VerifyForkThreat` with the complete
  bounded legal-reply list; a geometric fork that can be captured is not a
  verified fork.
- Any new detector needs an explicit `ZeroConceptObservationKind`, evidence ids
  and tests for the false cases as well as the true case.

If a detector cannot prove the claim, it produces no opportunity. A missed
teaching opportunity is better than a false chess claim.

## 5. Add exercises

Use `ZeroExerciseKind.LegalMove` only when the expected move is legal in the
fixture. Use `SingleChoice` with exactly one correct option and stable option
ids. Every exercise must have a success beat, a correction beat, an evidence
kind that is not `VerbalRecall`, and a deterministic grader path. A correct
exercise is application/recognition, never verbal recall.

Keep the expected answer in the catalog, not in the UI layer. The exercise uses a
private `GameSession`; it must not touch the active match, history, result,
ratings or assistance journal.

## 5a. Curriculum eligibility and evidence classes

A concept is eligible only when its definition is registered and active, its
opportunity has evidence ids, the profile matches, prerequisites are introduced,
the position/revision is valid, the assistance and strict-assessment gates allow
it, and pacing permits it. A detector does not start a lesson. A lesson does not
start itself. The selector is the only decision point.

Use the existing evidence dimensions rather than a new mastery score:

- `ZeroConceptEvidenceKind.Recognition` for a choice or identification;
- `ZeroConceptEvidenceKind.Application` for a structured exercise or an
  observed legal move;
- `ZeroConceptEvidenceKind.VerbalRecall` only for a deterministic, unaided quiz.

`ZeroConceptEvidenceMode` records whether the evidence came from a deterministic
answer, a structured exercise or observed gameplay. Natural application uses
`ZeroApplicationContext.NaturalGameplay` and never claims intent. A concept may
only consume an `ObservationTypes` value that the catalog actually supports.

## 5b. Persistence implications

- `EnsureConcept` adds a new record without changing existing records. Never bump
  the ledger schema just to add a concept; old attempts deserialize with optional
  fields absent.
- An introduction is written only after the authored beat completed. Scheduling,
  a stale revision or a cancelled request is not an introduction.
- Attempts are idempotent by attempt id. A new concept revision must not rewrite
  historical evidence as if it were produced under the new rubric.
- Per-profile files are isolated. Debug runs use `debug-profile`; production
  mastery is never evidence for a debug fixture and vice versa.
- Application and recognition never become `RecallDemonstrated`. A failed
  retention assessment may mark reinforcement while preserving historical
  successful recall evidence.
- Frequency preferences are stored separately and contain no ledger data.

## 6. Validate before running

Run:

```bash
dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj
```

The catalog test covers every fixture and answer. The startup path also calls
`ZeroConceptCatalog.Validate(poseIds, emotionTags, intentTags)`. If the data is
invalid, education is disabled with a warning; the game stays playable. Never
work around validation by removing a check or passing the production pose list
without the cue tags.

## 7. Exercise it in the real scene

Debug builds only:

```bash
CAISSA_ZERO_DEBUG_PROFILE=1 \
CAISSA_ZERO_CONCEPT=<concept-id> \
CAISSA_ZERO_START_FEN='<fixture-fen>' \
CAISSA_ZERO_AUTO_MOVE=<legal-trigger-move> \
CAISSA_ZERO_AUTOPILOT=concept \
CAISSA_ZERO_VOICE=silent \
CAISSA_ZERO_DIALOGUE=scripted \
CAISSA_VOICE_CACHE=0 \
<godot-console> --headless --path game/godot --resolution 1280x820 res://scenes/Main.tscn
```

The autopilot submits answers through `OnZeroChatSubmitted` with
`ZeroAnswerOrigin.AutomatedAcceptance`; it is not a second grading path. Use the
debug buttons for a manual fixture, due quiz, exercise, replay, suspend/resume
and trace inspection. Mutating debug actions require the disposable profile.
`CAISSA_ZERO_COACHING=requested-only` verifies restraint; `normal` is the
default.

For the strict Scenario G surface, add `CAISSA_ZERO_STRICT=1`. It suppresses the
current Hint, Evaluation and Last Move requests and defers explicit concept
requests until the player commits. With `CAISSA_ZERO_STRICT_HINT=1` and
`CAISSA_ZERO_AUTO_MOVE=<trigger>`,
the probe exercises the hint refusal before the trigger; the committed move then
clears the strict boundary and the retrospective lesson can be selected. These
are debug acceptance hooks, not release behavior.

## 8. Review checklist

- [ ] Exactly one new concept, with a unique revision/rubric.
- [ ] Stable beat ids; assisted and resume ids resolve to the right roles.
- [ ] Every emotion/intent/pose exists in the live registries.
- [ ] Fixture FEN is legal; every expected legal move is in the referee list.
- [ ] Rubric accepts a natural correct answer and rejects a contradiction.
- [ ] Detector has a positive and at least two negative tests.
- [ ] Exercise cannot award verbal recall or alter the live match.
- [ ] Strict assessment withholds Hint, Evaluation and Last Move requests and
      defers an explicit lesson request until a player move is committed; the
      retrospective lesson can then be selected.
- [ ] No model-owned curriculum, mastery, milestone or chess fact.
- [ ] No new fifth-concept content in Phase 5.2.
- [ ] Build, tests, live log and release isolation were checked.
- [ ] The doc that an agent reads first was updated in the same change.

## Failure handling

A malformed definition is rejected as a whole. A failed authored delivery does
not consume an introduction budget; a stale revision is re-queued. A failed
quiz or exercise leaves the match untouched. A missing pose/cue registry
disables education instead of silently using an unregistered asset.

Do not copy a lab-only concept, a model-generated rubric or an unlicensed asset
into production. Do not edit `submission/` or the contest entry as part of
educational work.
