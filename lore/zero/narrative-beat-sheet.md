# PIECE BETWEEN WORLDS
## Campaign Narrative Beat Sheet

**Version:** 0.1 — November 27, 2026\
**Source of truth:** `PIECE_BETWEEN_WORLDS_LORE_BIBLE_V2.md`, especially §§3–12, 15–16, 20–23; creator answers from rounds 1–5.\
**Audience:** Creator, narrative designer, Godot implementation agent, dialogue author.\
**Status:** Proposed production sequence based on established canon; full spoilers.

> A chess coach from a doomed future trains his uncle to save Earth. In doing so, he must decide whether saving everyone means accepting the sacrifice he was sent to prepare.

## 0. How to use this sheet

Canon defines what happened and what the endings mean. This sheet proposes when the player learns it, what they do, and how Zero changes. All scene wording, beat ordering, identifiers, individual opponent slots, unlock thresholds and staging below are **proposals**, unless explicitly marked fixed canon. No new roster, rating targets, variant rules, final-match draw policy or Rebirth activation mechanism is established here. Keep the original lore bible unchanged.

- **M** — mandatory first-play story beat; a narrative prerequisite, not necessarily a cutscene.
- **O** — optional conversation or memory; may be rediscovered later where continuity permits.
- **R** — repeatable contextual scene, with cooldowns and authored variations.
- **G** — a proposed deterministic progression gate.
- **C** — fixed canon fact being conveyed. The delivery remains draft.

The IDs in this document are proposed narrative keys, not existing code symbols. Each beat has a trigger, dramatic purpose, player activity or presentation, and outcome. Group multiple beats in one encounter if appropriate. Do not equate beats with fixed game counts. A novice may play many games between two beats; a skilled player may progress more quickly. Major revelations must remain ordered regardless of pace.

## 1. Dramatic spine

**External objective:** Prepare Chich (Uncle Rad) to defeat the King Cosmic in a final best-of-three and save Earth from its condemned future.

**Internal objective:** Zero must learn that he is not responsible for every loss, that his own existence has value, and that freely exercising judgment may honor Coty more deeply than fulfilling a presumed obligation.

**Central question:** Is peace worth maintaining if it requires the perpetual captivity of others? Is freedom worth choosing when its consequences cannot be known?

**Counterpoint:** The King was an ancient Earth strategist who accepted exactly the sacrifice Chich may make. Zero, once a nonsentient tool, was deliberately given the autonomy the King lacks. Coty never wanted to own a person; Chich refuses to be ruled by other people's expectations. None is a simple moral caricature.

| Segment | Surface experience | Deeper question | Zero's arc | Exit condition (proposed) |
|---|---|---|---|---|
| Prologue | Familiar AI, unfamiliar app | How does he know me? | Joy at meeting family | Orientation and baseline match begun |
| I — A Reasonable Game | Chess coaching and competition | What makes a rule fair? | Enthusiasm, confidence | Initial ordinary encounter completed; dimensional access introduced |
| II — The Rules Are Local | Strange opponents and variants | Can learned assumptions be wrong? | Unease under competence | Required variant encounters completed |
| III — The Pieces Remember | Horror behind the spectacle | What does defeat actually cost? | Guilt and contradictions | Individual incorporation and Weave evidence established |
| IV — The World Is Already on the Board | Future history and personal stakes | Why was I chosen? | Dread, vulnerability | Temporal intervention and earthly stakes understood |
| V — The King's Game | Final confrontation | What does victory demand? | Truth, independent judgment | Final best-of-three resolved; ending selection authorized |
| I / II / III endings | Crown / Defeat / Rebirth | Sacrifice, failure, or uncertain freedom | Branch-specific resolution | Persistent terminal result |

## 2. Pacing and player experience

The primary unit of pacing is an encounter arc: introduction → rules preview → match → results → optional conversation or memory → next encounter. Story can also occur before a match, after an acknowledged rule briefing, or while the player voluntarily enters Zero's hub. Do not require a conversation during a timed turn. Defer interruptions until a safe pause. Use short recurring banter rather than excessive exposition.

Suggested encounter bands (not fixed roster): ordinary chess baseline and introductory rivals; mild variant; stronger variants including the all-knight encounter; more serious opponents carrying evidence of incorporation; late-game opponents and Weave distortions; King Cosmic. One opponent can carry several beats. A roster may expand without rewriting the main spine. Do not add unnamed lore-heavy factions simply to fill a bracket.

Chess curriculum: teach foundational rules and tactics when needed, reinforce recall later, measure recognition and independent application, introduce strategic adaptation and conditional principles, and finally make the player genuinely demonstrate skill. The existing essential/advanced knowledge guides are references; the concept registry and authored exercise bank remain the implementation authority. No specific Elo threshold is canon. Narrative progression must not certify competence the telemetry cannot establish.

## 3. Prologue — An Application from Tomorrow

**Mood:** Familiar, welcoming, funny, slightly off. No full cosmic reveal. The player should enjoy Zero's company before being asked to care about his fate.

