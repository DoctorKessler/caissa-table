# In-game player rating (Glicko-2)

A deterministic rating service for the player's ladder. It is deliberately
separate from the engine calibration: calibration ratings describe bot strength,
this pool describes a player, and neither is copied from the other's numbers.

## What moves a rating

Only a verified result:

```python
RatedMatchEvent(match_id, pool_id, player_id, opponent_id,
                score in {1.0, 0.5, 0.0}, termination,
                pgn_sha256, completed_at, eligibility_policy_version, rated=True)
```

There is no API that accepts an engine evaluation, a win probability, a
centipawn loss, an LLM judgement or a hand-set rating. `score=0.73` is rejected
at the type boundary; the only door into the ledger is a finished, hashed game.
The dialogue model may read the resulting facts and comment on them; it cannot
write a rating.

## Pools

`config/rating-pools.yaml` defines the pools. `standard-rapid-v1` uses the five
measured Caissa variants:

| Opponent | Rating | Opponent RD | Games |
| --- | --- | --- | --- |
| caissa-100 | 1988 | 35 | 152 |
| caissa-300 | 2117 | 30 | 152 |
| caissa-1k | 2237 | 30 | 112 |
| caissa-4k | 2410 | 31 | 112 |
| caissa-16k | 2549 | 36 | 112 |

The RD is `(ci95_high - ci95_low) / 4`, floored at Glicko-2's 30. An opponent is
never treated as certain, so beating a bot whose strength is vague moves the
player less than beating one that has been measured precisely: the win is
discounted because the expected result is less certain.

Pools never update each other. A blitz result cannot move the rapid pool; a
variant needs its own pool.

## Periods

Glicko-2 is a rating-period algorithm, not a per-game Elo update. `record_verified_match`
stores a pending match; `close_period(pool, period_id)` applies everything
pending in that pool as one update. So:

- A just-finished game shows `pending` until the period closes.
- Closing the same period twice is refused.
- Each close counts as one period for `periods_played`.
- A player with no games in a period has their RD inflated by one period
  (`sqrt(phi^2 + sigma^2)`), which is how uncertainty returns while inactive.
- Every close is atomic: validation, events, snapshot and period row commit
  together or not at all.

Initial values are `1500 / 350 / 0.06` with `tau = 0.5` — pool choices, not
evidence of strength.

## Provisional status

A snapshot is provisional while it has fewer than `provisional_games` rated
games **or** an RD above `provisional_rd` (default 110, 10 games). The UI must
show the interval (`rating ± 2 RD`) and the provisional label; a single win does
not establish a rating.

## Ledger and replay

`rating_events` is append-only (SQLite triggers reject `UPDATE` and `DELETE`),
unique on `(match_id, player_id, pool_id)`, and records the rating before and
after its period. `rating_matches` is immutable too.

- Identical duplicate submissions return `status="duplicate"` and add nothing.
- A different score under the same `match_id` raises `ContradictoryResult`.
- Concurrent duplicate inserts leave exactly one event row (tested with two
  threads).
- `verify_ledger(pool)` replays every closed period from the events and compares
  the result with the stored snapshots; tampering with a snapshot is detected.

## Usage

```python
from rating.pools import load_pools
from rating.service import RatingService
from rating.store import RatingStore

service = RatingService(RatingStore("data/rating.sqlite3"))
for definition in load_pools("config/rating-pools.yaml"):
    service.register_pool(definition.pool, definition.opponents)

service.record_verified_match(event)       # pending
service.close_period("standard-rapid-v1", "2026-W47")
snapshot = service.get_snapshot(player_id, "standard-rapid-v1")
service.verify_ledger("standard-rapid-v1")
```

The pure maths lives in `rating/glicko2.py` (`update_period`, `Rating`,
`OpponentResult`, `Settings`) and passes the official reference vector:
1500/200/0.06 with a win, loss, loss gives 1464.06 / 151.52 / 0.05999.

## Command line

`python -m rating.cli` is the interface for the game and for other agents; no
caller imports the package internals. Output is always one JSON object on
stdout, so there is no separate `--json` mode. Exit status is 0 on success and 1
when the service refuses the operation.

```bash
python -m rating.cli register                    # show the measured pools
python -m rating.cli record --player alice --opponent caissa-300 \
    --score win --match-id g-0001 --termination checkmate --pgn game.pgn
python -m rating.cli close --period 2026-W47     # applies pending games
python -m rating.cli snapshot --player alice
python -m rating.cli verify
```

Every command registers `config/rating-pools.yaml` first, so `record` works on a
fresh database. `--db` and `--pools` default to files under the repository root,
so the command behaves the same from any working directory. `--score` accepts
`win|draw|loss` or `1|0.5|0`; `--pgn` hashes the file (or stdin with `-`), and
`--pgn-sha256` passes the hash the game already computed. `close` prints the
snapshots of the players it applied, so one call after a game ends returns the
new rating.

## Ledger refusals worth knowing

- Registering a pool id again with the same settings is a no-op; with a different
  variant, algorithm version or provisional threshold it is refused, because
  those settings are part of what that pool's ratings mean. Use a new pool id.
- An opponent's rating, deviation, build id and calibration protocol are frozen
  once registered; a recalibration needs a new opponent id.
- A snapshot read for an unregistered pool raises `UnknownPool` instead of
  returning the 1500 default, so a typo cannot be shown to a player as a rating.
- `verify_ledger` also checks the event chain: each event must start exactly
  where that player's previous event ended, not only that the final numbers match.
- Pool configuration refuses duplicate pool or opponent ids and a rating outside
  its own `ci95`.

## What is not claimed

- This is an **in-game** rating on a pool anchored by calibrated bots. It is not
  FIDE, Lichess or chess.com, and no cross-population validation exists.
- The absolute placement of that pool is a documented convention, not a measured
  human-population anchor (see `docs/CALIBRATION_PROTOCOL.md`).
- A rating is conditional on the pool's rules, time control and frozen opponent
  builds. Changing an opponent build requires a new calibration and invalidates
  comparisons with earlier ratings.
