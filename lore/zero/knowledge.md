# Zero — knowledge and disclosure model

The complete v2.2 story in `story.md` and its digest in `canon.md` are
creator-facing and contain spoilers. Neither is a runtime retrieval corpus.
The runtime canon is the atomic ledger `facts.json`, compiled by
`ZeroCanonCompiler` and filtered by `ZeroNarrativeBackend` before it reaches
chat. The LLM cannot unlock facts, create canon or alter game state.

## Fact access

Each fact has separate `zero_knows_from` and `player_may_hear_from` phase
gates. A `null` knowledge gate makes the fact backend-only; a `null` player gate
keeps a known fact withheld throughout this iteration. If a fact additionally
has a `reveal_milestone`, that milestone must be recorded before disclosure.
Only `canon` facts are compiled; `draft` and `retired` facts are excluded.
The header is present in every packet and must remain safe for contact.

The chat model receives only facts that are both eligible and opened by the
game-owned disclosure task. It does not receive backend-only facts or the text
of withheld facts. Asking about a secret does not authorize an answer. Never
index the full lore bible, digest, or v2.2 redline as player-facing context.

Revision 8 contains 54 facts: 49 canon, three drafts and two retired. Of the
canon facts, 44 are Zero-known from contact; 28 of those have no player gate.
Five are backend-only. The four v2.2 creator-only entries describe the King's
origin and arrangement, champions' origins, and the developmental filter;
they are not knowledge Zero initially possesses. Later discoveries require
authored evidence, explicit character-access gates and new tests. Architect
identity and deeper motives remain unknown, not facts to invent.

## Prologue progression

The stored task track retains five ordered tasks for save compatibility:
`contact-confide` (zero games), `baseline-notice` (two), `coaching-insight`
(seven), `pressure-notice` (22), and `final-assessment` (30). The player may
complete the first four during the prologue. The game ends after the thirtieth
saved match, so the fifth task is reserved and cannot be completed in this
release. Opening a task tier is a game-owned decision, not an LLM decision.
The 30-game assessment derives from actual saved match results; it does not
depend on finishing all five conversation tasks.

The Accord, the cosmic nature of the Board, memory compression, variants,
the doomed future, individual and world defeat, the King, his arrangement and
the endings remain unavailable to the player during this prologue. The separate
conversation index stores player conversations, not canon or proof of an
unlock. Full displayed dialogue is recorded only from the version that added
the dialogue transcript onward.

## Later campaign design

V2.2 distinguishes Zero's deliberately withheld throne knowledge from facts
he has not yet recovered or inferred. Its optional investigation, decompression
and synchronized-voice ideas are not implemented by changing this ledger. A
future implementation must track provenance and verification independently
from character knowledge, voluntary withholding, conspiracy evidence and
Rebirth discovery. It must not recover permanently lost memories through chat,
award mastery through conversation, predict unspoken player speech, alter
chess results, or allow the King to disclose or initiate Rebirth.

Validate edits with `./.venv/Scripts/python.exe scripts/validate_zero_lore.py`
and run the lore and C# compiler/disclosure tests. Validation checks schema and
references, not truth or narrative quality. `open-questions.md` retains
unresolved decisions and their history.
