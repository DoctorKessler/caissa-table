"""Validate the strength calibration instead of trusting Stockfish's labels.

Two questions, two answers:

1. Do the anchors actually sit where Stockfish's ``UCI_Elo`` says? A round-robin
   among the anchors is fitted with a Bradley-Terry model, and the scale is
   fixed by convention (the labelled rungs' mean measured rating equals the mean
   of their labels). Deviations are reported, not hidden.
2. Does a Caissa rating predict unseen games? Each budget's games are split by
   opening; a rating fitted on one half is asked to predict the score in the
   other half.

    python scripts/validate_ladder.py --rr <exp> --point caissa-1k=<exp> ... \
        --label sf-1320=1320 ... --out docs/CALIBRATION_PROTOCOL.md
"""

from __future__ import annotations

import argparse
import math
import random
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from arena.ranking import score_local_games  # noqa: E402
from arena.storage import DEFAULT_DB, Store  # noqa: E402

CAP = 4000
DRAW = "1/2-1/2"


def parse_pairs(values: list[str] | None, kind: str) -> dict[str, str]:
    out: dict[str, str] = {}
    for item in values or []:
        key, sep, value = item.partition("=")
        if not sep or not key or not value:
            raise SystemExit(f"invalid --{kind} {item!r}; expected KEY=VALUE")
        out[key] = value
    return out


def score_for(game: dict, bot: str) -> float:
    result = game["result"]
    if result == DRAW:
        return 0.5
    white_won = result == "1-0"
    bot_is_white = game["white_bot_id"] == bot
    return 1.0 if white_won == bot_is_white else 0.0


def load_games(store: Store, bot: str, experiments: list[str]) -> list[dict]:
    """Pool runs, dropping exact repeats (same colours and same opening)."""
    seen: set[tuple[str, str, str]] = set()
    games: list[dict] = []
    for experiment in experiments:
        for row in store.games(experiment_id=experiment, limit=100_000, bot=bot):
            game = store.game(row["id"])
            if game is None:
                continue
            key = (game["white_bot_id"], game["black_bot_id"], game.get("opening_moves") or "")
            if key in seen:
                continue
            seen.add(key)
            games.append(game)
    return games


def opponent_of(game: dict, bot: str) -> str:
    return game["black_bot_id"] if game["white_bot_id"] == bot else game["white_bot_id"]


def bt_fit(games: list[dict], participants: list[str], labelled: dict[str, int],
           iterations: int = 8000) -> dict[str, float]:
    """Bradley-Terry MLE by gradient ascent on a regularised likelihood.

    Ratings live in log10 units (Elo = 400x). Regularisation keeps a participant
    that lost every game finite instead of driving it to minus infinity, and the
    pool is centred each step to remove the model's shift ambiguity.
    """
    pairs = []
    for game in games:
        w, b = game["white_bot_id"], game["black_bot_id"]
        if w not in participants or b not in participants:
            continue
        s = 0.5 if game["result"] == DRAW else (1.0 if game["result"] == "1-0" else 0.0)
        pairs.append((w, b, s))
    if not pairs:
        raise SystemExit("round-robin has no games between known participants")

    x = {p: 0.0 for p in participants}
    lam = LAM
    rate = 0.08
    for _ in range(iterations):
        grad = {p: 0.0 for p in participants}
        for w, b, s in pairs:
            p_win = 1.0 / (1.0 + 10 ** (x[b] - x[w]))
            error = s - p_win
            grad[w] += error
            grad[b] -= error
        for p in participants:
            x[p] += rate * (grad[p] / len(pairs) * math.log(10) - lam * x[p])
        mean = sum(x.values()) / len(x)
        for p in participants:
            x[p] -= mean

    elo = {p: 400.0 * x[p] for p in participants}
    # Place the pool: the labelled rungs' mean measured rating equals their label mean.
    present = [p for p in labelled if p in elo]
    offset = sum(labelled[p] for p in present) / len(present) - sum(elo[p] for p in present) / len(present)
    return {p: elo[p] + offset for p in participants}



LAM = 1.0 / (2 * 1.5**2)  # same prior the anchor fit uses


