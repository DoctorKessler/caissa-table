# Codex handoff — Tiny Chess Lab

Written 2026-11-22, at the end of a long working session. Read this before
touching anything. It explains what exists, what has already been measured, what
failed, and exactly how to produce and test the next iteration.

`AGENTS.md` is the binding rule set. This file is the map; that file is the law.

---

## 1. What this project is

Two products in one workspace, deliberately separated:

| Product | Path | Rules |
| --- | --- | --- |
| **Lab** | `arena/`, `forge/`, `engines/`, `scripts/`, `tests/` | Anything allowed: python-chess, pytest, FastAPI, SQLite |
| **Entry** | `submission/main.py` | One file, **≤ 4,096 B as committed**, Python 3.13, stdlib only |

The target is make.fun **`tiny-chess-01`**: a bot-vs-bot chess contest where the
bot is an HTTP server the official environment drives. The lab exists to (a) play
engines against each other cheaply and (b) pack a readable engine into a
byte-budgeted `main.py` that the official kit can run.

`submission/` is a **nested git repository** with its own history. It contains
`main.py`, `LICENSE`, `README.md` only. At release it must be pushed to a
repository created *outside* this lab.

### Current state (verified at the end of this session)

- Entry: `submission/main.py`, **3,819 B**, sha256
  `211896b966d3438557ce541909158d6d3058f1667ff061b5059c7376e51aca8e`,
  commit **`ec66595`**, working tree clean.
- Snapshot: **5,503 B across 3 files** (cap 8,192; per-file cap 4,096).
- `pytest tests -q` → **40 passed**. `forge audit` → `problems: []`.
- `forge test --engine compact --nodes 25000 --skip-snapshot` → **GATES: PASS**.
- Best official practice result: **Elo 1,191** (1 W, 3 D, 2 L) on `trial-0`,
  375 s of the 1,800 s budget. Floor is 1,154.
- Deadlines: **2026-11-24T17:00:00Z**. Quota: 5 attempts/day, 10 total.
- `forge grade` is **blocked**: no Docker, and the kit refuses `--driver process`
  for python3.13. Do not claim a grade ran.

---

## 2. Directory map

```
AGENTS.md                 binding rules for agents
CODEX_HANDOFF.md          this file
README.md                 project overview + status
pyproject.toml            deps for the lab (never for the entry)

arena/                    local bot-vs-bot framework
  adapters/               how a bot is spoken to
  sandbox/                process worker + Windows SIGTERM preload for the kit
  referee.py              rules, adjudication, draw detection
  runner.py               executes a schedule, records games
  scheduler.py            duel / round-robin / gauntlet schedule builders
  storage.py              SQLite persistence
  metrics.py              standings, Elo, bootstrap intervals
  openings.py             opening book loader
  probe.py                ask several bots about one position
  replay.py               re-run a stored game and compare
  report.py               static HTML reports
  web/app.py              FastAPI dashboard
  cli.py                  `python -m arena.cli ...`

forge/                    readable source -> packed entry
  source_builder.py       module concatenation, minifier, env driver, render_compact
  pack.py                 official compressor invocation + LZMA estimate
  audit_source.py         static bans (imports, clocks, file IO, eval/exec, net)
  audit_snapshot.py       committed-tree size audit via `git ls-tree`
  spec.py                 contest rule snapshot loader/validator
  test_rules.py           perft + rule regressions
  test_limits.py          time/RSS budget under the node cap
  test_protocol.py        official protocol smoke / trial
  test_replay.py          determinism across PYTHONHASHSEED
  candidates.py, manifest.py, promote.py, official_grade.py
  cli.py                  `python -m forge.cli ...`

engines/
  compact/                THE SHIPPED ENGINE. Single file, 0x88, size-first
  defensive_adversarial/  readable multi-module candidate (board/eval/search/engine)
  baseline_material/      one-ply greedy, rules floor
  baseline_search/        plain alpha-beta on python-chess
  uci_wrapper.py          exposes a lab engine over UCI

config/
  contest-2026-11-22.yaml rule snapshot quoted from the kit
  arena.toml              db path, pgn/report dirs, rule constants
  engine-registry.yaml    lab bots (id -> adapter + settings)
  openings.json           40 real kit openings, 8 plies each
  requirements-raw.json   captured requirements endpoint payload

kit/                      the downloaded official kit. NEVER EDIT.
artifacts/                builds, trials, traces, reports, pgn, baseline sources
scripts/                  measurement tools (see §7)
tests/                    pytest suites and fixtures
submission/               the entry repo (main.py + LICENSE + README.md)
```

