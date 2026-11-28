# Zero advanced curriculum amendment: baseline audit

Status: audit and implementation plan, 2026-11-28. No production concept,
runtime source, save, voice asset or player ledger was changed for this audit.
The owner-provided amendment is the governing scope for this review, not an
authorization to activate the proposed curriculum.

Sources inspected:

- `D:/Downloads/ZERO_ADVANCED_CURRICULUM_AND_RECALL_GATES.md`, SHA-256
  `5fcf0f790750c40067a8e8eb42a9084acd29c416995d5fa4dccc71c992cb80e0`.
- `D:/Downloads/PIECE_BETWEEN_WORLDS_ZERO_PROLOGUE_DIALOGUE_BANK.md`, SHA-256
  `c3d616ab0c9d1f320934e0bb03d77e6dc09dd3811894c9e3b73d13ebbbdf1919`.

## Baseline and existing safeguards

`ZeroConceptCatalog.All` contains exactly `rule.en_passant`, `rule.castling`,
`tactic.hanging_piece` and `tactic.fork`. The Phase 5.2 report records Phase 5.3
as not started. There is no evidence in the inspected registry that the
amendment's proposed advanced concepts have been activated.

The existing system has separate lesson, curriculum, ledger and presentation
authorities. It persists the lesson checkpoint including contamination, grades
with deterministic criteria, stores attempt provenance, distinguishes verbal
recall, recognition and application, restricts strict-assessment disclosure,
and revalidates queued introduction opportunities. The practical reinforcement
producer requires an introduction, qualified verbal recall, and independent
application failures of the same registered exercise in at least two games; a
subsequent independent application success clears the recommendation. These
are implementation observations, not a claim that every boundary is complete.

## Confirmed gaps

1. **Contaminated recall can be credited and praised.**
   `GameRoot.Lessons.cs` passes `!state.RecallContaminated` to
   `ZeroLessonFlow.ApplyAnswer`, whose controller correctly refuses independent
   credit. The UI then calls `ZeroLessonFlow.ToAttemptResult(grade.Result,
   assisted)` and `ZeroConceptLedger.RecordAttempt`, which infer independence
   from result and board assistance alone. They do not receive the controller's
   independent-credit decision. `SelectBeat` likewise sees only `assisted` and
   can choose the independent confirmation. An isolated scratch program using
   an introduced, due en-passant concept and a contaminated correct answer
   produced `grade=Correct controller_credit=False
   feedback=en-passant.confirm ledger_recall=RecallDemonstrated`. The scratch
   ledger was in the OS temporary directory; no player save was opened.
2. **Lexical matching accepts uncertain or quoted answers.**
   `ZeroConceptGrader.Grade` searches for configured substrings and known
   contradiction phrases; it does not establish whether a phrase is asserted,
   quoted, negated or posed as a question. The isolated probe graded
   `I don't know whether one piece means a fork or why you can't answer both.`
   as `Correct`. Existing contradiction lists catch some explicit negations,
   not all forms. Other natural paraphrases can remain ambiguous; that is safer
   than inventing meaning but needs a neutral clarification path.
3. **Question identity is not independently verified by the ledger.**
   The UI checks that a current lesson question and matching concept/rubric
   exist, and checkpoints contain a question hash. `RecordAttempt` requires a
   nonempty question ID but does not itself prove that it is the active
   registered question or matches a question-specific rubric. That becomes a
   significant boundary before additional questions share a concept.
4. **Delivery revalidation is not yet comprehensive immediately before
   exposure.** `RevalidateQueuedOpportunity` checks profile, active concept,
   applicable position, current assistance and receptiveness before starting
   the introduction. The coordinator's subsequent `EnsureCurrent` checks
   session and, where requested, board revision. It is not a general second
   check of concept revision, rubric, lesson state and permission immediately
   before text/audio/pose exposure. The authored-lesson response validator also
   intentionally exempts verified catalog lessons from model tactic-name
   checks, so upstream authorization must remain authoritative.
5. **The reference index is not a curriculum registry.** The selected
   `PROLOGUE_CHESS_REFERENCE.md` entries are queryable as general LLM reference
   material. They do not register concepts or produce lesson/recall receipts.
   The conversation and assistance paths still need an explicit end-to-end
   audit to prove an unregistered reference cannot leak a restricted tactic at
   every assistance level; the existence of an index is not such proof.
