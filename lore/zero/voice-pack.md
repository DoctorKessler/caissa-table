# Zero — authored voice pack

Status: **authored and wired; candidate audio generated for the intro, reactions
and fixed scripted fallbacks, not approved.** The introduction auto-plays once at
the start of a fresh training block, or with `CAISSA_ZERO_INTRO=1` in
development. Candidate clips exist under the matching `candidates/` directories;
none is approved and none is used unless `CAISSA_ZERO_AUDITION=1` is set.

Source files:

- `opening.json` — the 13-beat introduction; the two text-only bank lines are excluded from voice generation.
- `opening.md` — the human-readable script; tests keep it aligned with the
  runtime JSON.
- `commentary.md` — chess commentary with explicit backend evidence gates.
- `reactions.json` — short reactions for immediate authored delivery.
- `scripted-lines.json` — the fixed model-free fallback lines, matched to voice
  clips by exact normalized text.
- `personality.md` — character definition, relationship, narrative rules and
  commentary constraints.

No new artwork, pose or animation state was added. Every cue resolves against
the existing eleven approved poses in
`game/godot/assets/poses/zero/registry.json`. Audio candidates are generated,
unapproved review material, not an approved voice set.

## Introduction shape

The introduction is deliberately split into separately authored clips. The
engine owns the pause between beats, so a player question or an interruption can
stop the sequence cleanly without cutting a single 90-second file.

| Beat | Clip id | Pause after | Presentation request | Resolved pose |
| --- | --- | ---: | --- | --- |
| 01 | `zero_intro_01_uncle_rad` | 600 ms | Excited / Eureka | `eureka` |
| 02 | `zero_intro_02_this_side` | 450 ms | Happy / Welcoming | `talking_2` |
| 03 | `zero_intro_03_face` | 650 ms | Amused / Self-deprecating | `talking_5` |
| 04 | `zero_intro_04_why_here` | 700 ms | Neutral / Explaining | `talking_1` |
| 05 | `zero_intro_05_chess` | 450 ms | Pleased / Presenting | `talking_1` |
| 06 | `zero_intro_06_observing` | 700 ms | Amused / Teasing | `talking_5` |
| 07 | `zero_intro_07_why_trouble` | 850 ms | Hesitant / Withholding | `arms_folded` |
| 08 | `zero_intro_08_better_prepared` | 850 ms | Concerned / Reserved | `hands_clasped` |
| 09 | `zero_intro_09_coty_believes` | 700 ms | Sincere / Neutral | `neutral_1` |
| 10 | `zero_intro_10_looking_forward` | 650 ms | Happy / Relaxed | `talking_2` |
| 11 | `zero_intro_11_shall_we_play` | 0 ms | Confident / Inviting | `talking_2` |

The JSON stores semantic `emotion` and `intent` tags, not pose ids:

- `surprised` + `insight` resolves to `eureka`.
- `pleased` + `invite` resolves to `talking_2`.
- `amused` + `humor` resolves to `talking_5`.
- `neutral` + `explain` resolves to `talking_1`.
- `confident` + `present` resolves to `talking_1`.
- `guarded` + `evaluate` resolves to `arms_folded`.
- `concerned` + `wait` resolves to `hands_clasped`.
- `neutral` + `statement` resolves to `neutral_1`.

`thinking` is a registered pose but is not speaking-compatible. Beat 07 therefore
uses `arms_folded` as the speaking-compatible expression of hesitation and
withholding. If a future silent beat is inserted before the line, `thinking` can
hold there; the spoken beat still resolves to an approved speaking pose. Do not
change the registry to make `thinking` speak.

The `talking_2` repetition at beats 10 and 11 is intentional: the first is
relaxed warmth, the second is the invitation that hands the table back. The
performance, not a different asset, creates the distinction.

## Voice clips

`opening.json` gives each beat a stable `clip_id` under
`res://assets/voice/zero_intro`. One candidate WAV per beat now exists under
`candidates/`. Approved clips, if any are ever added, belong under `approved/` and take precedence. A missing approved clip falls back through the candidate
(only in audition mode) to live Chatterbox synthesis. The per-beat request
already prevents one giant concatenated performance. In a debug build, F9
replays the sequence and F11 skips it; F10 is the interaction diagnostics
toggle.

`lore/zero/voice-manifest.json` records the source text hash, voice, model,
configuration, path and duration for every candidate. The measured intro
candidate audio is 91.62 s; with the authored 6.55 s of pauses the sequence is
about 98.2 s, above the 75–90 s target. Audition and a possible brisker retake
are still required. Generating a candidate never marks it approved and never
overwrites an approved clip.

The target is **75–90 seconds** including the authored pauses. The script is
roughly 250 words; the target requires a natural, fairly brisk conversational
read rather than a solemn trailer delivery. Do not pad the pauses to force the
duration.

## Fixed scripted fallback lines

`scripted-lines.json` contains the nine fixed, model-free lines produced by
`ScriptedDialogueProvider`: a default greeting, the direct-question refusal,
inactivity, missing evaluation/hint evidence, no last move, insufficient
performance evidence, the assistance prompt and the unknown-trigger fallback.
Each has a stable `clip_id` under `res://assets/voice/zero_scripted`, with
candidates in `candidates/` and approved clips in `approved/`.

`ScriptedVoicePack` matches the requested speech text exactly after trimming,
lower-casing and collapsing whitespace. A changed line therefore falls back to
live Chatterbox synthesis rather than playing the wrong recording. Approved clips
work by default; candidates are used only with `CAISSA_ZERO_AUDITION=1`. The nine
candidates total 39.26 s of audio. Fact-bearing lines (moves, results,
evaluations, hints, performance figures and task greetings) are not in this pack
and remain live-synthesized or cache-backed.

## Second-playthrough direction

The words do not change. The player's understanding does. The following lines
are the load-bearing ones:

- "from this side of the conversation"
- "not operating with much of a face at the moment"
- "a little box of text that Coty occasionally reads to you"
- "why Coty went through all this trouble"
- "when we're both a little better prepared for the conversation"
- "I've been looking forward to this for longer than you might imagine"
- "Coty believes in you, Uncle Rad."

Each beat has a `replay_note` in `opening.json` for the voice actor and future
scene direction. These notes are authorial subtext. They must not become a
second, knowing performance on the first pass.

## Commentary and reactions

`commentary.md` is a selection bank, not a prompt. Every entry names its verified
backend fact. It is intentionally stricter than the prose:

- No entry fires from the model's impression of a position.
- No entry invents a threat, tactic, mate, evaluation, sacrifice or history.
- A "material advantage" line requires the signed material fact.
- "Missed mate" and "only move" require a fresh analysis at the current version.
- Personal lines require the relevant narrative gate or accumulated evidence.
- A line with no matching gate is silence, not a model paraphrase.

`reactions.json` contains the short immediate lines. They are useful for the
performance path because they need no LLM inference. They still require their
gate: "Excellent move" cannot play merely because the player moved.

## What is intentionally not here

- No new pose, silhouette, animation or camera preset.
- No alternate timeline, tournament reveal or sacrifice disclosure.
- No claim that Coty's assessment is only about chess.
- No approved recorded audio. Intro, reaction and scripted-line candidates need
  a human performance and rights review before any of them moves to `approved/`.
- No alternate line or rewritten exposition for a second playthrough. The words
  stay identical; the engine only replays the authored beats.
