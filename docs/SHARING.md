# Sharing a bot with a tester

Two audiences: a friend who just wants to play the bot, and the arena, which
needs the same bot to be reproducible. Both use one pinned engine plus a small
settings file, so what your friend plays is what the lab measured.

## Build a package

```bash
python scripts/pack_bot.py --bot caissa-fast --name "Kestrel (test)" --out dist
```

That writes `dist/kestrel-test.zip` (~45 MB) containing:

| File | Purpose |
| --- | --- |
| `engine/caissa.exe` | Pinned Caissa 2.0 (MIT), hash in `NOTICE.txt` and `docs/SOURCE_LEDGER.md` |
| `uci_bot.py` | UCI shim: forces `go nodes N`, applies the bot's UCI options, renames the engine |
| `bot.json` | Bot name, engine path, node budget, options |
| `play.bat` | Double-click launcher for a GUI |
| `README.md` | The tester's instructions |
| `NOTICE.txt` | Upstream MIT license text |

## What the tester does

1. Install [Cute Chess](https://cutechess.com/) (free) or any UCI-capable GUI.
2. Add an engine pointing at `play.bat`.
3. Play. The bot ignores the clock and always spends its fixed node budget, so
   its strength is the same on their machine as in the arena.

They need Python 3 on PATH because the shim is Python. That is the one install
cost; it is also what lets a bot carry a personality later without shipping a
new engine build.

They send back PGNs plus a line per game: too strong, too weak, predictable,
weird, fun.

## Why this is legitimate

- **The bots only ever produce legal moves.** The arena referee validates every
  move and records a forfeit for anything else; after the UCI position fix a
  20-game match has no illegal-move forfeits at all. A bot cannot "accidentally
  cheat" through the engine path.
- **Engine use is cheating only in rated human games.** If a bot plays online it
  must do so as a declared bot account (Lichess Bot API), never as a human
  account in rated games. Inside our own game, an opponent that cheats is a
  fictional mechanic and affects nobody's rating.
- **Distribution is clean.** Caissa and its net are MIT; the package ships the
  license text and the engine hash. No GPL tool (Stockfish, cutechess-cli) is
  bundled in a bot share package. The playable game is separate: it may ship
  Stockfish only as an independent UCI executable with the GPLv3 source/offer
  and notices for that exact build.

## Online play

- **Lichess is free for bots.** Upgrading an account to BOT costs nothing; it
  needs an API token with `bot:play` scope (see `LICHESS_BOT_TOKEN` in `.env`)
  and a process that keeps the bot connected, so it is a hosted bridge rather
  than a zip.
- **chess.com has no third-party bot API**, so it cannot host these bots. PGN
  export is the only chess.com-compatible handoff.