6. **Two metadata details need migration-aware cleanup later.** The legacy story
   ID `p05_training_purpose` now contains the bank's `EP-ASSESS-01` wording;
   changing its stored ID without an alias would replay lines on existing saves.
   The en-passant criterion description in `ZeroConceptCatalog` still says the
   pawn is taken on the passed-over square; the recently corrected feedback
   correctly distinguishes the capturing pawn's landing square from the
   removed pawn's square. Neither issue authorizes editing assets in this audit.

## Bank classification

All 214 bank utterances were inventoried by stable family. These are default
classifications, not blanket approval: each line still needs its own claim,
spoiler, assistance, context and exposure review.

| Family | Count | Classification and boundary |
| --- | ---: | --- |
| EP-INTRO, EP-HIST, EP-ASSESS | 30 | Relationship and assessment conversation. Questions and specific personal claims need their stated context; assessment language cannot certify skill. |
| EP-FUND, EP-RULE | 23 | General chess explanations; registered lessons only when explicitly mapped to one of the four existing concepts and delivered by its controller. |
| GEN-PRAISE, GEN-BANTER, GEN-THINK | 34 | Evidence- and assessment-dependent reactions or prompts. Do not randomly infer motives, mistakes, threats or progress. |
| LP-TACT, LP-STRAT | 26 | General educational candidates or inactive draft lessons. A definition is not a registered concept or proof of a live tactic. |
| LP-PHIL, LP-MEM, LP-BOND, LP-EXIT | 46 | Conversation candidates; screen educational implications and factual/memory prerequisites individually. Wider-campaign transition lines remain deferred for the current release. |
| KN-FORK, KN-PIN, KN-PROPH, KN-TEMPO, KN-STALE, KN-EP, KN-OPP, KN-ZUG | 32 | Draft four-part lesson/assessment sets. Fork and en passant already have different registered rubrics; the bank does not replace them. All other sets stay inactive. |
| RECALL-MISS, RECALL-PASS | 13 | Assessment-dependent feedback, only after the appropriate authoritative grade and independence decision. |
| RARE-EMO | 10 | Optional one-time relationship/philosophical candidates, subject to rapport, context and spoiler review. |

## Recommended implementation order

Follow-up: the first boundary fix has now been implemented. New verbal attempts
carry explicit independent eligibility, practice confirmations use the existing
assisted beat, and recorded feedback/assistance exposure survives checkpoint
reload. Historical records are unchanged. The lexical grader, question binding,
complete side-branch exposure classification and final delivery revalidation
remain open. A subsequent grader fix covers the reproduced uncertain fork
answer and adds neutral text-only clarification. It does not prove complete
semantic understanding or eliminate every possible contradiction.

1. Repair the shared controller-to-ledger boundary: preserve content correctness
   separately from independent eligibility and answer exposure; propagate the
   decision into the durable attempt and choose practice feedback when
   contaminated. Preserve old ledgers and checkpoints; do not retroactively
   rewrite or revoke prior evidence without a separately reviewed migration.
   Add integration tests for partial/correct, branch/correct, restart/correct,
   actually delivered help, undelivered queued help, and idempotent replay.
2. Harden the four current question rubrics and evaluator against uncertainty,
   quotation, negation and whole-answer contradictions. When meaning cannot be
   verified, use neutral clarification rather than false correct or false wrong.
   Keep current registered question scope and existing four concepts; do not
   let a model award credit.
3. Bind attempts and resume checkpoints to the exact registered question and
   rubric; revalidate profile, revision, state, assistance and opportunity
   immediately before exposure. Exercise regression cases for queued state
   changes and strict assessment, including the LLM reference path.
4. Only after these gates pass, prepare one proposed advanced concept with a
   reviewed definition, prerequisite evidence, vetted fixtures, a question-
   specific rubric, delivery mappings, migration plan and tests. Activation is
   a separately approved curriculum expansion. Do not infer it from this audit.

## Validation performed

The focused existing C# suites for concept, curriculum, Phase 5.2 verification
and closure passed: 63 tests. Two additional isolated scratch probes reproduced
the confirmed issues above. The scratch probes did not run a full Godot UI or
model/voice service and do not prove real-player frequency. No new TTS was
generated, and no new concept or player data was registered.