---

## 3. The arena framework

Purpose: measure engines locally, fast, with rules that match the kit.

### Bot interface

Every local engine is a callable:

```python
def choose(fen: str, moves=(), limits=None) -> dict:
    return {"uci": "e2e4", "nodes": 1234, "score_cp": 12}
```

- `moves` is the full move list from the start position, so an engine may replay
  it instead of parsing the FEN (the compact engine does exactly this).
- `limits` carries `nodes` and `depth`. A contest entry must honour a fixed
  budget from it and never a clock.

### Adapters (`arena/adapters/`)

| Kind | Use |
| --- | --- |
| `python_callable` | in-process, trusted lab engines (default) |
| `python_subprocess` | hard isolation, killed on timeout |
| `uci` | foreign engines via `engines/uci_wrapper.py` |
| `scripted` | fixed move list, for tests |
| `failure` | crash / illegal / garbage / timeout classification tests |
| `official_env` | drives the real kit end-to-end |

### Scheduling and identity

`scheduler.py` builds `duel`, `round_robin` and `gauntlet` schedules. A duel
plays each opening **twice with colours reversed** — that pairing is one data
point, not two.

Game identity is `(white_version, black_version, opening, game_id)`, where a bot
version hashes both source and settings. Change an engine and old results no
longer silently mix with new ones.

### Storage, metrics, reporting

SQLite at `data/tournaments.sqlite3` (see `config/arena.toml`). `storage.Store`
holds experiments, games, moves and probes. `metrics.standings` computes W/D/L,
points and score %, with 90 % bootstrap intervals. `report.build_report` writes a
static HTML report to `artifacts/reports/`. `arena.cli replay` re-runs a stored
game and compares moves exactly; `replay --experiment` verifies a whole run.

### The official environment adapter

`arena/cli.py trial` launches the packed `main.py` the way the kit does (HTTP
server the env drives), runs a real practice trial, and imports
`<state>/export/state.json` into the same SQLite store with `source = official`.
Score comes from the scorer's `scores.json`
(`elo, working, wins, draws, losses, spare_plies`).

The kit's server must be stopped on Windows via a preload
(`arena/sandbox/env_preload.mjs`) that turns a `stop` file into `SIGTERM`. The
kit is not modified.

### Dashboard

`python -m arena.cli serve` → FastAPI on `127.0.0.1:8000`, reading the same DB.

---

## 4. The forge

The only sanctioned path from readable source to the shipped entry.

### Pipeline for the compact engine

```
engines/compact/engine.py
        │  render_compact(nodes, depth)
        ▼
artifacts/builds/<id>/source.py      (readable render + env driver)
        │  minify()
        ▼
artifacts/builds/<id>/source.min.py  (comments/docstrings stripped)
        │  written to submission/engine.py
        ▼
node kit/.../cli/makefun.mjs compress submission/engine.py --out submission/main.py
        ▼
submission/main.py                   (LZMA payload + unpack stub, ≤ 4,096 B)
```

`forge build --id <id> --engine compact --nodes <n>` does all of it and writes
`artifacts/builds/<id>/manifest.json` with source digest, packed digest, byte
counts, the exact compressor command, search settings and the source-audit
result.

`render_compact` is trivial: strip the module docstring, drop `__all__`, append
the env driver with `_NODES` and `_DEPTH` substituted. There is **no**
module-concatenation step for the compact engine — it is already single-file.
The defensive engine goes through `CORE_FILES = (board, eval, search, engine)`
concatenation instead.

