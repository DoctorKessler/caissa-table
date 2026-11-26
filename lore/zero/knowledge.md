# Zero — knowledge and disclosure model

This file defines how the archive becomes the small canon packet Zero receives.
It does not contain story facts; those live in `facts.json`.

## Two separate questions

Every fact answers both:

1. **When does Zero know it?** `zero_knows_from` — the first narrative phase in
   which the fact may be supplied to Zero. `null` means Zero never learns it.
2. **When may the player hear it?** `player_may_hear_from` — the first phase in
   which Zero may state or confirm it. `null` means never. It cannot precede
   `zero_knows_from`, and it must be `null` when Zero never knows the fact.

Zero may know more than he is allowed to say. A known fact whose player gate has
not opened is listed in `forbidden_spoiler_ids`.

`player_may_hear_from` is permission, not proof of disclosure. Actual disclosure
is a game-owned milestone; `ZeroNarrativeBackend.RecordMilestone` persists the
satisfied `reveal_milestone` ids and passes them to `ZeroCanonCompiler`. Phase
alone must not be treated as player knowledge.

The Zero chat is a direct consumer of this packet. `ZeroChatClient` sends only
facts with `player_may_hear = true` **and** unlocked by the current disclosure
task, plus the safe canon header, the current task, bounded referee facts and a
sanitized current-game observation (including FEN, move history, legal moves, UI
events and an optional Stockfish assessment). It never serializes
`forbidden_spoiler_ids` or the text of a locked fact; a question about a locked
topic can be refused but not confirmed. The chat cannot write canon or edit a
task, but a game-classified reflection or insight request can complete a
game-owned task; that is the only narrative unlock from conversation.

## Disclosure tasks

Phase permission alone does not hand the player the lore. The player must
complete five ordered, game-owned tasks. Each task is either a reflection (a
substantive statement, not a question) or an insight request, and each has a
minimum completed-game count:

| Task | Phase | Gate | Type | Built-in requirement |
| --- | --- | --- | --- | --- |
| `contact-confide` | `contact` | 0 games | reflection | Tell Zero why chess matters to you |
| `baseline-notice` | `baseline` | 2 games | reflection | Finish another game and say what you noticed |
| `coaching-insight` | `coaching` | 7 games | insight | Finish another game and ask for an insight |
| `pressure-notice` | `pressure` | 22 games | reflection | Finish another game and say what you noticed under pressure |
| `final-assessment` | `final_assessment` | 30 games | insight | Ask for the final assessment and what Zero may say about the world |

Completing a task opens the lore whose `player_may_hear_from` is at or before
that task's phase. The next task is displayed but remains locked until its game
threshold. A reflection must be at least 20 characters and four words and must
not be a question; an insight request is classified by the game's deterministic
keyword classifier. The model never decides whether a task is complete.

The final task opens every fact that revision 4 makes audible in this 30-game
iteration, including the public cosmic framework, Board basics, variants and
Coty's public selection rationale. Facts whose `player_may_hear_from` is `null`
(the future-Coty, defeat, King and Ending III material) remain forbidden even at
final assessment; a later story iteration must re-gate them. Zero can explain
the world only from what the ledger has opened.

The final assessment itself is a game-owned typed artifact, not a fact. Once the
thirty games and all five tasks are complete, `ZeroFinalAssessment` records a
skill grade (overall score), a growth grade (baseline games 1-5 against pressure
games 21-29) and a deterministic report back to Coty. The artifact is derived
from the saved result blocks and interaction counters; it is not written to
`memories/` and does not become canon.

## Narrative phases

The phases now describe the **30-game training iteration**, not the full
campaign. Zero meets Chich, trains and grades him over thirty games, and reports
the final assessment back to Coty. The tournament, the King and the endings are
outside this iteration. The `canon` header's thirty-game/report framing is this
test iteration's mission, not a new story fact; the bible's long-term mission
remains preparing Earth's representative for the tournament.

The gates in `facts.json` are an editorial mapping to that iteration, not a new
canon claim; they await author review. `ZeroTrainingIteration` in
`src/Caissa.Core/Zero/ZeroTrainingIteration.cs` owns the game schedule. Counts
below are active canon facts first audible in that phase, not a cumulative
total.

