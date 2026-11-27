# Zero educational content (Phase 5.2)

Status: **four production concepts, fully authored and validated**. No content
is generated at runtime. The model cannot add a concept, a fact, a milestone or
a mastery result.

## Production catalog

| Concept id | Title | Category | Difficulty | Authoritative observation |
| --- | --- | --- | --- | --- |
| `rule.en_passant` | En passant | Special rule | Introductory | referee accepted an en passant capture |
| `rule.castling` | Castling | Special rule | Introductory | referee `MoveOutcome.IsCastle` |
| `tactic.hanging_piece` | Hanging pieces | Tactical awareness | Developing | complete favorable capture exchange |
| `tactic.fork` | Forks | Tactical pattern | Intermediate | legal two-target fork after bounded replies |

There are exactly four. `ZeroConceptCatalog.All` is the only production
catalog; adding a fifth concept is outside Phase 5.2.

## Authored shape

Every concept has ten authored roles:

1. introduction;
2. quiz question;
3. correction for an incorrect or contradictory answer;
4. independent confirmation;
5. assisted confirmation;
6. clarification for a partial or ambiguous answer;
7. application prompt;
8. exercise success confirmation;
9. exercise correction;
10. resume beat after a suspended lesson.

The catalog validator requires at least two correction beats, at least three
confirmation beats, an assisted-confirmation id that really is a confirmation,
and a resume id that really is a resume. Beat ids are globally unique. Every beat
has non-empty emotion, intent and pose values; the runtime checks those against
the presentation registry before enabling teaching.

The content is declarative. The lesson controller, not the concept, owns the
state transitions. The same quiz, correction, confirmation, checkpoint and
exercise paths serve all four concepts.

## Rubrics

Rubrics are bounded lexical criteria with positive aliases and explicit
contradictions. The deterministic grader returns `Correct`, `Partial`,
`Incorrect` or `Ambiguous`; it never asks a model to grade.

- All required criteria present and no contradiction: `Correct`.
- Any contradiction: `Incorrect`, regardless of other matches.
- Some required criteria present: `Partial`.
- No criterion identified: `Ambiguous`.

The castling rubric has three required safety criteria (start, crossing square,
destination), plus non-required movement facts. A natural answer such as "the
king cannot start in check, cannot cross an attacked square, and cannot finish in
check" grades correct. "I can pass through check..." is contradictory and
grades incorrect.

The en passant rubric keeps the Phase 5.1 behavior: the double step, the
passed-over square, and immediate timing. Legality supports the answer but is
not required by the quiz wording.

The hanging-piece rubric requires a favorable capture without adequate
compensation. "Every attacked piece is hanging" is contradicted. The fork rubric
requires one piece attacking two or more targets and the possibility of an
adequate defence or multiple problems; "every fork wins material" is
contradicted.

## Exercises

All exercises are graded by the existing structured grader. Legal-move
exercises use the referee's legal moves and a fixed expected UCI; single-choice
exercises have exactly one authored correct option and stable option ids. No
exercise may claim `VerbalRecall`.

| Concept | Exercises |
| --- | --- |
| En passant | legal `e5d6`; choice about immediate timing |
| Castling | legal `e1g1` and `e1c1`; blocked path; in check; through check; into check; no rights |
| Hanging | legal `d2d5`; recognition; defended recapture; illegal knight capture; count legal captures |
| Fork | knight `c4e5`; queen `d4e4`; recognition; "does every fork win"; neutralized fork |

A correct exercise records application or recognition evidence, completes the
interaction, and never awards independent verbal recall. Skipping or cancelling
records no success. While an exercise with a fixture is awaiting an answer, the
2D board shows that practice position and labels whose turn it is. Submit the
answer through chat. The live game position is restored to the board when the
exercise ends.

Exercise feedback uses the existing checkpoint store. On restart Zero replays
the registered confirmation or correction for a committed attempt and clears the
checkpoint after delivery. The replay does not grade the answer again.