### The env driver

Appended by `source_builder.DRIVER`. It reads `MAKEFUN_ENV_URL`, loops on
`POST /game`, and while the game says `your_move`, calls `choose(...)` and posts
`POST /move`. On an HTTP error it falls back to the first legal move the game
supplied. It never reads a clock and never opens a file.

### Gates

| Gate | Command | What it rejects |
| --- | --- | --- |
| Source audit | `forge build`, `forge test` | non-stdlib imports, file opens, `eval`/`exec`, sockets, subprocess, clock reads |
| Size | `forge build`, `forge audit` | packed > 4,096 B, snapshot > 8,192 B, any file > 4,096 B |
| Snapshot | `forge audit` | drift between committed tree (`git ls-tree`) and working dir |
| Perft | `forge test` | move generation errors (20 comparisons) |
| Rules | `forge test` | startpos, in-check, mate-in-1, stalemate, promotion, ep-pin, bare-kings |
| Budget | `forge test` | > 10 s/move or excessive RSS at the configured node cap |
| Determinism | `forge test` | different moves across `PYTHONHASHSEED` 0/1/12345 |
| Official | `forge test --official` | real kit trial — **spends a contest attempt** |

Note: the rule-regression gate asserts **legality only**, never "best move". That
is deliberate; a stronger engine must not fail a gate for choosing differently.

---

## 5. The compact engine (`engines/compact/engine.py`)

The shipped engine. 3,819 B packed; 458 readable lines; stdlib only.

### Board

- 128-entry list `Board.b` in **0x88** layout: `square = rank * 16 + file`.
  Off-board test is `sq & 0x88`.
- Piece code = `kind | (colour << 3)`. `P=1 N=2 B=3 R=4 Q=5 K=6`; white colour 0,
  black 1. So a white pawn is `1`, a black pawn is `9`.
- State: `side`, `castle` bitmask, `ep` square, `half` (50-move counter), `h`
  (Zobrist hash), `hist` (list of hashes, for repetition), `stack` (undo records).
- Zobrist keys are generated from a **fixed-seed** `random.Random` at import, so
  they are identical on every run.
- `make(m)` / `undo()` push and pop `(move, captured, captured_sq, castle, ep,
  half)`.
- `legal()` generates pseudo-legal moves then filters those leaving the king
  attacked; `att(sq, by)` is the attack test; `king(c)` finds the king square.

### Move encoding

`mv(f, t, pr=0, fl=0)` packs into one int:

| bits | field |
| --- | --- |
| 0–6 | from square |
| 7–13 | to square |
| 14–16 | promotion piece kind (0 = none) |
| 17–19 | flag (3 = castling) |

`uci(m)` renders it back to a UCI string.

### Search

- `order(s, ms, tt=0)` — sorts by: TT move first, then captures by **victim value
  descending**, then promotions, then quiets by move int. Transposition-table
  ordering exists in the function signature (`tt` argument) but the shipped
  engine passes nothing, so it is inert.
- `nega(s, d, a, b, ply)` — negamax alpha-beta, fixed depth. Raises `Stop` when
  `s.n > s.limit`. Returns 0 on 50-move or repetition, `-MATE + ply` on
  checkmate, 0 on stalemate.
- `qs(s, a, b, ply, q)` — quiescence over captures and promotions, with check
  evasions; hard cap at `q >= 6`; stand-pat cutoff when not in check.
- `choose(fen, moves, limits)` — iterative deepening `d = 1..depth`. Each depth
  is a root loop over ordered moves with `-nega(s, d-1, -INF, -a, 1)`. `Stop`
  breaks out and the **last completed** iteration's move is played. Falls back to
  the first legal move. Returns `{"uci", "nodes", "score_cp"}`.

Shipped settings: `nodes = 25_000`, `depth = 6`. At that budget the engine
completes depth 5 and aborts depth 6 on essentially every move.

