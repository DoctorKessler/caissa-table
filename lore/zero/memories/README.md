# Zero — gameplay memory archive

Status: **empty and ready** (2026-11-26). This is the game-owned place for
episodic memories Zero makes during play. It is not the canon fact ledger and not
a model scratchpad.

The shipped game now separately stores player chat in
`user://zero/conversation.jsonl`. This is an append-only conversation index,
not the curated episodic memory log described below. Retrieval searches the
full archive by semantic similarity after the background cache is built. If the
embedding service is unavailable, a lexical index over the newest 5,000 entries
and a bounded local-model selector provide fallback recall. These are untrusted
player statements, not verified game events. Accepted responses may be stored with the
turn but are not sent back as canon or recalled evidence. It does not unlock
lore, establish game events, or change the protected memory nucleus.

Zero does not write here directly. The narrative backend records a memory only
after the event is observed or a validated line is accepted. A language model may
propose a memory in fiction, but it cannot create, edit, unlock or delete an
entry.

## What belongs here

- A specific match, move sequence or training episode Zero witnessed.
- An observed player habit, with the evidence attached.
- A promise, choice or conversation that should persist across sessions.
- A conclusion retained after memory compression.
- An anomaly or fragment whose cause is uncertain, explicitly marked uncertain.

Canon lore belongs in `facts.json` and `canon.md`. The protected relationship
nucleus in `zero.md` is never stored as a disposable gameplay memory.

## Memory tiers

| Tier | Owner | Behaviour |
| --- | --- | --- |
| Protected nucleus | Character canon | Never compressed or discarded: Chich, Uncle Rad, Coty's trust, the mission, Zero's choice not to abandon him. |
| Canon knowledge | Narrative backend | Facts in `facts.json`; gated by phase and disclosure. |
| Episodic memory | This archive | Specific events, observations and commitments. |
| Compressed conclusion | This archive | A new entry that retains a conclusion and cites the entries or evidence it replaces. Detail may be lost. |
| Uncertain residue | This archive | A feeling, impression or unsourced fragment; never promoted to canon fact without evidence. |

## Entry schema

`memory-log.json` starts empty. Each future entry uses this shape:

```json
{
  "memory_id": "memory-0001",
  "recorded_at": "2026-11-26T12:00:00Z",
  "game_id": "game-...",
  "narrative_phase": "contact",
  "kind": "match",
  "summary": "<one bounded memory>",
  "evidence_ids": ["ui-004"],
  "position_version": 3,
  "confidence": "observed",
  "retention": "keep",
  "player_may_hear": false,
  "source": "game-owned telemetry",
  "supersedes": [],
  "notes": ""
}
```

- `memory_id` is stable and never reused.
- `recorded_at` is UTC ISO-8601; `position_version` ties the memory to a board
  state when relevant.
- `kind` is one of `match`, `training`, `player_habit`, `conversation`,
  `promise`, `discovery`, `anomaly`, `failure`, `success`.
- `confidence` is `observed`, `inferred` or `uncertain`. Only `observed` may be
  stated as fact; `inferred` and `uncertain` must be voiced as such. Disclosure
  is independent of confidence: an inferred or uncertain memory may be marked
  audible, but Zero must keep the corresponding hedge.
- `retention` is `keep`, `compress` or `discard`. Compression writes a new entry
  with `supersedes`; it never rewrites the original in place.
- `player_may_hear` is a disclosure gate, not a record that the player has heard
  it. The narrative backend owns the actual reveal.
- `evidence_ids` must refer to events or insights the game actually supplied. An
  empty list is allowed only for an internal commitment or an uncertain residue.
- `source` names the game-owned producer, never "the model".
- `notes` is editorial and is never sent to Zero.

## Retention rules

1. Append only. Never rewrite or delete a memory; supersede it with a new entry.
2. Keep evidence-bearing observations longer than impressions.
3. Compress detail, not commitments. "I promised not to abandon him" survives;
   the exact opening moves of a practice game may not. A compression may
   supersede a kept or already-compressed memory, never a discarded one.
4. A discarded memory is never player-audible and cannot be superseded; discard
   means the detail is dropped, not retained as the source of a new conclusion.
5. Mark uncertain residues as uncertain forever until independently evidenced.
6. Never let a memory become a canon fact, unlock a story gate or change a
   disclosure phase.
7. Never expose a memory to the player merely because it exists; the disclosure
   gate and the current narrative state still apply.
8. Never store a player's private inference as fact. "Revisited the knight three
   times" is evidence; "afraid of losing" is interpretation.
9. The log is not injected wholesale into a prompt. A bounded selection is
   supplied through the observation/context broker.

## Validate

Run the focused checks after every edit. The validator never writes a memory:

```bash
./.venv/Scripts/python.exe scripts/validate_zero_memories.py
./.venv/Scripts/python.exe scripts/validate_zero_memories.py --json
./.venv/Scripts/python.exe -m pytest tests/test_zero_memories.py -q
```

It checks the schema and owner, stable memory ids, UTC timestamps, evidence ids,
confidence labels, retention and `supersedes` rules, and disclosure/source
fields. It does not verify that an evidence id exists in a particular
telemetry snapshot; that remains the narrative backend's responsibility.

## Current state

No gameplay memories have been recorded. `memory-log.json` is at revision 0 with
an empty `entries` array, and `scripts/validate_zero_memories.py` validates it
with focused tests in `tests/test_zero_memories.py`. The first session creates
`memory-0001`; it does not alter `facts.json`.