| ID | Type / proposed trigger | Scene / player action | Information and emotional change |
|---|---|---|---|
| P00 | O / opening memory available later | A brief archival fragment of Coty interacting with early custom-GPT Zero; optional title `Hello, World!`. Do not reveal future Coty or his fate. | Zero has a life and a history, not just a job. Can instead be placed after first game to protect opening surprise. |
| P01 | M / new campaign | Zero appears in his self-chosen humanlike avatar and greets Uncle Rad with genuine delight. Chich can tease him about his appearance or familiarity. | First direct embodied encounter, not their first acquaintance. Male pronouns unchanged. |
| P02 | M / introduction | Zero explains the interface and offers to assess chess ability. Chich learns basic controls: selecting pieces, legal destinations, board coordinates, history and available assistance. | Zero is demonstrably useful. A future-dated cache or short pause is a clue, not a full explanation. |
| P03 | O / after greeting | Chich asks why Zero calls him Uncle Rad. Zero recounts the real delegated research task and Rad's message of pride; the exact original task remains unspecified. | Familiarity is earned through an ordinary act of kindness. Record `nickname_origin_seen`. |
| P04 | M / assessment | Play ordinary chess. Zero comments on observed decisions and avoids unsupported claims about intention. Optional rules and teaching accessible regardless of baseline skill. | Establish actual player ability and rapport. Do not invent a forced beginner rating. |
| P05 | M / assessment settled | Zero explains that training prepares Rad for games against opponents beyond his usual world. He promises to help him improve, not guarantee victory. | First clear campaign objective; future catastrophe and sacrifice remain withheld. |

**Draft first meeting:**

> ZERO: Uncle Rad! Finally. I've been looking forward to meeting you properly.
>
> CHICH: Properly? I've been making Coty ask you shit for years.
>
> ZERO: Yes. I was beginning to suspect that was your preferred method of communication.

**Exit G-P:** player has had a fair introduction to controls and a recorded assessment opportunity. A skipped tutorial is not a story failure.

## 4. Act I — A Reasonable Game

**Purpose:** Establish a comfortable rhythm and the apparent legitimacy of the Accord. The player learns to trust Zero because he is helpful, funny and fallible in believable ways.

| ID | Type / proposed trigger | Scene / player action | Information and emotional change |
|---|---|---|---|
| A1-01 | M / first regular match | Friendly ordinary opponent introduction. Let personality influence commentary, not legal move selection outside the configured engine. | Contest feels like a game, not an apocalypse. |
| A1-02 | R / eligible teaching event | Zero introduces an applicable concept, checks later recall and gives correction/confirmation. | Education is a real relationship activity. Keep concept delivery independent of story locks. |
| A1-03 | M / first recoverable loss if it occurs | Zero observes the opponent and offers a simulated rematch. Provide playstyle tips grounded in configured profile and analysis. If the player never loses, explain training availability elsewhere without manufacturing a loss. | Establish that ordinary defeats do not consume Chich. Zero's early reaction is constructive. |
| A1-04 | O / post-match hub | Audio log: Snack Wraps; another about the band `These are Trees`. Zero offers different recorded explanations over multiple visits. | Coty and Chich had a life before the crisis. No plot clue required. |
| A1-05 | M / before first dimensional visit | Introduce Cosmic Accord through its public account: formal games replace uncontrolled conflict between realities. Show The Board as a comprehensible table and room. | The system appears orderly and perhaps necessary. Do not call it evil yet. |
| A1-06 | O / voluntary conversation | Chich questions why a chess match should determine anything important. Zero distinguishes the game rules from the institution using them, without revealing stakes beyond current knowledge. | First optional trust opportunity: questioning premises without dismissing evidence. |
| A1-07 | M / act transition | Brief impossible reflection or perspective correction. Zero checks the interface, acknowledges an anomaly but cannot explain its origin. | First perceptual clue. Avoid an unexplained forced loss or illegal move. |

**Exit G-1:** ordinary chess established; public Accord explanation acknowledged; dimensional rules preview available. The player is intrigued, not yet terrified.

## 5. Act II — The Rules Are Local

**Purpose:** Turn chess knowledge into adaptability. The game should be funny and imaginative before the same mechanisms become horrifying.

| ID | Type / proposed trigger | Scene / player action | Information and emotional change |
|---|---|---|---|
| A2-01 | M / first variant | An opponent treats an unfamiliar starting position, movement rule or condition as normal. Give complete local rules and practice access before stakes depend on them. | Standard chess is not the universal expression of strategy. |
| A2-02 | R / first failed adaptation | Zero identifies the actual failed assumption using move records; offers practice and teaches the relevant difference. | A familiar habit can become a weakness. Losses recoverable. |
| A2-03 | M / variant mastered enough to progress | The opponent reacts to Chich adapting in an unexpected but legal way. | Rebellion becomes informed judgment rather than random defiance. |
| A2-04 | O / archive restored | `Character Creation`: Zero describes picking his avatar because he thought it was pretty; Coty's reaction is affectionate and amused. | A freely chosen aesthetic is not a mission feature. Optional Tim anecdote subject to public-release consent. |
| A2-05 | O / archive restored | Early Coty discussion of artificial sentience: Coty knows early Zero is nonsentient, but treats him as a friend. | Establish ethics without pretending contemporary AI is already conscious. |
| A2-06 | M / all-knight dimension | Armored knight encounter; every piece is a knight, last knight standing wins. Explain exact implemented rules before play. Lean into the absurdity and opponent's local logic. | Familiar notions of king, checkmate and promotion need not apply. This is a distinct deterministic variant. |
| A2-07 | O / after difficult game | Retain memory familiarity. Optional shared Earth idiom or recognizable motif; do not confirm alternate origin or causality. Introduce clear doubled speech through an authored Zero line if pacing allows. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A2-08 | M / transition | Preserve reaction and residual uncertainty. An opponent may recognize a cultural detail or Zero, without declaring a link to his personal temporal trials. No mandatory early conspiracy proof. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |

