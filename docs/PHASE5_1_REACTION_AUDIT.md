# Phase 5.1 — authored reaction eligibility audit

Scope: the 20 reactions in `game/godot/assets/zero/reactions.json` at revision 1.
A reaction is **active** only when the game can emit its trigger from a verified
referee/analysis fact and the existing authored selector can play it. Existing
content is not activation.

## Active

| Reaction | Required evidence | Timing / limits | What the line claims | Fixture |
| --- | --- | --- | --- | --- |
| `inaccuracy` | `move_quality.inaccuracy` or `mistake` | cooldown, current revision, not game over | mild concern about a measured loss | move-quality fixtures |
| `major_blunder` | `move_quality.blunder` | cooldown, current revision, not game over | concern about a measured loss; cannot claim intent | move-quality fixtures |
| `particularly_poor_move` | `move_quality.particularly_poor` | cooldown, current revision, not game over | humorous concern; no intent claim | move-quality fixtures |
| `new_game` | session event, no position claim | once per session, not game over | opens a new game | `AuthoredDialogueTests`, `InteractionSmoke` |

`move_quality.*` is only eligible when the existing classifier has comparable
before/after analysis. If analysis is missing, stale or non-comparable, the
reaction is not selected.

## Dormant

| Reaction | Why dormant |
| --- | --- |
| `excellent_move` | the current gameplay reaction selector only requests concern reactions; a verified excellent-move path is not wired |
| `good_move` | same: the key exists, but the selector does not request it |
| `unusual_move` | no verified `move_quality.unusual` classifier exists; activating it would turn an opinion into an assessment |
| `repeated_mistake` | no persistent mistake-pattern fact or pattern ledger is wired |
| `evaluation_request` | the request acknowledgement is not currently selected by the dialogue coordinator; it would also need current-analysis gating |
| `hint_request` | no descriptor trigger is emitted; hint answers still follow the scripted recommended-move path |
| `unexpected_question` | intent classification exists, but no authored reaction eligibility path selects this line |
| `challenge` | no verified intent event selects it |
| `correction` | no verified correction event selects it |
| `insufficient_analysis` | the move-quality path can emit the key for non-comparable analysis, but the reaction path currently only selects concern reactions; keep dormant until a stale-analysis gate is wired |
| `player_hesitates` | no hesitation fact; wall-clock silence is not evidence about the player |
| `player_improves` | no cross-game improvement fact with a defensible threshold; would otherwise imply a psychological/skill conclusion |
| `player_catches_trap` | no verified trap-avoidance evidence or false-positive-resistant detector |
| `player_sets_trap` | no verified trap-setting evidence; a legal move is not a trap |
| `processing_failure` | service failure is an operational event, not an authored reaction path in the current coordinator |
| `player_returns` | no persisted return event is wired to the reaction selector |

## Rules kept

- A reaction carries no authority over concepts, recall, rating or assessment.
- Instructional reactions must use the same evidence and assistance policy as
  other Zero speech; this audit does not grant an exception.
- Personality reactions remain distinct from factual assessment. No dormant
  line is treated as evidence about intent, intelligence or knowledge.
- The catalog is not expanded until a reaction is supported by observations,
  timing, cooldown and a test fixture.

## Remaining work

Wire a descriptor trigger only after the corresponding fact is deterministic and
tested. In particular, trap and hesitation reactions must not be enabled from
geometry, silence or a favorable result.