def _invert(matrix: list[list[float]]) -> list[list[float]]:
    n = len(matrix)
    aug = [row[:] + [1.0 if i == j else 0.0 for j in range(n)] for i, row in enumerate(matrix)]
    for col in range(n):
        pivot = max(range(col, n), key=lambda r: abs(aug[r][col]))
        if abs(aug[pivot][col]) < 1e-12:
            raise SystemExit("singular anchor information matrix")
        aug[col], aug[pivot] = aug[pivot], aug[col]
        divisor = aug[col][col]
        aug[col] = [value / divisor for value in aug[col]]
        for row in range(n):
            if row != col and aug[row][col]:
                factor = aug[row][col]
                aug[row] = [a - factor * b for a, b in zip(aug[row], aug[col])]
    return [row[n:] for row in aug]


def anchor_covariance(games: list[dict], participants: list[str], labelled: list[str],
                      drawn: int = 250, iterations: int = 3000) -> tuple[dict[str, float], dict[tuple[str, str], float]]:
    """Anchor covariance from an opening-pair cluster bootstrap of the round-robin.

    The Hessian of the fit turned out to disagree with both resampling and a
    parametric refit simulation, so the empirical covariance is used instead and
    the delta method is applied on top of it.
    """
    groups: dict[tuple[str, str, str], list[dict]] = {}
    for game in games:
        pair = tuple(sorted((game["white_bot_id"], game["black_bot_id"])))
        groups.setdefault((pair[0], pair[1], game.get("opening_moves") or ""), []).append(game)
    clusters = list(groups.values())
    rng = random.Random(13)
    label_values = {p: 0 for p in labelled}
    samples: list[dict[str, float]] = []
    for _ in range(drawn):
        sample = []
        for _ in range(len(clusters)):
            sample.extend(clusters[rng.randrange(len(clusters))])
        fit = bt_fit(sample, participants, label_values, iterations=iterations)
        centre = sum(fit[p] for p in labelled) / len(labelled)
        samples.append({p: fit[p] - centre for p in participants})
    mean = {p: sum(s[p] for s in samples) / len(samples) for p in participants}
    cov: dict[tuple[str, str], float] = {}
    for a in participants:
        for b in participants:
            cov[(a, b)] = sum((s[a] - mean[a]) * (s[b] - mean[b]) for s in samples) / (len(samples) - 1)
    sd = {p: math.sqrt(max(0.0, cov[(p, p)])) for p in participants}
    return sd, cov


def anchor_sd(elo: float, anchors: dict[str, float], cov: dict[tuple[str, str], float]) -> float:
    """Delta-method uncertainty in a performance rating caused by anchor error."""
    p = {name: 1.0 / (1.0 + 10 ** ((rating - elo) / 400.0)) for name, rating in anchors.items()}
    weights = {name: value * (1.0 - value) for name, value in p.items()}
    total = sum(weights.values())
    if total <= 0:
        return 0.0
    gradient = {name: weight / total for name, weight in weights.items()}
    variance = 0.0
    for a, ga in gradient.items():
        for b, gb in gradient.items():
            variance += ga * gb * cov[(a, b)]
    return math.sqrt(max(0.0, variance))


def bootstrap_sd(games: list[dict], bot: str, anchors: dict[str, float], draws: int = 300) -> float:
    rng = random.Random(7)
    groups = opening_pairs(games, bot)
    values = []
    for _ in range(draws):
        sample = []
        for _ in range(len(groups)):
            sample.extend(groups[rng.randrange(len(groups))])
        try:
            values.append(perf_elo(sample, bot, anchors))
        except (ValueError, KeyError):
            continue
    if len(values) < 2:
        return 0.0
    mean = sum(values) / len(values)
    return math.sqrt(sum((value - mean) ** 2 for value in values) / (len(values) - 1))


def bt_fit_limited(games: list[dict], participants: list[str], labelled: dict[str, int],
                   iterations: int = 2500) -> dict[str, float]:
    return bt_fit(games, participants, labelled, iterations=iterations)