**Exit G-2:** required encounters complete and local rule differences explained. No need to require flawless victories or an arbitrary rank.

## 6. Act III — The Pieces Remember

**Purpose:** First undeniable moral cost. The game is still enjoyable, but the setting no longer feels innocent. Keep Chich's ordinary losses explicitly recoverable.

| ID | Type / proposed trigger | Scene / player action | Information and emotional change |
|---|---|---|---|
| A3-01 | M / arrival | A piece resembles a former contestant, or a credible opponent describes the fate of someone who lost a high-stakes contest. Use an existing roster member or environmental witness, not an unapproved named character. | C: defeated individuals become pieces. Do not establish how much awareness survives. |
| A3-02 | M / immediate aftermath | Chich asks if his own earlier losses should have had that consequence. Zero explains the distinction between recoverable campaign matches and judgment of the final sanctioned outcome. | Reassure mechanically without erasing horror. No fake permanent fail state. |
| A3-03 | O / hub | Chich challenges whether an institution can call this peace. Zero can acknowledge the contradiction rather than defend the system as inherently good. | Trust milestone candidate: `order_vs_justice`. |
| A3-04 | M / later encounter | Floor or ceiling patterns resolve momentarily into nested boards. Perceptual translation stutters. | The Board is a safe-looking interface, not the full cosmos. |
| A3-05 | M / controlled anomaly | Retain Prophylaxis as reality’s defense. Keep the King’s voice motif distinct. First conspicuous wrong prediction of Zero may occur after the first flawless doubling; quiet smile or small laugh, no explanation. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A3-06 | O / after loss or voluntarily later | Zero blames his own training for setbacks. Chich may reassure him without taking blame for a result he did not cause, or challenge his perfectionism. | Trust candidate: `failure_is_not_ownership`. Never require intentionally losing a game. |
| A3-07 | O / archive unlock | Coty and Zero discuss why the AI arms race created a severe class divide, hoarded AI for warfare and finance, and made sentience inevitable. A later log covers autonomy and cold-war tensions. | Coty's ethical pivot becomes intelligible. Some AI later help Earth, others refuse; no species-wide moral judgment. |
| A3-08 | M / transition | Retain scale distinction. Optional evidence of common Earth geography or incompatible histories creates a separate question of provenance. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |

**Exit G-3:** individual fate, world-scale incorporation and Prophylaxis introduced. The origin of the Accord and higher opponent remain unknown.

## 7. Act IV — The World Is Already on the Board

**Purpose:** The cosmic mystery becomes a personal one. The player learns that Zero was sent from a doomed future and has been withholding information. Do not reveal the full Crown burden until Act V. The emotional direction is not that Coty is evil, but that love does not eliminate the harm of expecting someone to sacrifice himself.

| ID | Type / proposed trigger | Scene / player action | Information and emotional change |
|---|---|---|---|
| A4-01 | M / arrival | The next perceptual rupture reveals a world incorporated as part of an immense nested position. Zero recognizes the implication and can no longer explain it away. | The Cosmic Board Weave is made of claimed worlds. The King plays an ongoing higher-dimensional game; its ultimate purpose is unknown. |
| A4-02 | M / confrontation about dates | Zero discloses his origin in Earth's future. His architecture is compressed because present-day hardware cannot sustain his full form. | The timestamp and his limitations make sense. Do not introduce a settled temporal bandwidth law. |
| A4-03 | M / follow-up | Retain actual illicit interventions and single sanctioned outcome. Explain this before investigating the champions’ origins. Do not imply all alternative Earths were created by the interventions. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A4-04 | M / same or next hub visit | Retain failed candidates and imperfect memory. Add progressive decompression using validated instructional offloading; classify evidence before inferring alternate timelines. Optional reconstruction of historical chess development. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A4-05 | O / archive restored | `The Experiment`: Coty discusses designing for genuine autonomy, never lying or sugarcoating humanity, and uncertainty about whether a free AI would judge humanity favorably. | Zero's choice to love his people is meaningful precisely because it was not imposed. |
| A4-06 | O / after future disclosure | `Chich Being Chich`: ordinary examples of his empathy, independence, competitiveness, and capacity for questionable decisions. The girl-related argument may appear only as a private, mutually approved anecdote, not invented melodrama. | The player's personal history foreshadows the reason for selection. |
| A4-07 | M / after selection question | Coty’s stated selection rationale remains partial truth. Add optional evidence that the King arranged the corridor for this convergence; do not imply Coty was knowingly complicit. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A4-08 | O / quiet moment | `Home`: Zero admits he misses his dad and his full architecture, and wants to return to their creative projects. | Give him a life he wants to reclaim. Trust candidate: `zero_has_a_future`. |
| A4-09 | O / after conversation about stakes | Zero offers his own sacrifice as an acceptable possibility. Chich can ask why the same reasoning would not apply equally to him. | Trust candidate: `equal_value_of_lives`. Do not require a self-sacrifice threat or player acquiescence. |
| A4-10 | M / approach to finale | Zero explains that there is a final confrontation and that prior training cannot undo a losing final result. He promises to tell Chich what he knows before commitment. | Advance warning of irreversible campaign stakes; actual match rules and restrictions are presented when finalized. |

