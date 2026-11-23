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

Only a verified result changes the rating number. Elapsed time changes the
uncertainty around it: when a game is rated, the player's RD is first inflated
for the days since their last rated period (see
[Inactivity between games](#inactivity-between-games)).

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

## Periods: one per finished game

The game never invents a period id. `rate_verified_match(event)` records a
verified result and applies it as its own Glicko-2 period in one transaction,
deriving the id from the match id (`match-<match_id>`). The call returns the
updated snapshot, so a finished game is rated before the result screen is drawn.
A retry with the same match id returns `status="duplicate"` and applies nothing.

One game per period is a deliberate choice. The player is owed a new rating at
the end of the game they just played, and this pool has no shared tournament
clock that would make batching meaningful. Glicko-2 is a sequential Bayesian
filter, so a one-game period is a valid update; it adjusts volatility and RD a
little more eagerly than a multi-game period would, which is the documented
trade-off for responsiveness. Period rows carry
`policy_version=glicko2-per-game-v2`.

### Inactivity between games

A player who returns after weeks must not keep the tight RD they left with. The
game is event-driven, so periods have no calendar length; the service therefore
maps elapsed time to missed periods with an explicit convention:

- **One day away is one missed period** (`INACTIVITY_PERIOD_DAYS = 1.0`).
- The RD grows by Glicko-2's own per-period step, `phi' = sqrt(phi^2 + sigma^2)`
  (`Rating.inflated`), applied once per elapsed day. The rating itself is
  unchanged; only the uncertainty widens.
- The elapsed days are recorded on the event as `inactivity_days`, and
  `verify_ledger` replays exactly that inflation, so the ledger stays
  reproducible. 21 days away at RD 80 and volatility 0.06 gives an RD of about
  93 before the new game is applied.
- Elapsed time is measured between **ledger period close timestamps** (server
  clock), from the player's last rated period to the moment the new game is
  rated. A PGN's `completed_at` is not used, so a result imported months after
  it was played is not retroactively age-inflated.
- `record` prints `inactivity_days` alongside the resulting snapshot.

The one-day mapping is a documented convention, not a measured constant: it is
the smallest calendar unit, and it makes a two-week break visibly widen the
interval. Changing it requires a new policy version because it changes what an
event means.

Batch periods remain available for imports and for inactivity:

- `record_verified_match(event)` queues a result as pending.
- `close_period(pool, period_id)` applies every pending result in that pool as
  one period (`policy_version=glicko2-period-v1`) and inflates the RD of every
  other player in the pool by one period (`sqrt(phi^2 + sigma^2)`), which is the
  batch equivalent of elapsed-time inflation: one closed period is one step.
- Closing the same period twice is refused.
- Each close counts as one period for `periods_played`.

Do not mix the modes on one pool by accident: every `close_period` is an extra
period, so it inflates RD and increments `periods_played` for everyone. The game
uses `rate_verified_match` only.

Every application is atomic: match row, period row, event and snapshot commit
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
after its period, plus `inactivity_days` (the elapsed days applied as RD
inflation before that period's result). `rating_matches` is immutable too.

- Identical duplicate submissions return `status="duplicate"` and add nothing.
- A different score under the same `match_id` raises `ContradictoryResult`.
- Concurrent duplicate submissions, queued or rated immediately, leave exactly
  one event row (tested with two threads).
- `verify_ledger(pool)` replays every closed period from the events, checks every
  event's recorded before/after values (including `inactivity_days`) against the
  recomputation, and compares the result with the stored snapshots; tampering
  with an event or a snapshot is detected.

## Usage

```python
from rating.pools import load_pools
from rating.service import RatingService
from rating.store import RatingStore

service = RatingService(RatingStore("data/rating.sqlite3"))
for definition in load_pools("config/rating-pools.yaml"):
    service.register_pool(definition.pool, definition.opponents)

service.rate_verified_match(event)         # one game, one period, atomic
snapshot = service.get_snapshot(player_id, "standard-rapid-v1")

# batch alternative for imports and inactivity
service.record_verified_match(event)       # queued until close
service.close_period("standard-rapid-v1", "2026-W47")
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
python -m rating.cli close --period 2026-W47     # batch mode: apply queued games
python -m rating.cli snapshot --player alice
python -m rating.cli verify
```

`record` rates the game immediately as its own period (`match-<match-id>`),
after inflating RD for the days since the player's last rated period, and prints
`inactivity_days` with the new snapshot; `--pending` queues it for `close`, which
applies all queued results as one batch period and inflates idle players. Every
snapshot object (`record`, `close` and `snapshot`) also carries
`last_inactivity_days`: the days of RD inflation applied before the player's
most recently rated game. It is `0` for a same-session game and `null` when the
player has no rated game; it is read from the event ledger, not measured from
the current time. A duplicate `record` reports the gap stored on the original
event, not `0`, so a retry is not mistaken for a same-session game. The
top-level field belongs to the submitted result, while the snapshot field
belongs to the player's latest event; they differ when an older result is
resubmitted. Every command registers `config/rating-pools.yaml` first, so
`record` works on a fresh database. `--db` and `--pools` default to files under
the repository root, so the command behaves the same from any working
directory. `--score` accepts `win|draw|loss` or `1|0.5|0`; `--pgn` hashes the
file (or stdin with `-`), and `--pgn-sha256` passes the hash the game already
computed. `close` prints the snapshots of the players it applied, so one call
after a game ends returns the new rating.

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
- The inactivity mapping (one day away = one missed period) is a documented
  convention, not a measurement of how fast returning players' strength changes.
  There is no returning-player sample behind it.
