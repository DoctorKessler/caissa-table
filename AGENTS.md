# AGENTS.md

Rules for any agent working in this repository. They are not style advice; they
protect a contest entry with a hard byte budget and a fixed deadline.

## Two products, one direction

- The **lab** is everything outside `submission/`. It may use python-chess,
  pytest, FastAPI, SQLite — anything.
- The **entry** is `submission/main.py`. It must run with `python -P -s main.py`
  on Python 3.13 with the standard library only. It must never import or read a
  lab file, and it must never be edited by hand: generate it with
  `python -m forge.cli build`.
- Never copy lab code into `submission/` by hand. The packer is the only path
  from source to entry.

## Hard gates (all must pass before any release)

1. `python -m forge.cli build` succeeds and writes `submission/main.py`.
2. `main.py` ≤ 4,096 B; snapshot ≤ 8,192 B; every file ≤ 4,096 B.
3. `python -m forge.cli audit` passes against the **committed tree**
   (`git ls-tree`), not the working directory.
4. `python -m forge.cli test --official` passes: perft, protocol, limits, replay.
5. The engine's move choice depends only on `(fen, history, limits)` — never on
   the clock, the OS, the hash seed, or any network.

## Never

- Submit, publish, create accounts, use wallets or spend quota. Those need the
  user's explicit approval for each action.
- Edit the kit under `kit/`. It is the integration authority; patch around it.
- Bypass the compressor: the official `makefun.mjs compress` is the only packer
  whose output may be shipped. `forge/pack.py`'s LZMA number is an estimate and
  is labelled `official: false`.
- Add a dependency to the entry. `forge.audit_source` rejects non-stdlib imports,
  clock reads, file opens, `eval`, `exec`, sockets and subprocesses; do not
  weaken the list to make a build pass.
- Claim the official grade ran when Docker was unavailable. Report it as blocked.

## Determinism

- Fixed node budget (`nodes`) per move, no iterative clock cutoff.
- Opening books are data (`config/openings.json`), not engine state.
- Any engine change invalidates prior measurements: re-run the trial and record
  the manifest hash with the result.

## Working style

- Run Python as `./.venv/Scripts/python.exe` from the repository root.
- Keep the lab tests green (`pytest tests -q`). A red gate is a stop sign.
- Record experiments in `artifacts/` (manifests, reports, SQLite). Delete nothing
  that a report cites.