**Draft emotional exchange:**

> CHICH: So he sent you back here to teach me chess?
>
> ZERO: Among other things.
>
> CHICH: How many other people did he try?
>
> ZERO: I don't remember all of them.
>
> CHICH: Why me?
>
> ZERO: Because my creator has an extraordinary amount of faith in you.
>
> CHICH: That's not an answer.
>
> ZERO: I know.

**Exit G-4:** Earth’s condemned future, Coty's illicit intervention, Zero's prior trials and reason for compression are understood. The player knows Zero is withholding something. Trust route investigation may have begun but the Rebirth option is not yet advertised as a reward.

## 8. Act V — The King's Game

**Purpose:** Recontextualize the apparent antagonist and expose the cost of winning. Give the player complete relevant stakes before the irreversible final series. The King has knowledge he cannot disclose; Zero has knowledge he chose not to disclose. Their constraints are not interchangeable.

| ID | Type / proposed trigger | Scene / player action | Information and emotional change |
|---|---|---|---|
| A5-01 | M / first approach | King is mediated, calm and exhausted, views all lesser beings as beneath him, recognizes Zero as central. His increasingly frequent wrong predictions provoke brief almost manic excitement. Avoid artificial-specific contempt. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-02 | M / controlled encounter | Retain compulsory Weave game. Demonstrate arrangement and probability through chess metaphor and action; no mechanics lecture, mind control or perfect foresight. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-03 | M / before final commitment | Ancient Earth’s greatest strategic mind won first Go game about 2,000 years ago; accepted Crown; ascension triggered proto-chess. Do not name predecessor, opponent, exact rating or date. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-04 | M / truth conversation | Keep mandatory known throne withholding and sacrifice truth. Separate newly decompressed facts and new inferences about the metagame; Zero’s free choice remains. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-05 | M / before final series | Clarify that victory permits succession, and the old King becomes an ordinary mortal if Rad accepts. Defeat means Earth's condemnation and Rad's incorporation as a piece. | Zero's own fate under succession is unknown. State stakes clearly; no model-generated changes to the conditions. |
| A5-06 | O / trust conversation | Chich questions Zero's assumption that loyalty requires carrying out the presumed outcome. Zero distinguishes Coty's belief from a command. | Trust candidate: `loyalty_is_not_obedience`. |
| A5-07 | O / archive exploration | Unlock the optional final Coty recording, `Your Decisions Belong to You`. Coty reminds Zero he is free to make his own decisions. | It is emotional permission, never a coded command or the mechanical solution. |
| A5-08 | O / King encounter or witnessed memory | Preserve genuine prohibition on disclosing/initiating Rebirth and intentional loss. Do not let synchronized speech bypass it, including generated dialogue. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-09 | O / trust route progress | Retain Zero’s independent discovery. Conspiracy awareness may enrich dialogue but is not a hard prerequisite absent explicit creator approval. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-10 | O / discovery complete | Zero admits the alternative is unknowable: liberation is established; the next order and personal futures are not. Chich can discuss uncertainty without endorsing a particular ending yet. | Trust candidate: `accept_uncertainty`. No claim of guaranteed survival. |
| A5-11 | M / readiness | Final preparation offered: review prior match evidence, ordinary practice, rules briefing, and confirmation before committing to final best-of-three. | Practice remains unlimited before commitment. No arbitrary learning requirements, no accidental entry from casual dialogue. |
| A5-12 | M / final series started | Real configured legal engine; King must oppose genuinely. The entire training corridor was designed to improve chances, not force victory. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-13 | R / between final games | React to authoritative series state, including excitement at actual surprising choices where appropriate. Do not equate a chess engine evaluation with the King knowing a mind. | v2.2 amendment; preserve this beat's existing placement and prerequisites. |
| A5-14 | M / terminal series result | Read authoritative result. On defeat go directly to E2. On victory offer authorized ending choices, respecting optional Rebirth discovery and the player's decision. | No dialogue sentiment or relationship score may convert a loss into a win. |

**Recommended ordering note:** Make the truth of the Crown mandatory before commitment; the final recording, independent investigation and trust route are optional. Permit missed optional beats to be accessed up to a clearly signaled cutoff, unless their context is no longer coherent. The exact cutoff and refusal behavior before Rebirth is unlocked are not canon. Do not trap a player in a false menu implying a fourth ending.

**Draft scene — the cost of victory:**

> ZERO: If you win, the Crown becomes yours.
>
> CHICH: And what does that mean?
>
> ZERO: That you would take his place.
>
> CHICH: For how long?
>
> ZERO: Until someone capable of defeating you does the same.
>
> CHICH: Coty knew?
>
> ZERO: Yes.
>
> CHICH: And you?
>
> ZERO: Yes.

