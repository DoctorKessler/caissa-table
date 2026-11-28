# Zero lore and knowledge archive

Status: **lore ingested and organized** (2026-11-26). The authored lore bible is
archived verbatim; the canon digest, Zero bio, fact ledger and memory archive are
populated.
Owner: the project author and the narrative backend. Zero and the language model
never write to this archive.

This archive is the project's source of truth for the story behind Zero. It
separates the story itself from the reviewed canon and from the small,
phase-gated packet Zero is allowed to receive.

The project owner supplied Uncle Rad's streamer identity, interests and
friendship with Coty on 2026-11-27. These are contact-phase facts `rad-001`
through `rad-006`; the existing disclosure task still controls when they enter
the model's audible fact packet. `ZeroNarrativeMoments` provides a small set of
text-only game-count musings and fact-gated disclosure beats.

On 2026-11-27 the supplied `PIECE_BETWEEN_WORLDS_COMPLETE_LORE_BIBLE (1).md`
was compared line by line with `story.md`: the bible text is already present,
with the project wrapper and the separately supplied Uncle Rad author additions.
The in-game Journal uses reviewed sections unlocked by completed authored delivery
receipts. Old transcripts remain intact but do not prove a delivery; eligible
completed lesson records migrate only when their game record can be verified. `ZeroNarrativeMoments.AnswerLoreQuestion` provides
limited fact-gated model-free answers for selected topics.

## Contents

| Path | Role |
| --- | --- |
| `story.md` | Verbatim story and author notes. The authority for everything else. |
| `canon.md` | Reviewed digest: premise, world, Zero, cast, rules, chronology, glossary. |
| `zero.md` | Zero's canon character sheet, protected memory nucleus and secret boundaries. |
| `facts.json` | Atomic canonical facts with stable ids, source references and phase gates. |
| `narrative-beat-sheet.md` | Owner-supplied campaign beat proposals and reveal constraints. |
| `chess-sources/` | Owner-provided essential and advanced chess reference sheets. |
| `chess-knowledge.json` | Generated, searchable general chess passages; never current-board evidence. |
| `personality.md` | Authored voice, relationship, narrative behavior and commentary constraints. |
| `opening.json` | The 13-beat introduction, including two text-only bank lines, with stable IDs and semantic cues. |
| `opening.md` | Human-readable performance script kept in sync with `opening.json`. |
| `commentary.md` | Chess commentary selection bank with explicit backend evidence gates. |
| `reactions.json` | Short authored reactions with triggers, gates and clip ids. |
| `scripted-lines.json` | Fixed model-free fallback lines and their stable clip ids. |
| `voice-pack.md` | Authoring and pose-resolution guide for the voice pack. |
| `voice-manifest.json` | Generated candidate/approved clip manifest with voice, model, configuration, path, duration and text hash. |
| `memories/` | Game-owned episodic memory protocol and empty log; never canon facts. |
| `knowledge.md` | How facts become `ZeroCanonFacts`; what Zero knows and what the player may hear. |
| `open-questions.md` | Gaps, contradictions and author decisions that must not be guessed. |

The runtime copies under `game/godot/assets/zero/` are generated from
`opening.json`, `reactions.json` and `scripted-lines.json` by
`scripts/sync_zero_runtime_data.py`; that script resolves poses and runtime gate
fields for the first two and copies the scripted lines verbatim. It never invents
dialogue text. `docs/PHASE4_5_REPORT.md` records the Phase 4.5 integration,
candidate voice status and remaining manual checks.

`docs/zero-phase0-audit.md` documents the consuming contracts, and
`src/Caissa.Core/Zero/ObservationSnapshot.cs` defines `ZeroLoreFact` and
`ZeroCanonFacts`. `src/Caissa.Core/Zero/ZeroCanonCompiler.cs` compiles the
ledger into a phase-scoped packet; `ZeroNarrativeBackend` calls it for the
current training phase.

## Rules

1. **The story is authority.** `canon.md` is a digest and must cite the story.
   When the story is silent, record the gap in `open-questions.md`; do not fill
   it with invented lore.