### Evaluation (`ev`)

```
material           P100 N320 B330 R500 Q900
pawn               + 2 * advance^2
knight             + 4 * centre
bishop             + 3 * centre, and +25 for the bishop pair
rook / queen       + centre // 2
king safety        - (3 - shield) * 12, -10 if no own pawn on the king file,
                   scaled by phase = min(1, non-pawn material / 6000)
```

Score is from white's perspective and negated for black at the end
(`return sc if s.side == 0 else -sc`). Values are integers throughout — no
floats except `phase`, which is bounded and deterministic.

### Why this engine was chosen over the readable one

`engines/defensive_adversarial/` is the readable, multi-module candidate with a
much richer evaluation. It does not fit comfortably in 4,096 B and measured
weaker in the arena. The compact engine is smaller and stronger; the readable one
is kept as reference material, not as a shipping candidate.

---

## 6. Contest facts you must not re-derive

From `config/contest-2026-11-22.yaml`, which quotes the kit.

- Six games per practice trial; opponents are the house ladder
  (depth-2/3/4, nodes-100k/250k/500k).
- Practice floor **1,154**; Elo cap 2,112.
- Anchors: d2 855, d3 1,073, d4 1,199, 100k 1,392, 250k 1,497, 500k 1,596,
  1M 1,667, 2M 1,712.
- Elo is solved by bisection so that expected score against the anchors equals
  points scored, then rounded and clamped.
- Adjudication: material advantage ≥ 5 (P1 N3 B3 R5 Q9), otherwise draw.
- Draws: stalemate, insufficient material, third repetition, 100 plies without a
  capture or pawn move. Mate beats repetition.
- The house engine itself uses TT + captures + killers, and an eval of material +
  piece squares + bishop pair. It is *not* a deep searcher — it is a well-tuned
  shallow one.
- **Scoring rewards draws.** Two draws are worth more than one win and one loss.
  This single fact explains most of the results below.

---

## 7. How to generate a new iteration

### The loop

```bash
# 0. start from a clean tree
git -C submission status --porcelain     # must be empty

# 1. edit the engine
#    engines/compact/engine.py  — the shipped source of truth
#    keep it stdlib-only; no file IO, no clocks, no network, no eval/exec

# 2. build + pack with the OFFICIAL compressor
./.venv/Scripts/python.exe -m forge.cli build --id compact-010 --engine compact --nodes 25000
#    prints: official main.py: <bytes> (cap 4096) sha256 <digest>

# 3. forge writes submission/engine.py as a side effect — remove it
rm -f submission/engine.py

# 4. gates
./.venv/Scripts/python.exe -m forge.cli test --engine compact --nodes 25000 --skip-snapshot
./.venv/Scripts/python.exe -m forge.cli audit
```

`forge build` exits non-zero if the source audit fails or the packed entry is
over 4,096 B. If it fails on size, you must delete code — there is no trick.

### Byte budget reality

| Build | Bytes | What it contained | Elo |
| --- | --- | --- | --- |
| `compact25` | — (3,819 shipped) | baseline engine at 25k nodes | **1,191** |
| `compact60` | — | same engine at 60k nodes | 997 |
| `compact-002` | 4,082 | TT + killers + MVV-LVA + contempt | 876 |
| `compact-007` | 4,027 | same, bugs fixed, contempt still on | 997 |
| `compact-008` | 3,997 | contempt removed | 997 |
| `compact-009` | 3,992 | passed pawns + rook activity, baseline search | 708 |
| `ec66595` (shipped) | 3,819 | baseline | **1,191** |

The shipped build has **277 B of headroom**. Every search upgrade consumed most
of it: the TT/killer build had only ~70 B free, which is why the eval terms could
not be combined with it. Plan byte costs before you write the code, not after.

Practical compression ratios observed: ~15,000 B of minified source packs to
~3,990 B, so roughly **1 packed byte per 3.7 source bytes**. A new 100-byte
minified feature costs ~27 packed bytes.