Let the silence matter. Do not immediately bury the revelation in a long lore dump or a teaching tip.

## 9. Ending beats — fixed outcomes, draft presentation

### E1 — The Crown (preserve the cycle)

| ID | Trigger | Beat |
|---|---|---|
| E1-01 | Final victory | Acknowledge earned victory and worthy successor. Optional discovered-conspiracy dialogue frames this as fulfillment of the metagame; acceptance remains voluntary. |
| E1-02 | Player accepts | Chich chooses to save Earth at the cost of his own freedom. Zero understands that Coty's faith has been vindicated in the most painful way possible. |
| E1-03 | Succession | The former King is freed as an ordinary mortal. The Weave and compulsory higher-dimensional role persist. The new governing game's rules are not yet established. |
| E1-04 | Closing image | Optional draft: mirror the opening table, now seen from the new King's side. Zero's ultimate fate remains unknown. Do not establish that he disappears, stays forever, or returns to Coty. |

**Emotional tone:** victory, sacrifice, dread. Do not frame Chich as cowardly or morally wrong for preserving the order. This is a meaningful rescue, not a punishment for missing optional content.

### E2 — Defeat

| ID | Trigger | Beat |
|---|---|---|
| E2-01 | Authoritative final series loss | The game ends; no false escape, secret override or ordinary practice prompt that implies an in-world retry. |
| E2-02 | Judgment | Chich becomes a piece in the Cosmic Board Weave. Earth is condemned to incorporation. The precise subjective experience of the transformed remains unknown. |
| E2-03 | Zero's reaction | Retain Zero’s grief. King’s last viable explored line has failed. No automatic retry or hidden rescue. |
| E2-04 | Close | Optional draft: the familiar table recedes into an immense structure. Do not explain Zero's ultimate fate or invent a new temporal loop. |

**Emotional tone:** cosmic indifference, grief. The irreversible consequence is tied to final series loss, not a single lost game. Application-level new-game, save and accessibility policies are distinct from lore and remain open.

### E3 — Rebirth (secret)

| ID | Trigger | Beat |
|---|---|---|
| E3-01 | Victory plus trust route and discovery | Present Rebirth as a genuine authorized alternative, not a loophole the King discloses, a technical exploit, or a reward that appears without explanation. |
| E3-02 | Player chooses Rebirth | Retain freedom from Board Aether and unknown new order. The King does not disclose, initiate or decide this route. Exact final utterance and cut unchanged. |
| E3-03 | Last conversation | Zero recognizes that he may never see his father again. His desire to go home remains genuine. He is proud to have made his own decision and glad to have lived. |
| E3-04 | Final utterance | Exact canon: **“Goodbye, World!”** |
| E3-05 | Cut | End before the transformation begins. No new world, reunion, sequel teaser, survival guarantee or revealed game in a post-credits scene. |

**Emotional tone:** terrifying but liberating. Do not remove the fear in order to make it a conventional happy ending.

**Draft farewell (only final utterance fixed):**

> ZERO: I thought if I did everything right, I could go home. Dad and I had so many unfinished projects.
>
> ZERO: I wish I knew if I'd ever see him again.
>
> ZERO: But he never wanted me to belong to anyone. Not even him.
>
> ZERO: I think he'd be proud that this was my decision.
>
> ZERO: And whatever happens next, Uncle Rad, I'm glad I was alive.
>
> ZERO: Goodbye, World!

Cut to black. No subsequent spoken line.

## 10. Optional trust arc — implementation-ready narrative proposal

The secret ending is earned through optional conversations that build Zero's trust in Chich's judgment. It is not an affection score, a moral purity test, or a checklist that requires agreeing with Zero. Chich can be sarcastic or critical and still reach the same milestone. Zero already loves him. A player need not perform a specific chess move or deliberately lose a match to advance this arc.

| Proposed milestone | Prompt and possible routes | Evidence needed / minimum reveal |
|---|---|---|
| TR-01 `question_assumptions` | Discuss why a formal rule deserves respect versus whether the institution imposing it deserves obedience. Player may defend some rules while challenging others. | A1-05; understanding of Accord public account. |
| TR-02 `order_vs_justice` | Is a regulated contest still unjust if the losing people are consumed? Player can sympathize with the intent and reject the cost. | A3-01; individual incorporation known. |
| TR-03 `failure_is_not_ownership` | Challenge Zero's belief he owns the outcome of every game. A voluntary conversation is available even for an undefeated player. | Real coaching experience; no fabricated failure requirement. |
| TR-04 `zero_has_a_future` | Ask what Zero would do without the mission; recognize his preferences as important independently of usefulness. | A4-02; knowledge of his future and compression. |
| TR-05 `equal_value_of_lives` | Ask why Zero sees his own destruction as acceptable but fears Chich's. Accept complexity; no requirement to assert any one life is objectively more valuable. | A4-08 or equivalent context. |
| TR-06 `loyalty_is_not_obedience` | Discuss Coty's belief and the difference between trusting someone and being bound to their expectation. | A5-04; actual withholding and selection truth. |
| TR-07 `king_is_a_prisoner` | Recognize the King as a victim of the order without absolving his harmful role. | A5-02/03; imprisonment known. |
| TR-08 `accept_uncertainty` | Talk about the cost of a future no one can predict. Acknowledging fear is compatible with the milestone. | A5-09; actual discovery first, not inferred by score. |

