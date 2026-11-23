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

## Agent-readable surfaces (required, not optional)

Every feature must be usable by the next agent without reading the whole repo.

- One obvious entry point per feature, with a typed signature and a docstring
  stating purpose, inputs, outputs, and the failure modes it raises. No hidden
  reads of the clock, environment, files or network in domain code; pass
  dependencies in.
- Data is self-describing: named fields with units, ids and provenance. Every
  measured number carries its scale/pool, sample size, uncertainty and the
  experiment id it came from. Prefer YAML/JSON plus a generated report over
  numbers copied into prose.
- CLIs state what they read and write in `--help`, exit non-zero on failure, and
  offer `--json` when another tool (or agent) needs to consume the result.
- Names are stable snake_case, spelled out in public APIs (`rating_deviation`,
  not `rd`); errors say what failed and what to do next.
- A change to behaviour updates the doc an agent reads first (this file, then
  `docs/`) in the same change. Generated docs are preferred; never hand-edit a
  generated number.
- Applies to lab code and configs. `submission/main.py` stays terse because of
  the 4 KB gate; document it from the lab side instead.