### Rules for anything you add

- Deterministic: same `(fen, history, limits)` → same move. No clock reads, no
  `set`/`dict` iteration over non-deterministic input, no `hash()`.
- Fixed node budget. `Stop` at the limit is normal control flow, not an error.
- Every eval term must be integer-valued and zero-sum between colours.
- Do not weaken `forge/audit_source.py` to make a build pass.
- Do not edit `kit/`.

---

## 8. How to test an iteration

Use the cheapest test that can refute the change. Escalate only on evidence.

### Tier 1 — gates (seconds)

```bash
./.venv/Scripts/python.exe -m forge.cli test --engine compact --nodes 25000 --skip-snapshot
```

Perft, rule regressions, budget (peak ms / RSS), determinism across hash seeds,
source audit. `GATES: PASS` or stop.

### Tier 2 — search soundness (a minute)

If you changed search, prove the scores are unchanged at fixed depth:

```bash
./.venv/Scripts/python.exe scripts/search_equivalence.py \
    --old artifacts/baseline/old_engine.py \
    --new artifacts/builds/compact-010/source.min.py --depth 4 --limit 12
```

This compares scores *and* node counts. Equal scores with fewer nodes is a sound
optimisation. Different scores mean a bug in the search or the table — not
"better play". This is what caught the three real bugs in the TT work:

1. PVS re-search used `-a - 1` as a window bound, which is invalid when
   `a == -INF`.
2. MVV-LVA ordering key was missing its negation, sorting captures **worst
   victim first** and blowing nodes up 2.5–6×.
3. An aborted depth iteration's partial best move was being discarded.

Use `--nodes` generously in this harness (it sets `depth`, so the node cap is
irrelevant). Recover a built engine to a callable file with:

```bash
./.venv/Scripts/python.exe scripts/recover_entry.py \
    artifacts/builds/compact-010/source.min.py artifacts/baseline/candidate.py
```

`scripts/recover_entry.py` also unpacks a shipped `main.py`: it reads the
latin-1 payload, matches `lzma.decompress('<literal>'.encode('l1'))`, decompresses
it, and cuts the env driver so importing the module does not try to reach
`MAKEFUN_ENV_URL`.

### Tier 3 — head-to-head match (minutes)

```bash
./.venv/Scripts/python.exe scripts/selfplay_match.py \
    --a artifacts/baseline/old_engine.py \
    --b artifacts/builds/compact-010/source.min.py \
    --nodes 25000 --games 8
```

python-chess is the referee; both engines only choose moves. This measures
strength, not legality. Treat small results as anecdotes: 8 games cannot resolve
50 Elo.

Or run it through the arena, which stores results and produces a report:

```bash
./.venv/Scripts/python.exe -m arena.cli duel old new --games 8
./.venv/Scripts/python.exe -m arena.cli standings
```

`duel` takes bot **ids from `config/engine-registry.yaml`**, not file paths. To
match two arbitrary recovered sources, either register them or use
`scripts/selfplay_match.py` (Tier 3). A report is written to `artifacts/reports/`
automatically after every scheduled run; print its path from the command output.

### Tier 4 — the official trial (the only absolute measurement)

```bash
./.venv/Scripts/python.exe -u -m arena.cli trial \
    --bot submission/main.py --trial 0 --label compact010 --timeout 900
```

- Takes ~380 s at 25k nodes. Run it **backgrounded** and poll the log; a SYNC
  command caps out around 295 s.
- Writes `artifacts/trials/trial-0-<label>.json` and a trace directory under
  `artifacts/traces/`.
- **`trial-0` is deterministic per build.** The same bytes reproduce the same
  six games and the same Elo. Different bytes give a different result; there is
  no run-to-run noise to average out at this trial index.
- Spends a contest attempt. 5/day, 10 total. `forge test --official` spends one
  too — do not run it casually.

---

## 9. What has been tried, and what it taught us

Three separate changes were built, measured and **rejected**. All are preserved.