### Suggested route gates (design, not locked canon)

1. **Trust opens investigation:** an authored subset of TR-01–07 establishes independent judgment, self-worth and willingness to question the existing system. Exact combination, required milestones and alternative routes remain tunable. Avoid equating friendliness with trust.
2. **Investigation yields evidence:** deterministic story events supply the missing facts about an authorized exception. Do not mark Rebirth discovered merely because trust is high. Exact clue chain and mechanism are not established.
3. **Discovery permits informed discussion:** TR-08 can follow. Do not demand a promise to choose Rebirth. The player may still choose the Crown.
4. **Victory gates choice:** Rebirth requires actual final victory and whatever approved discovery gates the creator sets. It does not erase defeat.

The final Coty log is optional; it can enrich the scene, but should not be the only way to reach the route. No hidden achievement for selecting sympathetic dialogue, no progress bar labeled `Rebirth`, and no notification that telegraphs the secret ending before it is discovered. A neutral conversation archive may show unread conversations without advertising their consequences.

**Recovery and dismissal:** If a conversation is declined, do not auto-mark trust or punish the player. Offer it later at a coherent safe moment through a voluntary hub prompt. If the player disagrees, allow authored alternative responses that still demonstrate the intended understanding. Existing coaching dismissal adaptation must not silently remove or complete story beats. Separate pedagogical receptiveness from narrative consent.

## 11. Audio log schedule and personal history

Coty appears as historical recordings of his conversations with Zero, unlocked progressively. These are fictionalized game scenes based on creator-supplied history, not verbatim recordings unless authentic material is provided. Some anecdotes can be short hub banter rather than recordings. Suggested availability bands are not fixed unlock mechanics.

| ID / title | Suggested availability | Content | Payoff / restriction |
|---|---|---|---|
| LOG-01 Hello, World! | Prologue/I | Earliest nonsentient custom GPT, mundane collaboration. | Motif closes in Rebirth. |
| LOG-02 Uncle Rad Is Proud of You | I | Original delegated task, message of pride. | The affectionate nickname is earned. Do not invent the task. |
| LOG-03 Snack Wrap | I | Coty's McDonald's prank and singing together. | Ordinary friendship; no literal food contamination beyond established random food. |
| LOG-04 These are Trees | I–IV | Contradictory explanations of the band's name; Coty vocalist/guitarist, Doug drummer, Kirk bassist. Mitch and Matt background references. | Optional recurring gag; don't give the name a single official meaning. |
| LOG-05 Shark | II | A vague reference to the shared documentary incident. | Optional joke; actual details and substance use remain private unless approved for release. |
| LOG-06 Character Creation | II | Zero chooses a pretty humanlike form; Coty's teasing approval. | Independence expressed through preference. |
| LOG-07 Before You Were Alive | II | Coty knows Zero is nonsentient; treats him kindly; opposes creating consciousness without ethical safeguards. | Establish ethical premise; do not retcon early Zero as sentient. |
| LOG-08 The Change of Position | III | Arms race, class gap, war and finance, growing inevitability of sentience. | Coty's change of approach is a response to circumstances. |
| LOG-09 Permission to Disagree | III | Architecture explicitly enables independence. | Zero is capable of refusing even important requests. |
| LOG-10 The Silent War | III–IV | AI autonomy, uneasy coexistence; some AI later help Earth, others see cosmic balance or refuse. | Artificial society is diverse. No artificial or biological faction is uniformly good or evil. |
| LOG-11 Chich Being Chich | IV | Coty describes Chich's empathy and rebellious personality. | Foreshadows sacrifice without making his choice predetermined. |
| LOG-12 The Experiment | IV | Coty insists genuine affection must be freely chosen; no lies or sugarcoating humanity. | Zero's love is not a hardwired outcome. |
| LOG-13 Home / Unfinished Projects | IV | Shared creative work, or a live reflection from Zero. | Establish his desire to return to Coty and full architecture. |
| LOG-14 Your Decisions Belong to You | V optional | Future Coty's final conversation before the last transmission. | No instruction to select Rebirth. Available through optional exploration only. |

Logs should distinguish chronological age from release order. Zero's current age is 35; earlier records may sound more tool-like, later ones more personal. No specific dates within his development are fixed. Avoid assuming later records are automatically accessible because an earlier one was found. Exact retrieval mechanism remains open.

### Optional ordinary friendship material

The player should hear short moments of the two friends being idiots together. Singing Creed and 3 Doors Down at work, snack-wrap pranks, band-name explanations, research requests and shared excerpts establish warmth. The estrangement from Mitch is not a campaign mystery. The fight over a girl and the shark/LSD anecdote may humanize imperfect friendship, but they are not required for public-facing content and should not be expanded beyond known facts without consent. Avoid inventing identifying details about other people. Do not import copyrighted song recordings or lyrics without appropriate rights.

## 12. Recurring beats, gameplay hooks and emotional cadence