def perf_elo(games: list[dict], bot: str, anchors: dict[str, float]) -> float:
    result = score_local_games(games, bot, {k: int(round(v)) for k, v in anchors.items()}, cap=CAP)
    return float(result["elo"])


def opening_pairs(games: list[dict], bot: str) -> list[list[dict]]:
    """The two colour games of one opening against one opponent are one unit."""
    groups: dict[tuple[str, str], list[dict]] = {}
    for game in games:
        key = (game.get("opening_moves") or game.get("opening_id") or "start",
               opponent_of(game, bot))
        groups.setdefault(key, []).append(game)
    return list(groups.values())


def bootstrap(games: list[dict], bot: str, anchors: dict[str, float], draws: int = 2000, seed: int = 7):
    rng = random.Random(seed)
    groups = opening_pairs(games, bot)
    values = []
    for _ in range(draws):
        sample = []
        for _ in range(len(groups)):
            sample.extend(groups[rng.randrange(len(groups))])
        try:
            values.append(perf_elo(sample, bot, anchors))
        except (ValueError, KeyError):
            continue
    values.sort()
    return values[int(0.025 * (len(values) - 1))], values[int(0.975 * (len(values) - 1))]


def split_by_opening(games: list[dict]) -> tuple[list[dict], list[dict]]:
    openings = sorted({game.get("opening_moves") or "start" for game in games})
    first = set(openings[::2])
    a = [g for g in games if (g.get("opening_moves") or "start") in first]
    b = [g for g in games if (g.get("opening_moves") or "start") not in first]
    return a, b


def predicted_score(games: list[dict], bot: str, anchors: dict[str, float], rating: float) -> float:
    total = 0.0
    for game in games:
        anchor = anchors[opponent_of(game, bot)]
        total += 1.0 / (1.0 + 10 ** ((anchor - rating) / 400.0))
    return total / len(games)


