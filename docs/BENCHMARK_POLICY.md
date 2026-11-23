# Benchmark policy

How a number gets into a report, and what it is allowed to mean.

## Rules

1. **Paired colours, same opening.** A duel plays each opening twice with colours
   reversed. A win with White and a loss with Black is one data point, not two.
2. **Versioned bots.** Results are keyed by `(bot version, opening, colours)`.
   Editing an engine invalidates its old results; the manifest hash travels with
   the report.
3. **Fixed budgets.** Every engine gets the same node budget per move. No
   wall-clock cutoffs, no "it would have been faster on my machine".
4. **Enough games to see a difference.** Standings report 90 % bootstrap
   intervals; a 2-game duel is an anecdote and is labelled as such.
5. **The official environment is the integration authority.** Local games use
   python-chess; the official trial uses the kit's server and scorer. Both are
   stored, with `source` distinguishing them.
6. **Blocked is a result.** If a check cannot run (no Docker, no network), the
   report says blocked. It never gets a fabricated score.

## Suites

| Suite | Games | Purpose |
| --- | --- | --- |
| smoke | 2 | integration; catches crashes and illegal moves |
| duel | 4–10 | A/B an engine change on balanced openings |
| round-robin | 4 × N | standings, head-to-head matrix |
| gauntlet | 6–12 | candidate vs the anchor ladder |
| official trial | 6 | kit house, real protocol, real scorer |

## What the numbers mean

- Arena standings Elo is **relative to the local pool** and is not comparable
  to the house's Elo. `arena rankings` averages saved kit-scored trials using
  the leaderboard columns and exact mean-Elo rank. `arena score` applies the
  kit's anchored per-trial formula to local outcomes when opponent anchors are
  supplied, but its Elo is only predictive when those opponents reproduce the
  house engines and schedule. The formula alone cannot predict game outcomes.
- The house's anchors (depth-2 855 … nodes-2M 1712, ceiling 2112) are the
  contest's absolute scale. A trial against the actual house remains the
  authoritative measurement.
- `python -m arena.cli local-practice --candidate-file artifacts/builds/<id>/candidate.py`
  plays the published six-game practice schedule against the exact alpha-beta
  opponents extracted at runtime from the untouched kit bundle. It records the
  bundle, schedule, reference and candidate hashes, then scores the local game
  results with the kit formula. It does not start the kit HTTP environment or
  submit a trial. The score is deterministic when the local runtime and inputs
  are fixed; the Node runtime version is recorded with each run.
- Peak RSS is measured through `psapi`/`resource` and is a hard limit (512 MB),
  not a target.
- Node counts are the engine's own; the harness does not verify them. A dishonest
  count would be a lab bug, so counts are cross-checked against search depth in
  `forge test_limits`.