| Phase | Games completed | Design purpose | Facts first audible |
| --- | --- | --- | --- |
| `contact` | 0 | First meeting and the 30-game training plan | 6 |
| `baseline` | 1–5 | Calibration block; establish Chich's starting grade | 9 |
| `coaching` | 6–20 | Coached block; formative grades, drills and corrective feedback | 3 |
| `pressure` | 21–29 | Harder, less-assisted block; check that the coaching transfers | 2 |
| `final_assessment` | 30 | Final graded assessment and report back to Coty | 1 |

Those counts include active canon facts only. Three working-rule entries are
draft and never enter runtime: `prophylaxis-002` (Board mediation), `zero-011`
(filter anomalies) and `zero-012` (protected nucleus). Two retired entries
(`stakes-002`, `zero-008`) preserve the pre-merge history and never enter
runtime. One further canon fact (`king-003`, the King's fear of an unworthy
successor) is backend-only: Zero never receives it, so it has no player gate.
The narrative reveals it through the King in the finale.

Zero still knows the whole lore. Every active fact except `king-003` has
`zero_knows_from: contact`; the training iteration withholds player disclosure,
not Zero's knowledge. Sixteen known canon facts keep `player_may_hear_from: null`
for this iteration: the defeat stakes (`stakes-001`, `stakes-003`,
`stakes-004`), the Cosmic Board Weave (`board-003`), Prophylaxis
(`prophylaxis-001`), the one-chance and temporal-intervention material
(`chance-001` to `chance-004`), Future Coty's doomed timeline and repeated
trials (`coty-002`, `coty-004`), Coty's sacrifice reason (`coty-006`), the King
and his game (`zero-007`, `king-001`, `king-002`) and Zero's unknown third path
(`zero-009`). A later story iteration must re-gate them; `null` means never
audible in this revision.

## Fact states

- `draft` — extracted from the story but not yet reviewed with the author.
- `canon` — reviewed and authoritative for the current ledger revision.
- `retired` — superseded; retained for history and never reused.

Only `canon` facts may enter a runtime packet. Draft and retired entries remain
archive-only.

## Compiling a packet

Before compiling, run `./.venv/Scripts/python.exe scripts/validate_zero_lore.py`.
It rejects malformed ids, phases, source references and visibility order; it
does not judge whether a fact is true.

`ZeroCanonCompiler` implements the deterministic pass for current phase `p`:

1. Order the five phases; find the index of `p`.
2. Select facts with `status: "canon"` and
   `index(zero_knows_from) <= index(p)`.
3. Return canon facts with `zero_knows_from: null` as `BackendOnlyFacts`; they
   never enter `ZeroCanonFacts`.
4. A fact is currently audible when `player_may_hear_from` is not null, its phase
   index is `<= index(p)`, and its `reveal_milestone` (if any) is satisfied. The
   caller passes the satisfied milestone ids to `Compile`; the narrative backend
   supplies the persisted set and rejects undeclared ids.
5. Set `player_may_hear` to that audible value for each selected fact.
6. Set `forbidden_spoiler_ids` to the selected fact ids that are not audible.
7. Supply `phase`, the ledger's `canon` header (`identity`, `role`,
   `motivation`), the selected facts, and the forbidden ids as
   `ZeroCanonFacts`.
8. Validate the packet with `ObservationSnapshot.Validate()` before it can reach
   Zero. Locked facts must never appear as audible; unknown facts must not appear
   at all.

Revision 4 has no non-null `reveal_milestone` values, so phase gates currently
decide every audible fact. The backend path is covered by focused tests with a
synthetic ledger; add a milestone id only when a fact needs player-encounter
state beyond its phase gate. A persisted milestone that the current ledger no
longer declares is pruned on load; `RecordMilestone` still rejects new unknown
ids.

The ledger's `canon` header supplies `identity`, `role` and `motivation` in every
packet, so those fields must be safe for Zero to discuss. Secret identities,
hidden motives and late-story revelations belong in gated facts, never in those
three fields.