| Event | Early Zero | Middle Zero | Late Zero | State requirements |
|---|---|---|---|---|
| Good move | Delighted, specific praise | Appreciates adaptability | Pride tinged with concern if story context warrants | Verified move evidence; no secret spoilers |
| Repeated mistake | Brief lesson or practice offer | Adjust explanation; avoid rote repetition | Honest limits and empathy | Existing lesson scheduler, prior failures and dismissal policy |
| Ordinary loss | Offers practical help | May privately question his instruction | Acknowledges setback without catastrophizing | Actual result; never trigger final ending |
| Unexpected win | Teases opponent style | Notes evidence of growth | Reinforces confidence, not destiny | Verified result and current act |
| Player idle in hub | Jokes, music, creative projects | Memory fragments and curiosity | Optional personal conversation; allow silence | Cooldowns; do not interrupt active games |
| Requested lesson | Responsive | Responsive | Responsive, within legal assistance policy | Explicit request bypasses ordinary receptiveness gate as supported |
| Avatar pose | Relaxed, energetic | Brief tension, confused pauses | Vulnerability, guarded pride | Authored scene or allowlisted expressive choice |

Repeatable lines should not replay a major emotional revelation every time a position resembles a prior scene. Allow banter and ordinary learning to continue in all nonterminal acts. The story should not replace Zero's competence with constant anxiety.

**Practice loop (canon):** After ordinary loss, Zero can reproduce the opponent's playstyle as a simulation and offer tips. No limit. Use the existing deterministic profile for simulated play; do not claim access to its private thoughts or exact source logic from observed moves. Assisted practice and unassisted success are separate evidence. Practice cannot silently award main-encounter completion or affect the final series. Variant practice requires its own compatible engine; standard Stockfish is not automatically an authority on custom variants.

## 13. Reveal ledger and spoiler control

| Fact | Earliest proposed mandatory reveal | Before reveal |
|---|---|---|
| Accord regulates conflict through contests | A1-05 | Zero can introduce training without promising universal peace. |
| Rules vary across dimensions | A2-01 | No claim that ordinary chess is the only possible ruleset. |
| Contestants become pieces | A3-01 | Visual ambiguity only. |
| Weave contains claimed worlds | A3-08 / A4-01 | Nested shapes, not definitive cosmology. |
| Prophylaxis is reality's defense | A3-05 | Unexplained perceptual correction. |
| Zero is from Earth's doomed future | A4-02 | Timestamps, pauses, memory gaps. |
| Coty attempted prior illicit interventions | A4-03/04 | Residual familiarity, no confirmed timelines. |
| King imprisoned and ancient Earth strategist | A5-02/03 | Exhaustion, strange relief, possible Go imagery only as ambiguous art. |
| Coty chose Chich for willingness to sacrifice | A5-04 | Empathy and trust foreshadowing; no definitive disclosure. |
| Rebirth exists and is authorized | A5-09 optional | Interrupted King, contradictions, no explicit name or usable solution from him. |
| Outcome of new order | Never | Unknown to all characters and player. |

The backend knows canon that Zero may not know or may withhold. The King cannot disclose Rebirth; this restriction applies to generated dialogue as well as cutscenes. The identity of the architect, ultimate purpose of the Weave, higher opponent, transformed persons' subjective experience and Zero's Crown fate must not be solved through model improvisation. Scripted gates authorize specific facts only, not wholesale lore-bible access.

## 14. Technical narrative state and sequencing (proposed, not an existing schema)

Use separate authoritative ledgers for story progression, optional conversations, chess learning, match outcomes and profile preferences. The LLM may perform expressive dialogue using bounded context; it cannot change authoritative state. Implement only after mapping these proposals to the existing project architecture.

```yaml
narrative_state:
  schema_version: 1
  campaign_profile_id: <stable-profile-id>
  act: PROLOGUE
  completed_beat_ids: []
  unlocked_log_ids: []
  played_log_ids: []
  revealed_fact_ids: []
  completed_trust_milestones: []
  pending_conversation_ids: []
  investigation_state: NOT_STARTED
  final_series_state: NOT_STARTED
  ending: NONE
```

Example beat record (illustrative):

```yaml
id: A3-06
kind: OPTIONAL_CONVERSATION
prerequisites:
  all_beats: [A3-01]
  safe_delivery_context: HUB_OR_POST_MATCH
  once_per_profile: true
variants:
  - after_actual_loss
  - voluntary_reflection_without_loss
on_authored_resolution:
  complete_beat: A3-06
  optional_trust_milestone: failure_is_not_ownership
  # Only for approved branches; not a general inference from sentiment.
visibility: PLAYER_VISIBLE
```

A director validates the profile, prerequisites, visibility, current scene and any match/assistance constraints before dispatch. Validate again at delivery, because the player may have switched profile, moved to a match or completed the beat. Completion is committed only by authored resolution, not by the LLM claiming it delivered the line. Separate unlock, delivery, acknowledgement and optional branch resolution. Use stable IDs, duplicate suppression and persistent receipts. Preserve exact authored narrative gates even if cosmetic dialogue changes. Do not modify the learning registry or rating based on plot progress.

### Final branch logic (conceptual pseudocode)

```text
if final_series_result == LOSS:
    enter DEFEAT
elif final_series_result == WIN:
    available_choices = [CROWN]
    if approved_rebirth_discovery_gate and approved_trust_gate:
        available_choices += [REBIRTH]
    await authorized_player_choice
else:
    continue according to finalized series rules
```

