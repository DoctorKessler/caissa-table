# Phase 5.1 — teaching-level disclosure integrity

Status: **implemented for the teaching-level boundary defined in the supplied
Phase 5.1 directive.** The supplied directive ends mid-sentence after “Defer the
educational event until…”. Tactical verification, concept knowledge, retention
and branching lessons therefore remain outside this change; nothing here claims
that the complete Phase 5.1 objective is finished.

The implementation preserves the Phase 4.5/Phase 5 authority split: the game
selects the level, the backend filters structured facts and composes safe
authored guidance, and the LLM only supplies delivery and conversational
interpretation.

## Six levels and their contracts

`ZeroTeachingDisclosure.Contract(level)` returns a deterministic
`ZeroTeachingContract`. Unknown enum values receive observation-only access
rather than widening disclosure.

| Level | May disclose | Must not disclose |
| --- | --- | --- |
| `None` | neutral board observations | narrowing questions, exact squares, tactics, evaluation numbers, moves, PVs, solutions |
| `GuidingQuestion` | observations and a general guiding question | exact squares, tactics, evaluation numbers, moves, PVs, solutions |
| `DirectionalHint` | observations, a guiding question, a named piece/file/square/area | tactic names, evaluation numbers, legal moves, PVs, solutions |
| `TacticalExplanation` | named verified motifs and bounded evaluation | legal moves, principal variations, complete solutions |
| `RecommendedMove` | one supplied recommended move | additional moves, principal variations, complete solutions |
| `FullSolution` | the supplied verified line and solution | invented facts |

A played move is historical fact, not a new recommendation. The output
validator permits the player’s own last move at a lower level while still
rejecting a different or candidate move.

## Deterministic input filtering

`ZeroChatClient.ModelObservation` — not the original observation — is the only
observation serialized to the model and the source of citable evidence ids.
`ZeroTeachingDisclosure.Filter`:

- removes engine analysis below `TacticalExplanation`;
- removes candidate lines/PVs at `TacticalExplanation` while retaining the
  bounded score;
- keeps only the first candidate and its first move at `RecommendedMove`;
- removes legal-move lists below `RecommendedMove` and reduces them to the
  supplied recommendation at that level;
- withholds captured-piece, fork, pin, discovered-line and immediate-threat
  observations until `TacticalExplanation`;
- stamps `commentary_context.assistance_level` with the level actually used.

`GameRoot.BuildDialogueEvidence` applies the same observation visibility and
omits `position_evaluation` below `TacticalExplanation`. `BuildDialogueFacts`
withholds the evaluation and hint facts at levels that do not permit them.

## Deterministic output validation

`CharacterResponseValidator` receives the active level and rejects:

- `assistance-evaluation-disclosure` for an evaluation or mate number below
  `TacticalExplanation`;
- `assistance-square-disclosure` for an exact square below
  `DirectionalHint`, except the player’s already-played move;
- `assistance-tactic-disclosure` for a tactical motif below
  `TacticalExplanation`;
- `assistance-move-disclosure` for a move recommendation below
  `RecommendedMove`;
- `assistance-unrecommended-move` for a move at `RecommendedMove` that is not
  present in the supplied hint.

Tactic claims at `TacticalExplanation` still need a supplied hint or evidence
fact; the existing legality, material, result, check and evaluation checks
remain in force.

Natural-language indirect recommendations are inherently open-ended. The
structured filters are deterministic; the output validator is a bounded
regex/claim firewall and remains best-effort for novel phrasing. It is not
presented as a formal proof that no paraphrase can reveal a move.

## Model-free authored guidance

`ZeroTeachingAuthoring.Compose` returns a deterministic `ZeroTeachingGuidance`
for strict assessment or competitive contexts. It uses only the evidence the
level permits, never invents a move, and returns an explicit
insufficient-information line when the needed fact is absent.

`ZeroTeachingPolicy.DefersUntilDecision` marks pre-decision teaching as deferred
when a strict assessment or competitive mode is active. The current game has no
separate competitive-mode switch, so this is a policy API rather than a new game
mode.

## Verification

- `dotnet build game/godot/CaissaGame.sln` — 0 warnings, 0 errors.
- Core tests cover contract escalation, snapshot filtering, prompt filtering,
  authored guidance and deferral.
- Headless `InteractionSmoke` covers tactic/square/evaluation disclosure
  rejection and recommended-move acceptance.
- Existing Phase 4.5 authored intro, reaction and voice tests remain unchanged.

## Continuation work

The follow-up continuation directive is documented in
`docs/PHASE5_1_CONTINUATION_REPORT.md`. A bounded tactical verifier, assistance
exposure journal, concept catalog/ledger, en passant introduction and quiz path,
and a bounded lesson controller now exist. The full continuation acceptance set
is not complete: engine-confirmation provenance, exhaustive reply coverage,
semantic extraction, UI resume integration and a manual end-to-end retention
walkthrough remain open. The level matrix above remains the authoritative
disclosure policy.

No commit, push, deployment or publication was performed.
