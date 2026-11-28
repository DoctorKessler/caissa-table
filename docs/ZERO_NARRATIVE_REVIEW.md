# Zero narrative and progression review

Review date: 2026-11-27. Scope: the 30-game training ledger, disclosure tasks,
authored opening, reactions, scripted fallback lines and immersive UI.

## Delivery and gates

- The owner-supplied campaign beat sheet is archived at
  `lore/zero/narrative-beat-sheet.md`. The playable training arc now has
  text-only, profile-receipted beats for an initial recorded game, a genuine
  practice loss, the public Accord account and disclosed memory compression.
  An explicit nickname-origin question uses `rad-007`, only when audible, and
  does not specify the original research task. Unsent eligible beats are
  considered again at safe pauses; no beat needs the player to lose in order
  to see the public Accord account.
- The variant facts stay locked until the corresponding encounters and
  prior-candidates revelation exist. Other proposed acts, trust branches,
  investigation, final series and endings are not implemented. The current
  pressure-phase Board disclosure still follows the existing training task, not
  a dimensional-visit event; that event and its ordering need campaign work.

- The introduction is an 11-beat authored sequence on a fresh training ledger;
  it can be skipped and interrupted. It is not persisted as delivered until a
  completed game exists, so a restart before the first completed game can replay it.
- A completed match is archived before training progress is recorded. The
  immersive screen offers Next game after completion. The current task and count
  are visible in the status card. A failed archive prevents rating and training
  progression; a training-ledger write failure is reported to the player. The
  status card offers Retry saving game for both failures while the finished
  match remains open. Successful steps are not repeated in that session. A
  completed-match checkpoint persists across restart until the archive and
  training ledger are both saved.
- Counts 1, 2, 6, 7, 12, 18, 21, 22, 26 and 30 can produce a short text-only
  conversation moment. Available task prompts appear at their threshold and in
  the status card. Disclosure beats are chosen after a chat task advances, and
  require the exact fact to be present and audible. New beats are chat text; they
  are not yet voiced or queued through the character interaction coordinator.
- Five tasks gate disclosure independently of game phases. A player can complete
  games while postponing conversation; story facts remain gated until the tasks
  are completed. Reflection recognition is deliberately conservative and may
  excludes question-shaped replies and requires at least three words with a
  first-person marker. It may still misclassify some conversational replies.
- The player-facing Journal uses reviewed sections unlocked by completed,
  identified authored deliveries. Existing completed chess lessons migrate only
  from matching player-owned lesson receipts and verified game records; legacy
  transcript lines are retained but are not treated as proof. Other topics need
  their own reviewed content and delivery events. Selected offline lore answers
  require their exact facts. A final assessment disclosure beat uses
  Coty's stated selection criteria, without disclosing his withheld motive.
- Phase names and the final assessment follow the training ledger. The phase
  schedule labels later games as pressure, but this review does not establish
  that the engine difficulty actually changes between phases.
- Offline scripted chat now answers a small set of lore topics only when the
  required facts are audible. Player-origin lesson requests and accepted lesson
  answers enter conversation memory; debug acceptance and stress prompts do not.
  Those automated free-form prompts also do not advance the production narrative
  task track. A local embedding model searches the full player conversation
  archive after background indexing. While indexing or if the service is down,
  the former bounded local-model and lexical retrieval remains the fallback.
- A resumed match restores legal move history, side and assistance, recent chat,
  and a phase-sensitive text greeting. A separate visit timestamp permits a
  greeting after a completed game. Return greetings have no generated audio.

## Authored conversation assessment

The opening establishes warmth and dry humor effectively, especially the
face-to-face joke and Coty's confidence. Its long explanatory fourth and sixth
beats are more formal than spontaneous speech, and the sequence speaks for a
long time before the player can respond. The existing interrupt and skip paths
help, but interactive pauses would improve its conversational rhythm.

The short reactions read naturally in isolation, though repeated generic praise
and disappointment can become predictable. Their verified-fact gates are more
important than adding variety without evidence. The fixed fallback lines are
clear about uncertainty but several sound like interface diagnostics, especially
the direct-question fallback listing unavailable toolbar actions. Their exact
wording is tied to prerecorded clip lookup; this pass leaves those recordings
and text aligned. A later rewrite should regenerate and approve matching clips.

The added prompts avoid the prior contradictory instruction to finish another
game after the threshold was already reached. Personal details come from the
project owner's 2026-11-27 additions; the musings avoid inventing favorite
teams, specific statistics, songs, or shared incidents.

## Remaining acceptance

The 30-game backend, disclosure gates and reloads at games 2, 7, 22 and 30 are
covered by automated tests. Retry state is exercised with simulated archive and
training failures. A full 30-game playthrough and a failure/retry through the
immersive Godot UI remain unverified. The milestone lines remain text-only
while the project owner prepares further lore.

## Journal audit follow-up (2026-11-28)

The raw canon identity, role and motivation previously bypassed individual
disclosure gates in the model prompt. The prompt now uses a neutral persona
header and continues to serialize only currently audible facts. The journal
uses reviewed entries and completed delivery receipts rather than transcripts or
the audible-fact availability list. Historic model dialogue remains a record of
what was said, not proof that the statement was correct. The prologue bank
subsequently deferred the public Accord and cosmic Board disclosures beyond this release.
The completed prologue locks immediately after game 30. The final task prompt
now asks the player to finish the thirtieth game rather than inviting an
unreachable post-lock question. The legacy final insight task remains unreachable
in normal play; future chapters should define what replaces that disclosure gate.
