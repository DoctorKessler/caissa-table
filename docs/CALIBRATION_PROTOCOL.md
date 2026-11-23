# Calibration protocol and validation

Engine-calibration ratings only. There is no competitive player rating in
this document: that is a separate Glicko-2 pool, and nothing here may be
copied into it as a player rating.

## Why the labels are not taken on trust

Stockfish's `UCI_Elo` is its own weakening scale, not an externally verified
rating. So the anchors were played against each other in a round-robin and
fitted with a Bradley-Terry model; the pool scale is fixed by one documented
convention: the labelled rungs' mean measured rating equals the mean of
their labels. Individual rungs may then sit above or below their label.

## Anchor round-robin

Experiment `7eaf3cd552db091c`, 60 games, paired openings, both colours.

| Anchor | Label | Measured | Delta |
| --- | --- | --- | --- |
| sf-1320 | 1320 | **2075** | +755 |
| sf-1800 | 1800 | **2228** | +428 |
| sf-2300 | 2300 | **2228** | -72 |
| sf-2800 | 2800 | **2391** | -409 |
| sf-3190 | 3190 | **2487** | -703 |
| sf-nodes-20k | unlabelled | **2513** | — |

The unlabelled rung (`sf-nodes-20k`) is the independent bridge: no
`UCI_Elo` was set on it, so its measured position is evidence that the
pool ordering comes from results rather than from the labels.

## Caissa budgets on both scales

95% intervals are cluster bootstraps over whole opening pairs: the two
colour games of one opening are correlated and are resampled together.
A resample with no losses implies unbounded Elo; it is reported as such.

| Budget | Games | Elo (label scale) | Elo (measured scale) | 95% CI |
| --- | --- | --- | --- | --- |
| caissa-100 | 152 | 1517 | **1988** | 1910–2050 |
| caissa-300 | 152 | 1823 | **2117** | 2051–2172 |
| caissa-1k | 112 | 2173 | **2237** | 2179–2295 |
| caissa-4k | 112 | 2672 | **2410** | 2354–2479 |
| caissa-16k | 112 | 2984 | **2549** | 2486–2628 |


## Anchor uncertainty and how it flows into the ratings

The anchors are estimates too. Their round-robin is refitted on 250
bootstrap resamples of whole opening pairs, which gives each anchor a
standard error and the full covariance between anchors. This covers
relative anchor strength; the pool's absolute placement is a separate
convention and is not included.

| Anchor | Measured | SD | 95% interval |
| --- | --- | --- | --- |
| sf-1320 | 2075 | 40 | 1997–2154 |
| sf-1800 | 2228 | 35 | 2160–2297 |
| sf-2300 | 2228 | 36 | 2158–2298 |
| sf-2800 | 2391 | 39 | 2315–2467 |
| sf-3190 | 2487 | 26 | 2437–2538 |

A Caissa performance rating solves `sum_i p_i(R) = observed score`, so an
anchor error moves it by

```
dR/da_i = p_i(1-p_i) / sum_j p_j(1-p_j),   p_i = 1/(1+10^((a_i-R)/400))
sigma_anchor^2 = g^T Sigma_a g
```

| Budget | Game sampling ± | Anchor propagation ± | Combined ± |
| --- | --- | --- | --- |
| caissa-100 | ±70 | ±12 | **±71** |
| caissa-300 | ±59 | ±7 | **±60** |
| caissa-1k | ±57 | ±5 | **±57** |
| caissa-4k | ±61 | ±8 | **±62** |
| caissa-16k | ±69 | ±11 | **±70** |

No extra games were played for this: it is propagation from the recorded
round-robin and ladder games. The combined figure is the one to quote. The
game term uses the opening-pair cluster bootstrap; the anchor term uses the
delta method over the anchor covariance. It does not include the
unquantified uncertainty in placing the whole pool on a human scale.

## Held-out prediction

Each budget's games are split by opening. A rating fitted on one half is
used to predict the score in the other half; predicted and observed are
reported as score fractions.

| Budget | Predicted (A) | Observed (A) | Predicted (B) | Observed (B) | Mean abs error |
| --- | --- | --- | --- | --- | --- |
| caissa-100 | 21% | 15% | 17% | 23% | 0.06 |
| caissa-300 | 28% | 30% | 33% | 31% | 0.03 |
| caissa-1k | 43% | 45% | 46% | 45% | 0.02 |
| caissa-4k | 68% | 60% | 62% | 70% | 0.08 |
| caissa-16k | 79% | 77% | 79% | 81% | 0.02 |

Mean absolute error over budgets: **0.04** score points
(0.00 = perfect, 0.50 = as informative as a coin). Halves hold 46 to 92 games, so this is a sanity check on the mapping, not a precision claim.

## Repeat-run check

Each budget below was re-measured in a latest independent batch (different seed,
more openings, different sample size) and compared with its first run.
Identical opening/colour pairs are dropped before pooling, so a repeat
cannot inflate the sample with a deterministic duplicate.

| Budget | First run | New run | Delta | Pooled |
| --- | --- | --- | --- | --- |
| caissa-100 | 1976 (20 games) | **2007** (80 games) | +31 | 1988 (152 games) |
| caissa-300 | 2112 (20 games) | **2146** (80 games) | +34 | 2117 (152 games) |
| caissa-1k | 2261 (20 games) | **2200** (40 games) | -61 | 2237 (112 games) |
| caissa-4k | 2384 (20 games) | **2406** (40 games) | +22 | 2410 (112 games) |
| caissa-16k | 2528 (20 games) | **2572** (40 games) | +44 | 2549 (112 games) |

## What may and may not be claimed

- These are **in-game calibrated** ratings on a named internal pool scale,
  not FIDE, Lichess or chess.com ratings. No cross-population validation
  has been done, so no such equivalence may be shown to a player.
- A bot's rating is conditional on its frozen build: engine hash, net,
  node budget, threads/hash settings and opening suite. Changing any of
  them invalidates the number and requires a re-run.
- Rating a *player* is a different problem (Glicko-2, rating periods,
  provisional RD, no rating from a single game). That pool must be fitted
  against these calibrated opponents and validated on held-out results
  before the UI may show it as a competitive rating.