2. **Preserve the source verbatim.** `story.md` is not edited for style. Author
   corrections are appended as dated notes, never silently substituted.
3. **One fact per entry.** A fact is one atomic, checkable statement with a
   stable id. Do not bundle several claims into one entry.
4. **Ids never change and are never reused.** Retire a superseded fact with
   `status: "retired"` and a reason; do not delete it or renumber the ledger.
5. **Visibility is authored, not inferred by the model.** Every fact records
   when Zero knows it and when the player may hear it. A fact Zero knows but may
   not yet reveal becomes a forbidden spoiler id.
6. **The archive is not the prompt.** Only a bounded packet derived for the
   current narrative phase is sent to Zero. The model never receives the whole
   archive.
7. **No AI writes.** Zero may discuss a fact only after the backend supplies it.
   It cannot add facts, unlock lore, change a disclosure phase or persist a
   speculative claim.
8. **No fixture is production canon.** The sample canon in
   `tests/fixtures/zero/observation_sample.json` is synthetic contract data.
9. **Canon and memory are separate.** A gameplay episode recorded in `memories/`
   never becomes a canon fact, unlock or disclosure gate by existing.
10. **The voice pack is authored interpretation, not new canon.** Lines in
    `opening.*`, `commentary.md` and `reactions.json` must stay within the facts
    and gates already in this archive. A memorable line does not create a fact.

## Story intake workflow

1. Save the full story in `story.md` with its title, provenance and date.
2. Read it once without extracting, then list named characters, factions,
   places, terms, rules and chronology in `canon.md`.
3. Add atomic facts to `facts.json`, each citing a story section or line.
4. Set `zero_knows_from` and `player_may_hear_from` for every fact.
5. Record every contradiction, ambiguity and deliberate mystery in
   `open-questions.md`; resolve it with the author before marking canon.
6. Review the digest and the visibility gates together. Only then mark entries
   `status: "canon"` and raise the ledger revision.
7. `ZeroCanonCompiler` turns the canon entries visible in the current phase into
   `ZeroCanonFacts`; backend-only facts are returned separately and never enter
   the model packet.

## Fact entry schema

The ledger's top-level `canon` object supplies the fields Zero receives in every
phase. These must be safe for Zero to say at `contact`; late revelations belong
in gated facts, never here:

```json
{
  "identity": "<who Zero is>",
  "role": "<what Zero does>",
  "motivation": "<what Zero wants now>",
  "source_refs": ["lore/zero/story.md#<heading-anchor>"]
}
```

`source_refs` follows the same non-empty, unique, repository-relative rules as a
fact's source references. The fields are required and cannot be blank.

The ledger also stores atomic facts separately from the readable digest.
Illustrative shape only — this is not a canon entry:

```json
{
  "fact_id": "fact-001",
  "text": "<one atomic statement>",
  "status": "draft",
  "zero_knows_from": "contact",
  "player_may_hear_from": "baseline",
  "reveal_milestone": null,
  "source_refs": ["lore/zero/story.md#<heading-anchor>"],
  "notes": ""
}
```

- `fact_id` matches `[a-z0-9][a-z0-9_-]{0,63}` and is never reused.
- `status` is `draft`, `canon` or `retired`; only `canon` enters runtime.
- `zero_knows_from` is a narrative phase, or `null` if Zero never learns it.
- `player_may_hear_from` is a phase, or `null` if it is never disclosed. It
  cannot precede `zero_knows_from`, and it must be `null` when Zero never knows
  the fact.
- `source_refs` is a non-empty, unique list of repository-relative Markdown
  paths under `lore/zero`, each optionally followed by `#anchor` for a heading.
  For example: `lore/zero/story.md#the-world`.
- `reveal_milestone`, when present, is a stable id or `null` for a milestone the
  narrative backend must have unlocked before disclosure. The id must be named
  by an active canon fact with a player gate; `RecordMilestone` records it.
- `notes` is an optional string for editorial context; it is never supplied to
  Zero.