def observed_score(games: list[dict], bot: str) -> float:
    return sum(score_for(game, bot) for game in games) / len(games)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rr", required=True, help="round-robin experiment id among anchors")
    parser.add_argument("--point", action="append", metavar="BOT=EXPERIMENT")
    parser.add_argument("--label", action="append", metavar="BOT=RATING")
    parser.add_argument("--repeat", action="append", metavar="BOT=EXPERIMENT",
                        help="an earlier run of the same budget, for a repeat-run check")
    parser.add_argument("--out", default="docs/CALIBRATION_PROTOCOL.md")
    parser.add_argument("--db", default=str(DEFAULT_DB))
    args = parser.parse_args()

    points = parse_pairs(args.point, "point")
    labels = {k: int(v) for k, v in parse_pairs(args.label, "label").items()}
    store = Store(Path(args.db))

    rr_games = [store.game(row["id"]) for row in store.games(experiment_id=args.rr, limit=100_000)]
    rr_games = [g for g in rr_games if g is not None]
    participants = sorted({g["white_bot_id"] for g in rr_games} | {g["black_bot_id"] for g in rr_games})
    measured = bt_fit(rr_games, participants, labels)
    anchor_sds, anchor_cov = anchor_covariance(rr_games, participants, list(labels))

    rows = []
    for bot, experiments in points.items():
        ids = [part.strip() for part in experiments.split(",") if part.strip()]
        games = load_games(store, bot, ids)
        if not games:
            raise SystemExit(f"no games for {bot} in {experiments}")
        label_anchors = {p: float(v) for p, v in labels.items()}
        elo_label = perf_elo(games, bot, label_anchors)
        elo_measured = perf_elo(games, bot, measured)
        lo_m, hi_m = bootstrap(games, bot, measured)
        sd_game = bootstrap_sd(games, bot, measured)
        sd_anchor = anchor_sd(elo_measured, {p: measured[p] for p in labels}, anchor_cov)
        a, b = split_by_opening(games)
        fit_rating = perf_elo(a, bot, measured)
        pred_b = predicted_score(b, bot, measured, fit_rating)
        obs_b = observed_score(b, bot)
        fit_rating_rev = perf_elo(b, bot, measured)
        pred_a = predicted_score(a, bot, measured, fit_rating_rev)
        obs_a = observed_score(a, bot)
        rows.append({
            "bot": bot, "experiment": ", ".join(ids), "games": len(games),
            "elo_label": elo_label, "elo_measured": elo_measured,
            "low": lo_m, "high": hi_m,
            "sd_game": sd_game, "sd_anchor": sd_anchor,
            "combined": 1.96 * math.hypot(sd_game, sd_anchor),
            "pred_a": pred_a, "obs_a": obs_a, "pred_b": pred_b, "obs_b": obs_b,
            "half_a": len(a), "half_b": len(b),
        })

    repeats = parse_pairs(args.repeat, "repeat")
    repeat_rows = []
    for bot, new_experiment in repeats.items():
        ids = [part.strip() for part in points.get(bot, "").split(",") if part.strip()]
        if not ids:
            continue
        earlier_games = load_games(store, bot, [ids[0]])
        new_games = load_games(store, bot, [new_experiment])
        if not earlier_games or not new_games:
            continue
        repeat_rows.append({
            "bot": bot,
            "earlier": (len(earlier_games), perf_elo(earlier_games, bot, measured)),
            "new": (len(new_games), perf_elo(new_games, bot, measured)),
        })

    lines = [
        "# Calibration protocol and validation",
        "",
        "Engine-calibration ratings only. There is no competitive player rating in",
        "this document: that is a separate Glicko-2 pool, and nothing here may be",
        "copied into it as a player rating.",
        "",
        "## Why the labels are not taken on trust",
        "",
        "Stockfish's `UCI_Elo` is its own weakening scale, not an externally verified",
        "rating. So the anchors were played against each other in a round-robin and",
        "fitted with a Bradley-Terry model; the pool scale is fixed by one documented",
        "convention: the labelled rungs' mean measured rating equals the mean of",
        "their labels. Individual rungs may then sit above or below their label.",
        "",
        "## Anchor round-robin",
        "",
        f"Experiment `{args.rr}`, {len(rr_games)} games, paired openings, both colours.",
        "",
        "| Anchor | Label | Measured | Delta |",
        "| --- | --- | --- | --- |",
    ]
    for p in participants:
        label = labels.get(p)
        label_text = str(label) if label is not None else "unlabelled"
        delta = f"{measured[p] - label:+.0f}" if label is not None else "—"
        lines.append(f"| {p} | {label_text} | **{measured[p]:.0f}** | {delta} |")
    lines += [
        "",
        "The unlabelled rung (`sf-nodes-20k`) is the independent bridge: no",
        "`UCI_Elo` was set on it, so its measured position is evidence that the",
        "pool ordering comes from results rather than from the labels.",
        "",
        "## Caissa budgets on both scales",
        "",
        "95% intervals are cluster bootstraps over whole opening pairs: the two",
        "colour games of one opening are correlated and are resampled together.",
        "A resample with no losses implies unbounded Elo; it is reported as such.",
        "",
        "| Budget | Games | Elo (label scale) | Elo (measured scale) | 95% CI |",
        "| --- | --- | --- | --- | --- |",
    ]
    for row in rows:
        ci = f"{row['low']:.0f}–unbounded" if row["high"] >= CAP else f"{row['low']:.0f}–{row['high']:.0f}"
        lines.append(
            f"| {row['bot']} | {row['games']} | {row['elo_label']:.0f} | **{row['elo_measured']:.0f}** "
            f"| {ci} |"
        )
    lines += [
        "",
        "",
        "## Anchor uncertainty and how it flows into the ratings",
        "",
        "The anchors are estimates too. Their round-robin is refitted on 250",
        "bootstrap resamples of whole opening pairs, which gives each anchor a",
        "standard error and the full covariance between anchors. This covers",
        "relative anchor strength; the pool's absolute placement is a separate",
        "convention and is not included.",
        "",
        "| Anchor | Measured | SD | 95% interval |",
        "| --- | --- | --- | --- |",
    ] + [
        f"| {p} | {measured[p]:.0f} | {anchor_sds[p]:.0f} "
        f"| {measured[p] - 1.96 * anchor_sds[p]:.0f}–{measured[p] + 1.96 * anchor_sds[p]:.0f} |"
        for p in labels
    ] + [
        "",
        "A Caissa performance rating solves `sum_i p_i(R) = observed score`, so an",
        "anchor error moves it by",
        "",
        "```",
        "dR/da_i = p_i(1-p_i) / sum_j p_j(1-p_j),   p_i = 1/(1+10^((a_i-R)/400))",
        "sigma_anchor^2 = g^T Sigma_a g",
        "```",
        "",
        "| Budget | Game sampling ± | Anchor propagation ± | Combined ± |",
        "| --- | --- | --- | --- |",
    ] + [
        f"| {row['bot']} | ±{1.96 * row['sd_game']:.0f} | ±{1.96 * row['sd_anchor']:.0f} "
        f"| **±{row['combined']:.0f}** |"
        for row in rows
    ] + [
        "",
        "No extra games were played for this: it is propagation from the recorded",
        "round-robin and ladder games. The combined figure is the one to quote. The",
        "game term uses the opening-pair cluster bootstrap; the anchor term uses the",
        "delta method over the anchor covariance. It does not include the",
        "unquantified uncertainty in placing the whole pool on a human scale.",
        "",
        "## Held-out prediction",
        "",
        "Each budget's games are split by opening. A rating fitted on one half is",
        "used to predict the score in the other half; predicted and observed are",
        "reported as score fractions.",
        "",
        "| Budget | Predicted (A) | Observed (A) | Predicted (B) | Observed (B) | Mean abs error |",
        "| --- | --- | --- | --- | --- | --- |",
    ]
    errors = []
    for row in rows:
        err = (abs(row["pred_a"] - row["obs_a"]) + abs(row["pred_b"] - row["obs_b"])) / 2
        errors.append(err)
        lines.append(
            f"| {row['bot']} | {row['pred_a']:.0%} | {row['obs_a']:.0%} "
            f"| {row['pred_b']:.0%} | {row['obs_b']:.0%} | {err:.2f} |"
        )
    lines += [
        "",
        f"Mean absolute error over budgets: **{sum(errors) / len(errors):.2f}** score points",
        f"(0.00 = perfect, 0.50 = as informative as a coin). Halves hold "
        f"{min(min(r['half_a'], r['half_b']) for r in rows)} to "
        f"{max(max(r['half_a'], r['half_b']) for r in rows)} games, so this is a "
        "sanity check on the mapping, not a precision claim.",
        "",
        "## Repeat-run check",
        "",
        "Each budget below was re-measured in a latest independent batch (different seed,",
        "more openings, different sample size) and compared with its first run.",
        "Identical opening/colour pairs are dropped before pooling, so a repeat",
        "cannot inflate the sample with a deterministic duplicate.",
        "",
        "| Budget | First run | New run | Delta | Pooled |",
        "| --- | --- | --- | --- | --- |",
    ] + [
        f"| {row['bot']} | {row['earlier'][1]:.0f} ({row['earlier'][0]} games) "
        f"| **{row['new'][1]:.0f}** ({row['new'][0]} games) "
        f"| {row['new'][1] - row['earlier'][1]:+.0f} "
        f"| {next(r['elo_measured'] for r in rows if r['bot'] == row['bot']):.0f} "
        f"({next(r['games'] for r in rows if r['bot'] == row['bot'])} games) |"
        for row in repeat_rows
    ] + [
        "",
        "## What may and may not be claimed",
        "",
        "- These are **in-game calibrated** ratings on a named internal pool scale,",
        "  not FIDE, Lichess or chess.com ratings. No cross-population validation",
        "  has been done, so no such equivalence may be shown to a player.",
        "- A bot's rating is conditional on its frozen build: engine hash, net,",
        "  node budget, threads/hash settings and opening suite. Changing any of",
        "  them invalidates the number and requires a re-run.",
        "- Rating a *player* is a different problem (Glicko-2, rating periods,",
        "  provisional RD, no rating from a single game). That pool must be fitted",
        "  against these calibrated opponents and validated on held-out results",
        "  before the UI may show it as a competitive rating.",
        "",
    ]
    Path(args.out).write_text("\n".join(lines), encoding="utf-8")
    print("\n".join(lines))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
