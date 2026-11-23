# Release checklist

Run in order from the repository root. Stop at the first red item.

## 1. Source and gates

- [ ] `python -m pytest tests -q` — all green.
- [ ] `python -m forge.cli build --id <id> --engine compact --nodes <n>` — succeeds.
- [ ] `python -m forge.cli audit` — `ok: true`, committed tree, `main.py` ≤ 4,096 B.
- [ ] Manifest recorded under `artifacts/builds/<id>/manifest.json`.
- [ ] `main.py` runs alone: `cd submission && python -P -s main.py` fails only with
      the expected "no environment" message, proving the stub unpacks.

## 2. Behaviour

- [ ] `python -m forge.cli test --official` — perft, protocol, limits, replay.
- [ ] Two fresh replays agree (different `PYTHONHASHSEED`).
- [ ] Peak RSS well under 512 MB; worst move well under 10 s at the node budget.
- [ ] Illegal/absent move and timeout paths forfeit with distinct codes.

## 3. The real environment

- [ ] `python -m arena.cli trial --bot submission/main.py --trial 0 --import`
      completes inside 1,800 s and imports six games.
- [ ] Score recorded (`artifacts/trials/<id>.json`) and above the 1,154 floor.
- [ ] Report generated and linked from the run notes.

## 4. The entry repository

- [ ] `submission/` contains **only** `main.py`, `LICENSE`, `README.md`
      (`engine.py` stays in `.git/info/exclude`; it is not part of the entry).
- [ ] `git -C submission log` shows the reviewed commit; `git status` clean.
- [ ] The repository is created **outside** this lab and the commit is pushed there.
- [ ] No secrets, no absolute paths to this machine, no references to lab files.

## 5. Human sign-off (never automated)

- [ ] The user explicitly approves submitting to the contest.
- [ ] Attempt budget checked (5/day, 10 total); the attempt is recorded.
- [ ] Deadline 2026-11-24T17:00:00Z still in the future.