### A. Cheap search: TT + killers + MVV-LVA (+ PVS, dropped)

Implemented in `engines/compact/engine.py`, preserved as
`artifacts/baseline/new_engine.py` and `artifacts/builds/compact-00{2,7,8}/`.

- Transposition table: plain `dict` keyed by Zobrist hash, entries
  `(depth, flag, score, move)`, mate scores excluded.
- Killer moves: `KL[ply & 63]`, two per ply.
- MVV-LVA capture ordering.
- Aborted-iteration best-move retention.
- Draw contempt (`dsc`) on repetition / 50-move.

Measured: **25–62 % fewer nodes at identical fixed-depth scores** (e.g. 5,385 vs
8,404; 8,544 vs 22,338; 3,432 vs 4,286). Sound and efficient.

Result: **876 → 997 Elo**, never above 1,191. The contempt toggle was A/B tested
and proved a **complete no-op** in these games — `compact-008` reproduced
`compact-007`'s plies game for game (71/109/116/79/60/53). Contempt was not the
cause.

Root cause of the regression: at 25,000 nodes neither the baseline nor the TT
build completes depth 6 — both stop at `nodes = 25001`. The node savings therefore
buy **no extra completed ply**. All they change is which moves get ordered first
and which aborted-depth move gets played, and that changed play for the worse
against this specific house ladder.

### B. Evaluation terms: passed pawns + rook activity

Built as `compact-009` (3,992 B), preserved in `artifacts/builds/compact-009/`
and `artifacts/baseline/eval_engine.py`.

- Passed pawn: `+3 * d^2` where `d` is the advance distance, if no enemy pawn on
  the file or either adjacent file ahead. A 7th-rank passer is +108 cp.
- Rook activity: `+20` on a fully open file, `+8` on a semi-open file.

Both terms were verified before the trial: a lone a5 passer moved the eval
132 → 180 (+48 = 4² × 3), an open-file rook 500 → 520, and play changed in one
book position (`d2d3` → `f1e1`).

Result: **Elo 708** (0 W, 1 D, 5 L). Worse.

Why: with an effective depth of 5 and flat piece values, a 108 cp passer bonus
pulls the search away from material balance. The engine plays for pawn structure
it cannot convert, and the solid draws that produced 1,191 turn into losses.

### C. 60,000 nodes on the baseline engine

`compact60`: **Elo 997** (1 W, 1 D, 4 L) in 964 s. More search, worse score. Same
lesson as A.

### The pattern

Every attempt to make the engine *stronger* by conventional means made it *score
worse*. The scoring function pays for draws; the shipped engine's shallow, solid,
material-first play is what earns them. This is not noise you can average away
within a single trial, but it is also only six games — do not over-fit to it.

### Unmeasured ideas, in rough order of expected value

1. **Lower the weights of the eval terms** rather than removing them:
   `d^2` instead of `3*d^2`, `+8/+3` for rooks. They may then nudge instead of
   dominate. Cheapest single experiment left.
2. **Draw bias in the search**: value a repetition slightly *above* 0 when the
   static eval is favourable, instead of flat 0. Directly targets the metric.
3. **Reduce the node budget** (e.g. 8–12k). If depth 5 is all that completes
   anyway, spare nodes change nothing; a smaller budget may pick more stable
   moves and runs faster, buying trial time.
4. **Opening-book awareness**: the trial uses 8-ply kit openings. The engine
   currently spends its budget re-deriving known theory.
5. Restore the TT **only** if you also raise `nodes` enough to complete depth 6,
   where the savings convert into a real ply. That needs a byte-cost plan first.

---

## 10. Traps that will cost you an hour each

- `forge build` writes `submission/engine.py` **as a side effect**. It is in
  `.git/info/exclude`, but it makes `forge audit` report drift and makes the
  snapshot 15 KB. Always `rm -f submission/engine.py` after a build.
- The official compressor must run with **cwd inside the entry repository**.
  `forge` does this for you; do not call `makefun.mjs` by hand from elsewhere.