While the ledger status is `awaiting_story`, `facts` must stay empty. Once the
story is ingested, set the status to `active` before adding draft facts.

Validate the archive after every edit:

```bash
./.venv/Scripts/python.exe scripts/validate_zero_lore.py
./.venv/Scripts/python.exe scripts/validate_zero_lore.py --json
./.venv/Scripts/python.exe -m pytest tests/test_zero_lore.py -q
```

The validator checks schema, ids, phases, source references and visibility
order. It does not judge whether a fact is true or belongs to the story.

## Story authority

The authored lore bible in `story.md` supersedes the earlier design-spec premise.
Where the bible and older design notes differ, the bible governs. The old
provisional premise remains only in git history and must not be used as canon.

`canon.md` is the digested world and cast reference. `zero.md` is Zero's
character sheet. `facts.json` is the atomic, phase-gated ledger. `memories/` is
for gameplay episodes, never canon facts. The five narrative phases now describe
the **30-game training iteration** (`contact` → `baseline` → `coaching` →
`pressure` → `final_assessment`). Zero knows some withheld facts but does not
initially know the v2.2 metagame, shared origins, or hidden filter. Tournament,
King, sacrifice and ending facts remain deferred until later authored gates.

## Current state

| Field | Value |
| --- | --- |
| Story received | Yes — cleaned *Piece Between Worlds — Complete Lore Bible* v2.2 (2026-11-27); original redline remains in the user attachment |
| Canon digest | Populated: premise, cosmic order, tournament, Coty, Chich, Zero, King, variants, campaign, endings, chronology |
| Ledger facts | 54 entries at revision 7: 49 canon, 3 working-rule drafts and 2 retired; 44 canon Zero-known, 5 backend-only |
| Zero bio | `zero.md` |
| Memory archive | `memories/` — empty until the first session |
| Validator | `scripts/validate_zero_lore.py` (focused tests: `tests/test_zero_lore.py`) |
| Memory validator | `scripts/validate_zero_memories.py` (focused tests: `tests/test_zero_memories.py`) |
| Compiler | `src/Caissa.Core/Zero/ZeroCanonCompiler.cs` (focused tests: `tests/Caissa.Core.Tests/ZeroCanonCompilerTests.cs`) |
| Narrative backend | `src/Caissa.Core/Zero/ZeroNarrativeBackend.cs` (focused tests: `tests/Caissa.Core.Tests/ZeroNarrativeBackendTests.cs`) |
| Zero chat | `src/Caissa.Core/Zero/ZeroChatClient.cs` (focused tests: `tests/Caissa.Core.Tests/ZeroChatTests.cs`) |
| Disclosure track | `src/Caissa.Core/Zero/ZeroDisclosure.cs` (focused tests: `tests/Caissa.Core.Tests/ZeroDisclosureTests.cs`) |
| Narrative phase | `contact` at 0 completed games; `ZeroNarrativeBackend` advances from the persisted count |
| Training iteration | `ZeroTrainingIteration`: 30 games; `contact` 0, `baseline` 1–5, `coaching` 6–20, `pressure` 21–29, `final_assessment` 30 |
| Training state | `caissa/zero-training/v3`: games completed, last match, W/D/L, baseline/pressure result blocks, task position, interaction counters and satisfied disclosure milestones; v1/v2 files are read and migrated on the next write |
| Disclosure tasks | Five ordered tasks are retained in the save format; the first four can be completed during the prologue. The reserved final insight is not required and is unavailable after the game-30 ending. |
| Final assessment | `src/Caissa.Core/Zero/ZeroFinalAssessment.cs`: typed `caissa/zero-final-assessment/v1` with skill/growth grades and a deterministic report to Coty; derived after 30 games, with conversation task progress reported separately |
| Voice pack | `opening.json` (13 beats, including two text-only bank lines), `commentary.md` (gated reference library), `reactions.json` (20 short reactions), `personality.md` (voice rules) and `voice-pack.md` (pose/clip guide) |
| Next action | Design and review later campaign evidence, access gates and authored voice events before implementing them. Do not generate authored TTS until requested. |