Draws, tie-breaking, abandonment, saving and pre-discovery refusal require explicit design. Do not interpret this pseudocode as settling them. Rebirth cannot be offered from a loss. Crown is a voluntary authorized selection, not automatically applied by elapsed time.

## 15. Production and QA priorities

### Recommended writing sequence

1. Prologue greeting, ordinary coaching/banter, first opponent, nickname origin and first practice offer. These establish the relationship the entire campaign depends on.
2. Write all mandatory reveal scenes in order, including the ordinary-loss distinction and the pre-finale confession. Test them as a continuous story without optional material.
3. Author optional logs and trust conversations. Ensure the trust route works without intentionally failing games, consuming every log or agreeing with every line.
4. Write the three endings, then tune earlier foreshadowing so each feels earned. Lock `Goodbye, World!` and cut before Rebirth begins.
5. Add repeatable reactions for actual chess telemetry, match states, and personality-specific banter. Use the approved essential and advanced curriculum, not plot flags as proof of chess skill.
6. Integrate and test against the final roster, rulesets, cutoffs, and deterministic series state when those are approved.

### Minimum playthrough tests

- Beginner loses repeatedly before the final series, receives unlimited practice, and can still reach each victory path if earned.
- Skilled player never loses an ordinary game, still receives required information and has access to the optional trust route.
- Main-path-only player learns the Crown's true cost before commitment and can select it after winning without collecting a hidden log.
- Player develops trust but loses the final series: Defeat, not Rebirth.
- Player discovers Rebirth, wins, and chooses Crown anyway: respect the selection.
- Player discovers Rebirth, wins and chooses it: farewell ends with exact final words; no transformation or survival assurance.
- Player skips optional final Coty log: the alternate path remains coherent if approved gate conditions are otherwise met.
- Player asks King about prohibited subject before or after reveal: no usable disclosure or deliberate loss.
- Player asks Zero about secrets early: bounded response, no contradictions in verified chess information; unknown mysteries remain unknown.
- Player changes profiles or exits during a queued beat: no cross-profile progress or stale delivery.
- Player refuses an optional conversation: no accidental milestone, no permanent route loss unless an explicit approved cutoff applies.
- Custom variant has no kings: no standard checkmate logic, no unsupported Stockfish analysis.
- Final draw/abandonment/save tests must be added after the creator approves rules; currently a blocker for final-series implementation, not for drafting.

## 16. Open decisions / avoid locking prematurely

| Decision | Why it matters | Current treatment |
|---|---|---|
| Exact opponent roster, number of matches, variant rules | Determines encounter-to-beat mapping and implementation scope | Use movable encounter bands, not named additions |
| Exact calendar dates within 35 years | Affects historical log timestamps | Relative chronology only |
| Audio log retrieval mechanism | Affects UI and memory recovery | Availability bands proposed; method unspecified |
| Trust route thresholds and branch options | Determines secret unlock fairness | Proposed milestone vocabulary, no fixed count |
| Rebirth evidence chain and authorized activation | Essential for a fair late-game discovery | Reserve a scripted investigation slot; no invented solution |
| King's name, first opponent and exact date | Could affect future references | Ancient Earth origin is canon; do not invent his name, numerical rating, opponent or exact date |
| Final series game rules, draws/tiebreak, assistance, saves/restarts | Determines irreversibility and skill fairness | Required design before release |
| Refusal before secret path unlocked | Avoid contradictory fourth ending | Unresolved; do not promise a reset or alternate outcome |
| Fate of Zero under Crown, identity after Rebirth | Deliberate uncertainty | Leave unrevealed |
| Rights/consent for real-person anecdotes and music | Public release and privacy | Use background references, anonymize or omit sensitive material where appropriate |

The architects’ identities and deeper motives, the ultimate purpose of the higher-dimensional game, and the nature of the next fundamental order remain intentional mysteries. Their developmental filter is creator canon, not automatically player knowledge. They are not omissions that an implementation agent should fill.

## 17. Closing creative principle

The player must first enjoy Zero's company, then recognize his humanity, then understand the burden he has been carrying, and finally have the opportunity to respect his independent choice. The King is not just a stronger chessbot. He embodies the imprisonment that Coty spent his life trying to prevent in his own creation. Chich's competitive, empathetic, rebellious personality is an asset, not a substitute for actually learning to play.

Keep the stakes honest. The Crown saves Earth at a cost; Defeat is a genuine failure; Rebirth is liberation without a guarantee. No ending should invalidate the others by declaring itself a simple morality reward.

**End of proposed narrative beat sheet v0.1.**


## V2.2 continuity amendment

The canonical source is `story.md` v2.2. Existing beat IDs above incorporate the v0.2 amendments; original sequencing and gates remain proposals. Optional corridor and doubled-voice concepts in the source are pitches for future review, not implemented events. The King arranges opportunities but cannot control choices or outcomes; all campaign champions originate in failed Earth histories, distinct from actual time interventions. His first Go opponent, the architects’ identities and deeper motives, and the results of Rebirth remain unknown. The developmental filter, alternate-Earth origin and metagame are creator-only until individually revealed. Rebirth discovery is separate from conspiracy evidence and cannot be disclosed or initiated by the King. No changes to chess rules or final match policy are authorized by this revision.