- `forge build`'s LZMA `estimate` is labelled `official: false` and is
  pessimistic (it predicted 4,192 B for a 3,992 B build). Only the kit's number
  counts.
- `forge build` defaults to `--nodes 60000`. If you omit `--nodes 25000` you get
  a different, weaker entry. Always pass it explicitly.
- Rebuilding from unchanged source is **byte-identical**. If a rebuild changes
  the digest, something in the render path changed — investigate before testing.
- The trial result is a property of the exact bytes. `compact-007` and
  `compact-008` scored the same 997 with identical plies because the contempt
  change was a no-op, not because the trial is cached.
- `forge test --official` runs a **real** trial. Use `--skip-snapshot` and no
  `--official` for the ordinary gates.
- Do not "fix" a failing gate by relaxing the assertion. The perft and rules
  gates exist because a single illegal move forfeits a game.
- Python must be `./.venv/Scripts/python.exe` from the repo root. The system
  interpreter is not the one with python-chess installed.

---

## 11. Release path (not yet done)

Nothing here is authorised to run without the user's explicit approval.

1. Finish the entry at `submission/` (currently `ec66595`, clean).
2. Confirm `submission/` holds only `main.py`, `LICENSE`, `README.md`.
3. Create the entry repository **outside** this lab and push `ec66595` there.
4. `forge audit` against that committed tree.
5. Run `python -P -s main.py` from `submission/` once — it must fail only with
   the expected "no environment" message, proving the stub unpacks.
6. Check the attempt budget and the deadline (2026-11-24T17:00:00Z).
7. Get human sign-off for the actual submission. Never submit on your own.

`docs/RELEASE_CHECKLIST.md` is the ordered version of this list. Follow it top
to bottom and stop at the first red item.

---

## 12. Command cheat sheet

```bash
PY=./.venv/Scripts/python.exe

$PY -m pytest tests -q                                   # 40 lab tests
$PY -m arena.cli bots                                    # registered bots
$PY -m arena.cli book                                    # opening suites
$PY -m arena.cli duel material compact --games 4
$PY -m arena.cli round-robin --games-per-pair 2
$PY -m arena.cli probe --fen "<fen>" --bots compact,defensive --nodes 20000,100000
$PY -m arena.cli standings
$PY -m arena.cli replay --experiment <id>
$PY -m arena.cli serve                                   # dashboard :8000

$PY -m forge.cli build --id compact-010 --engine compact --nodes 25000
rm -f submission/engine.py
$PY -m forge.cli audit
$PY -m forge.cli test --engine compact --nodes 25000 --skip-snapshot
$PY -m forge.cli test --official                         # spends an attempt
$PY -m forge.cli report --id compact-010
$PY -m forge.cli grade --driver docker                   # blocked: no Docker

$PY scripts/search_equivalence.py --old A --new B --depth 4 --limit 12
$PY scripts/selfplay_match.py --a A --b B --nodes 25000 --games 8
$PY scripts/recover_entry.py submission/main.py artifacts/baseline/recovered.py
$PY scripts/extract_book.py                              # rebuild openings.json

$PY -u -m arena.cli trial --bot submission/main.py --trial 0 \
    --label compact010 --timeout 900                      # ~380 s, backgrounded
```

---

## 13. One-paragraph summary for a fresh agent

The lab works, the gates are green, and the shipped entry is the strongest build
measured so far at 1,191 Elo. Three plausible improvements — a faster search, a
richer evaluation, and a bigger node budget — were each implemented, verified
correct, and each scored **worse** against the official ladder, because this
contest's scoring pays for draws and the baseline's solid shallow play is what
produces them. The engine is not short of search depth or eval terms; it is
over-performing its own simplicity and every "fix" perturbs it. If you change
anything, change one thing, price the bytes first, run `forge test`, and spend
an official trial only when the local evidence is genuinely new. Restore
`submission/main.py` to `ec66595` before you finish if your change does not beat
1,191.
