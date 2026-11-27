# Phase 4.5 — manual playtest checklist

These are human checks. None of them is proven by the headless smoke, the unit
tests or the automated soak. Mark each item with the build, date and observer.

## Setup

- [ ] Build `game/godot/CaissaGame.sln` and launch the game windowed with real
      audio (not `--headless`).
- [ ] Chatterbox is running and `/health` reports `ready=true`; or accept the
      text-only path and record that voice was unavailable.
- [ ] For a fresh first-meeting run, use a user-data directory with 0 completed
      games. `CAISSA_ZERO_INTRO=1` forces the authored opening for this test.
- [ ] Record the build id, git status and the voice manifest path.

## Automated intro regression

This headless verifier is the repeatable form of the completion, skip and
interrupt checks. It builds the game, runs three real `Main.tscn` sessions, and
exits nonzero unless the logs show:

- completion at **11/11 Completed**;
- auto-skip at **1/11 Skipped** with no further beats;
- an interruption followed by a resume to **11/11 Completed** in the same session.

```bash
./.venv/Scripts/python.exe scripts/verify_zero_intro.py
```

Logs are written to `tmp/zero-intro-verification/`. Use `--scenario skip` while
iterating, `--json` for machine output, or `--no-build` to reuse the current
assembly. This automated check does not replace the human audio, visual, capture
or approval checks below.

## First meeting

- [ ] All 11 beats play in order and each pose matches
      `lore/zero/voice-pack.md`.
- [ ] No line is cut off, concatenated or skipped; the authored pauses feel
      deliberate rather than stalled.
- [ ] The measured candidate audio (91.62 s before pauses) is compared with the
      75–90 s target; note whether the pace needs a retake.
- [ ] Ask a free-form question during a beat. The current beat stops, the answer
      plays, and the remaining introduction resumes from the cut-off beat.
- [ ] Press **Skip introduction** during a beat. Audio and the remainder stop;
      the chat remains usable and the intro does not restart on the next game.
- [ ] Start a new game during the introduction. Old audio/callbacks stop and the
      new session's opening does not inherit the previous sequence.
- [ ] Press `F9` in a debug build to replay the intro; `F11` skips it; `F10`
      still opens the interaction diagnostics.

## Voice audition and approval

- [ ] Run with `CAISSA_ZERO_AUDITION=1` and confirm the log reports
      `clip_status=candidate` and playback durations match the candidate WAVs.
- [ ] Audition every intro candidate, every reaction candidate and every fixed
      scripted-line candidate. Compare against the authored performance notes and
      `replay_note` subtext.
- [ ] Decide: approve, retake, or reject. Only a human may move a candidate into
      `approved/` and update `voice-manifest.json` to `status: approved`.
- [ ] Do not use candidate audio for a public build; candidates are excluded from
      the export preset.

## Reactions and evidence

- [ ] A new game after the introduction plays the `new_game` authored reaction
      without waiting for the LLM.
- [ ] A move-quality reaction does not fire without its named verified fact;
      check the interaction log for the trigger and selected id.
- [ ] Ask for an evaluation/hint when Stockfish is stale. Zero must say it has no
      fresh evidence and must not invent a score or move.
- [ ] Ask "How am I doing?" with 0 completed games. Zero must not invent a grade
      or a losing streak.
- [ ] After a loss, ask about the current game and then about overall progress.
      The current result and the historical record must be described separately.
- [ ] Ask about a move from an earlier position; Zero must not present it as the
      current move.

## Capture and report

- [ ] Capture the player-facing states: intro beat, interruption, skip, new-game
      reaction, insufficient-evidence answer, historical-progress answer.
- [ ] Record any visual overlap at 1280×820 and 1024×656, and any audio crackle,
      clipping or late start.
- [ ] Record whether this was a fresh profile, how long the session lasted, and
      whether the human or the harness drove it.
- [ ] Do not claim a 60-minute human session, clean-target packaging or approved
      voice rights unless the corresponding check was actually performed.