## Prompt and answer policy

- A direct player question does not unlock a fact. It can complete an insight
task only when that task is the current gate. If the answer is still gated, Zero
acknowledges the question without confirming or denying the secret and names
the current task.
- A reflection is a substantive statement, not a question; it completes only a
  reflection task, and only after that task's game threshold.
- Zero must not imply that he knows a fact he was not supplied.
- The model may paraphrase an audible fact but may not add tournament rules,
  participants, losses, prior conversations or outcomes.
- Contradictory drafts stay out of runtime until the author resolves them in
  `open-questions.md`.
- Every runtime packet is logged with its phase, ledger revision, task id, unlocked
phase and fact ids so a line can be traced back to the exact disclosure state and
interaction counter state.

## Spoiler-sensitive gates

The audit of the 41 active facts (plus two retired history entries) checked the
danger zones explicitly for the training iteration:

| Sensitive material | Fact(s) | Gate | Audit result |
| --- | --- | --- | --- |
| Defeat consequences | `stakes-001`, `stakes-003`, `stakes-004` | `null` | Deferred; the training iteration never reveals what losing does. |
| Cosmic Board Weave | `board-003` | `null` | Deferred; only the public Board basics (`board-001`, `board-002`) open at `pressure`. |
| Prophylaxis | `prophylaxis-001` | `null` | Deferred; the horror material is not part of training. |
| One chance and illicit trips | `chance-001` to `chance-004` | `null` | Deferred; no temporal-intervention reveal before the tournament iteration. |
| Future Coty and repeated trials | `coty-002`, `coty-004` | `null` | Deferred; the doomed future and prior candidates stay hidden. |
| Coty's sacrifice reason | `coty-006` | `null` | Deferred. `coty-005` at `final_assessment` covers only the public selection traits. |
| The King and his game | `zero-007`, `king-001`, `king-002` | `null` | Deferred; Zero knows, but this iteration must not leak the finale. |
| King's custodial fear | `king-003` | `null` | Backend-only; never supplied to Zero, so it cannot leak. |
| Ending III | none in the runtime ledger | `null` | No runtime fact exists. The digest keeps its exact cosmology as `[PITCH]`; `zero-009` is deferred with the other final material. |

No King, sacrifice, defeat or Ending III fact is audible in this iteration. They
appear in Zero's packet with `player_may_hear: false`, and their ids are listed
in `forbidden_spoiler_ids`. The public selection rationale (`coty-005`) and the
Board basics (`board-001`, `board-002`) are the latest safe disclosures.

## Current state

The committed ledger has **43 entries at revision 4**: 41 active (38 canon, 3
working-rule drafts) and 2 retired. Of the active entries, 40 are known to Zero
from `contact` and one is backend-only. Every player gate is later than or equal
to Zero's knowledge gate.

At `contact`, the compiler supplies 37 known canon facts: 6 are audible and 31
are forbidden spoilers. At `final_assessment` it supplies the same 37 facts: 21
are audible and the 16 deferred facts above remain forbidden. `ZeroCanonCompiler`
compiles the ledger for a phase; its focused tests are in
`tests/Caissa.Core.Tests/ZeroCanonCompilerTests.cs`. `ZeroTrainingIteration` maps
0–30 completed games to those phases. `ZeroNarrativeBackend` is the runtime
consumer: it starts at `contact` with no completed games and no task completed,
so its initial chat disclosure list is empty. It persists the game count, last
match id, W/D/L, baseline/pressure result blocks, task position, task-attempt
counters, question/intent counts and satisfied milestones, then compiles the
phase packet. `GameRoot` records each
completed game with its referee result after archiving it; the ledger remains
the only source of facts. `ZeroChatClient` sends only the task-unlocked audible
facts to the chat model; the game-side transcript is ephemeral and is not a lore
store. When a new game starts, any in-flight chat reply is discarded by request
id. Milestones are sanity-checked on load and before recording, and a milestone
cannot be satisfied before its ledger player gate.

Gameplay memories are not facts. See `memories/README.md` for the separate,
append-only episodic log and its evidence/confidence rules.