## Castling

Detection uses only `MoveOutcome.IsCastle`, which `GameSession.Apply` derives from
an accepted king move of two squares. The fixture is
`r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1`. The exercise set deliberately separates
the four common errors:

- a piece occupies an intervening square;
- the king starts in check;
- the king crosses an attacked square;
- the king would finish in check;
- the right has been lost despite home-square placement.

The introduction states the rule and the three check restrictions. The quiz asks
for the three restrictions; the exercise asks for legal moves or a yes/no
judgment. The lesson does not claim castling is always best.

An opponent's castling also produces a retrospective observation, but never
counts as the player's application evidence. It can trigger the same authored
explanation at the next safe opportunity.

## Hanging pieces

`ZeroConceptObservationEngine.DetectHangingCapture` requires an accepted capture,
the pre-move legal move list, a complete bounded exchange, and
`HasVerifiedMaterialGain`. An attacked piece is not enough. A defended piece
whose recapture restores the material is not enough. The verifier is a bounded
approximation, not a strategic proof; no observation claims that the player
intended to win material.

The fixture is `4k3/8/8/3q4/8/8/3Q4/4K3 w - - 0 1`, where `d2d5` captures the
queen without an adequate recapture. The lesson says "hanging" because the
capture was verified.

## Forks

`ZeroConceptObservationEngine.DetectFork` asks
`ZeroTacticalVerifier.VerifyForkThreat` about the destination square and the
complete bounded legal-reply list. A fork is `LegalThreat` only when:

- the moved piece attacks at least two valuable targets;
- every bounded opponent reply was enumerated;
- no reply captures the forking piece;
- at least one target remains capturable after the replies.

Knight and non-knight forks use the same verifier. A geometric fork that can be
captured is not reported. The fixture is
`8/3q1k2/8/8/2N5/8/8/4K3 w - - 0 1`; `c4e5` forks the queen on d7 and the king
on f7. The lesson explicitly says that seeing two attacks is not the same as
proving material will be won.

## Assistance and evidence

- The authored introduction is teaching content, not a recommendation. It may
  name the concept it teaches; the response validator exempts exactly
  `AuthoredLessonContext` from the model-facing tactic-name gate. Free-form model
  replies still obey the full assistance-level policy.
- A lesson never exposes a legal move at `None` assistance. The exercise's
  expected answer is graded after submission, not disclosed.
- The quiz is independent recall only when it is completed unaided after the
  introduction and the contamination rules allow it. Assisted confirmation uses
  the assisted beat and never awards recall.
- Natural gameplay application is evidence of behaviour, not a claim of
  understanding. It cannot satisfy a due retention quiz.
- The exercise and the active match are separate `GameSession` instances. A
  wrong exercise move never changes the live board, history, result or rating.

## Validation

`ZeroConceptCatalog.Validate(poseIds, emotionTags, intentTags)` rejects, before
teaching is enabled:

- duplicate concept, beat or exercise ids;
- missing identity, revision, rubric, title, summary or trigger;
- missing required beat roles or feedback references;
- duplicate or empty rubric criteria and aliases;
- unknown category/difficulty/observation kinds;
- prerequisites that are missing, self-referential or cyclic;
- related concept ids that are not other registered concepts;
- malformed fixtures or an expected legal move that is not legal;
- choice exercises without exactly one correct option or with duplicate options;
- missing answers, unknown feedback beats or an exercise claiming verbal recall;
- unregistered poses, emotions or intents.

Invalid data disables education rather than enabling a partial concept. The
catalog is checked at unit-test time and again at game startup against the live
pose and cue registries.

## Not included

No fifth concept, opening theory, tablebase claim, arbitrary model-authored
lesson, semantic extraction, psychological profile, hidden mastery score or
model-selected curriculum. No visual, audio or lip-sync acceptance is claimed.
