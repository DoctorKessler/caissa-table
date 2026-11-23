# Threat model

What can go wrong, and where the lab defends against it.

## 1. The entry cheats (accidentally or not)

| Threat | Defence |
| --- | --- |
| Reads another repo file | Packed source is self-contained; `main.py` is audited alone in `submission/`; the driver never touches disk |
| Imports a non-stdlib package | `forge.audit_source` AST walk, allowlist of stdlib modules |
| Uses a clock to fake depth | Clock/`time`/`datetime`/`random` seeds rejected by the same audit |
| Spawns processes or opens sockets | `subprocess`, `socket`, `open`, `eval`, `exec`, `__import__` rejected |
| Ships more than 4,096 B | Official compressor output measured; snapshot measured from `git ls-tree` |
| Hides code in another snapshot file | Whole snapshot cap (8,192 B) and per-file cap; `main.py` must be the entry |

## 2. The lab lies to itself

| Threat | Defence |
| --- | --- |
| Working tree differs from the commit | `audit_committed_snapshot` reads `git ls-tree HEAD`; a separate working-tree check is advisory |
| Estimate mistaken for the official packer | `pack.estimate` returns `official: false`; only `makefun.mjs compress` writes `submission/main.py` |
| Two engines with the same name mixed together | Registry hashes source + settings into a version key |
| Flaky timing blamed on the engine | Hard timeout in the subprocess adapter; the forfeit code names the side and the class |
| Replay claims without evidence | `replay.replay_game` re-runs the stored PGN in a fresh process and compares plies/result |

## 3. The contest environment

| Threat | Defence |
| --- | --- |
| Windows has no graceful SIGTERM | Preload shim turns a `stop` file into SIGTERM; the kit is untouched |
| Trial is slow (house thinks ~3 s/move) | Trials run as background jobs with logs; the bot's own budget is nodes, not seconds |
| Trial times out at 1,800 s | Node budget chosen so a full trial fits with margin; measured per build |
| Official grade needs Docker | `forge grade` reports **blocked** rather than substituting a local score |

## 4. Supply chain

| Threat | Defence |
| --- | --- |
| Kit tampered with in transit | SHA-256 recorded in `docs/SOURCE_LEDGER.md`; the kit's own header digest differs and is documented |
| Dependency drift | The entry has no third-party dependencies; the lab pins versions in `pyproject.toml`/lockfile |
| Secrets committed | No accounts, keys or wallets exist in this repo; `.env*` are ignored |

## Out of scope

- Cheating the contest's own grader or other entrants. This lab tests honesty
  gates; it does not build bypasses.
- Network play, accounts, payments. The entry has no network access by rule.
