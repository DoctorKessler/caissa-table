# Advanced Chess Guide

**Companion to Essential Chess Knowledge — Piece Between Worlds**\
Version 1.0 | Standard chess | Advanced practical play and strategic mastery

## Scope and use

This guide assumes familiarity with legal moves, notation, elementary tactics, opening principles, and basic endgames. Its purpose is to teach the transition from recognizing chess concepts to using them in complicated positions. It is also a curriculum reference for Zero, the in-game coach. It is not an opening encyclopedia or an engine-certified exercise bank.

The central principle is **concrete calculation takes precedence over general principles**. A favorable pawn structure does not save a mated king; a brilliant positional plan does not justify losing a piece. Every concept here is a tool for generating, evaluating or executing a decision, not a commandment.

Proposed advanced IDs use the `ADV-` namespace to avoid colliding with the foundational handbook. Map them to the actual concept registry before implementation. Do not assign fixed Elo values to individual concepts or infer a player's rating from verbal knowledge alone.

## Curriculum map

| Module | Advanced capability | Evidence of competence |
|---|---|---|
| A — Calculation | Find and verify complex variations | Refutes attractive but unsound moves and identifies the strongest defense |
| B — Evaluation | Compare conflicting imbalances | Explains why a specific feature matters more than another in context |
| C — Pawn structures | Derive plans from pawn skeletons | Selects and prepares a sound pawn break, or prevents the opponent's break |
| D — Piece play | Coordinate an entire army | Improves a poor piece without surrendering a tactical or strategic opportunity |
| E — Initiative | Exploit time-sensitive advantages | Identifies when attack, consolidation or a favorable transformation is required |
| F — Defense | Survive and create counterplay | Distinguishes genuine danger from appearance and finds resilient resources |
| G — Openings | Build a coherent repertoire | Understands move-order traps, resulting structures and transitions |
| H — Endgames | Convert or defend technical positions | Executes winning plans or recognizes and maintains drawing mechanisms |
| I — Practical mastery | Make decisions under uncertainty | Reviews errors by cause and allocates calculation time intelligently |

---

## A. Advanced calculation and tactical judgment

### ADV-A01 — Critical positions

A critical position is one where the decision has unusually large consequences or where a previously useful plan may cease to apply. Examples include an irreversible pawn break, an exchange of queens, an exposed king, an unstable tactical balance, or a transition into a pawn ending.

Spend time where it can change the decision. Not every quiet position requires a long search; not every forcing position is simple. Identify which moves change the structure, material, king safety, or available counterplay. Compare the consequences of acting now with waiting one move.

### ADV-A02 — Candidate generation and pruning

Generate candidates according to the position, not a predetermined number. Begin with forced responses if in check, then consider forcing opportunities, responses to threats, quiet improvements, pawn breaks, sacrifices and simplifications. Include at least one plausible alternative when time and position warrant it.

Checks, captures and threats are a useful search order, but a check is not automatically good. A quiet move that removes a defender, blocks a flight square, or creates an unavoidable threat may be more forcing in practice.

Prune a candidate only after identifying a sufficient reason: a tactical refutation, an inferior resulting position, or a clearer alternative. Avoid dismissing unusual moves simply because they look unnatural.

### ADV-A03 — Adversarial calculation

For each candidate, ask what the opponent would most want to play. Search for the strongest defensive reply, not a cooperative line. A combination is sound only if the relevant alternatives have been accounted for to an adequate horizon.

A useful manual search loop:

1. State the intended outcome of the candidate.
2. Identify the opponent's strongest forcing and quiet replies.
3. Follow the most dangerous branches until a meaningful evaluation is possible.
4. Return to the original position before testing another candidate.
5. Compare results under best resistance; perform a final blunder check.

Do not claim a forced win merely because one winning variation exists. If you cannot adequately resolve a branch, record uncertainty and choose based on available evidence.

### ADV-A04 — Visualization and calculation hygiene

Track captures, empty squares, king locations, promotion possibilities and changes in attack lines mentally. Recalculate from the root when a branch becomes confused. A tactical sequence can change the legal availability of en passant or castling and can expose a previously blocked attack.

Avoid phantom defenders: pieces may have been captured, pinned or diverted in a calculated line. Conversely, do not assume an absolutely pinned piece ceases to attack squares for king-safety purposes. At the end of a variation, check whose turn it is and whether the position is stable enough to evaluate.

### ADV-A05 — Intermezzo and move-order tactics

An intermediate move (zwischenzug) interrupts an apparently forced sequence. A player may give check, threaten something more valuable, remove a defender, or change the tactical geometry before making the expected recapture.

At every forced-looking recapture, test alternative checks, captures and threats. When defending, ask whether your opponent has an intermediate move that invalidates an automatic response. Related techniques include counterchecks, interposition, desperado captures and delayed recapture.

### ADV-A06 — Compound tactical motifs

Advanced combinations often combine basic motifs. A clearance sacrifice can open a file for a rook; a deflection can remove a defender; a subsequent quiet move can threaten mate on several squares. The named pattern is an explanation, not proof that it works.

Recognize these additional mechanisms:

- **X-ray:** pressure through an intervening piece; removal or relocation may expose the target.
- **Interference:** block a line connecting a defender to its task.
- **Overloading:** exploit a defender's inability to satisfy multiple incompatible obligations.
- **Decoy versus deflection:** lure a piece onto a harmful square versus draw it away from a necessary duty.
- **Clearance:** vacate a square, rank, file or diagonal for another piece.
- **Desperado:** obtain value with a piece likely to be lost, often during mutual attacks.
- **Cross-check:** answer check with a legal move that also gives check.
- **Windmill:** repeated discovered checks allowing the checking side to make useful moves between checks.
- **Domination:** restrict a piece until safe destinations are unavailable, even without attacking it directly.

### ADV-A07 — Quiet moves and threats

A quiet move may be tactically decisive if it creates a threat the opponent cannot adequately meet. Calculate the threatened continuation, then test captures of the threatening piece, counterchecks, flight-square creation, defender additions and exchanges. A threat is only useful if it is real and timely.

### ADV-A08 — Sacrifice classification

A temporary sacrifice regains material by a concrete sequence. A positional sacrifice seeks durable compensation such as superior activity, control, or a passed pawn. A speculative sacrifice has unclear objective soundness but may create practical difficulties. Do not confuse these categories.

Evaluate the minimum guaranteed compensation, the opponent's safest defensive setup, the duration of the initiative, and whether the material can be returned to neutralize the attack. A sacrifice that wins against one natural reply but loses against a readily available defense is not a forced combination.

### ADV-A09 — Elimination and comparison

Sometimes proving the best move directly is expensive. Eliminate moves that fail tactically or reach an unacceptable ending, then compare the surviving choices. Compare two lines at a meaningful endpoint, not merely by counting checks or captures. In a tactical emergency, prioritize staying within viable positions over searching endlessly for perfection.

---

## B. Advanced positional evaluation

### ADV-B01 — Static and dynamic factors

Static factors tend to persist: material, pawn skeleton, durable weak squares, structural majorities. Dynamic factors may vanish quickly: lead in development, initiative, exposed king, temporary piece coordination. Their relative weight is position-dependent.

When you hold a temporary advantage, determine how to convert it into mate, material, structural damage or lasting activity before the opponent consolidates. When your advantage is durable, avoid unnecessary concessions simply to make something happen. Temporary and permanent are not absolute categories; a pawn break can radically change a seemingly permanent feature.

### ADV-B02 — Imbalance-based evaluation

Evaluate material, king safety, activity, pawn structure, space, squares and files, initiative, and plausible transitions. Compare the two sides rather than cataloging isolated strengths. A bishop pair is more valuable if diagonals can open; a knight outpost matters if the knight influences important squares and cannot cheaply be exchanged.

Ask three questions: What is the most important imbalance? Who can exploit it first? What would change the answer? This produces a plan rather than a verbal inventory.

### ADV-B03 — Prophylaxis

Prophylaxis is anticipating and limiting the opponent's intentions before they become dangerous. Identify the opponent's most desirable pawn break, invasion, exchange or piece improvement. Decide whether it needs to be prevented, rendered harmless, or allowed in exchange for a superior continuation.

A prophylactic move need not be passive. It can improve a piece while denying counterplay. Excessive prevention, however, may waste time against threats that are not real. In Piece Between Worlds, this is a particularly useful strategic and thematic concept: restriction of another player's choices can be a powerful move without being a direct attack.

### ADV-B04 — Restriction, blockade and domination

Restrict enemy mobility by controlling destinations, fixing pawns, denying freeing breaks and occupying key squares. A blockade stops a pawn or chain from advancing, often using a piece on the square directly ahead of it. A blockading knight may simultaneously attack other squares, but another piece may be better suited in a specific position.

Restriction is valuable when it prevents meaningful activity, not when it merely reduces the number of legal moves. Maintain flexibility and avoid creating a prison for your own pieces.

### ADV-B05 — Principle of two weaknesses

A defender may be able to protect one target indefinitely. Creating a second weakness, ideally far from the first, can force the defender to stretch resources beyond their ability to coordinate. Shift pressure between targets and preserve access routes.

The second weakness can be a pawn, a vulnerable king, an entry square or a passed pawn threat. Do not create one by giving up the first advantage or allowing a decisive counterattack.

### ADV-B06 — Fixing and attacking targets

A weak pawn is not necessarily exploitable if it can advance, exchange, or cannot be attacked safely. Fix the target when appropriate, occupy the relevant file or diagonal, and only then increase pressure. Assess the number of attackers and defenders, tactical resources, and whether the defending pieces are tied down in a useful way.

### ADV-B07 — Transforming advantages

An advantage need not be preserved in its original form. Trade a strong knight for a structural weakness, give up a pawn to activate a rook, exchange queens to enter a favorable ending, or return material to extinguish counterplay. Evaluate the resulting position rather than treating the original advantage as sacred.

### ADV-B08 — Positional sacrifice and compensation

An exchange sacrifice trades a rook for a minor piece, potentially gaining pawns, a dominant outpost, open lines or control of a color complex. A pawn sacrifice may secure development or remove a blockade. Evaluate compensation by concrete access, threats and persistence; do not equate attractive geometry with objective equality.

### ADV-B09 — Space and tension

Space can restrict opposing pieces and permit maneuvering behind the pawn front. It also risks overextension and leaves weakened squares when pawns advance. Preserve tension if its existence restricts the opponent or retains favorable options. Release it when the resulting structure or tactical sequence benefits you. Avoid automatic captures merely because a pawn is attacked.

### ADV-B10 — Good and bad simplification

A trade is favorable if the resulting position serves your objective. Trading pieces while materially ahead can reduce opposing counterplay, but a technically drawn pawn ending or opposite-colored bishop ending may squander the win. Trading while behind may help reach a theoretical draw. Evaluate which pieces remain, not only which disappear.

---

## C. Pawn structures and strategic plans

Pawn structure provides a map of likely plans; piece placement and tactics determine whether those plans are available. The following are typical ideas, never forced prescriptions. A structure may arise by transposition from multiple openings.

| ID | Structure | Typical plans for the side with the named feature or White where specified | Typical opposition and caveats |
|---|---|---|---|
| ADV-C01 | Isolated queen's pawn (IQP) | Active pieces, open/semi-open lines, central d-pawn advance when justified, attacks against king | Blockade the pawn, exchange active pieces, pressure the isolated pawn. IQP endgames vary with activity. |
| ADV-C02 | Hanging pawns | Use central space, maintain mobility, prepare one pawn advance to create a passer or open lines | Force an unfavorable advance, attack the base or blockade the resulting isolated pawn. |
| ADV-C03 | Carlsbad | White minority attack with b4–b5, or central e4 break or kingside play | Black seeks active piece play, timely central breaks or kingside chances. Do not force a minority attack against immediate threats. |
| ADV-C04 | French Advance chain | White has e5/d4 space; kingside play and reinforcement of the center may be useful | Black often attacks d4 with ...c5 and e5 with ...f6 where justified. Timing and king safety matter. |
| ADV-C05 | King's Indian locked center | White often seeks queenside expansion or a c-file break | Black often pursues ...f5 and kingside play. Concrete attack speed and central counterplay decide. |
| ADV-C06 | Maróczy Bind | White c4/e4 pawns restrain ...d5; improve pieces and preserve control | Black seeks freeing ...b5 or ...d5, exchanges to relieve congestion, and targets overextended pawns. |
| ADV-C07 | Hedgehog | Compact side retains flexible pieces and prepares ...b5 or ...d5 | Space-owning side restricts breaks, avoids premature overextension and may exploit weak pawns. |
| ADV-C08 | Benoni | White's d5 pawn and central/queenside space can support e5 or other breakthroughs | Black often seeks queenside majority play, ...b5 and active diagonals. Variations differ substantially. |
| ADV-C09 | Stonewall | Central e5 outpost for White (e4 for Black), kingside attacking chances | Exploit the weakened central square on the other color and restricted bishop; open lines when appropriate. |
| ADV-C10 | Open center | Development, active bishops, open files, king safety, tactical play | An activity advantage can outweigh a pawn; prevent direct invasion and avoid neglecting development. |
| ADV-C11 | Symmetrical structure | Seek a favorable break, more active pieces, or better king placement | Symmetry is not a draw by itself; tempo and piece placement may matter greatly. |
| ADV-C12 | Connected passed pawns | Advance with coordination; use one pawn to support the other and restrict enemy pieces | Blockade before advancement, attack the base, seek counterplay or a timely sacrifice. |

### ADV-C13 — Pawn-break readiness

Before a break, identify what will be opened and who benefits. Analyze captures, non-captures, pawn advances and tactical counterblows. Consider the position of both kings, rook access to newly opened files, resulting weak squares, potential passed pawns and whether pieces support the new structure.

A break may be sound now but unavailable later. Sometimes the correct move is preparation; sometimes preparation lets the opponent prevent it. In closed positions, understanding both sides' freeing breaks is essential.

### ADV-C14 — Pawn-chain bases and undermining

Attacking the base of a pawn chain can destabilize the chain. Attacking its head can also be correct when it opens lines or removes a space advantage. Determine which supporting pawns can be removed or advanced and whether your attack creates a dangerous passed pawn. Do not apply the base rule mechanically.

### ADV-C15 — Minority attacks and majorities

A minority attack uses fewer pawns to undermine a larger opposing group. It often creates a fixed backward or isolated pawn rather than an immediate passed pawn. In Carlsbad positions, White's b-pawn advance commonly targets Black's queenside formation; the exact outcome depends on captures and replies.

A pawn majority can produce a passed pawn in suitable circumstances. An outside majority may be especially valuable in a king ending because an outside passer can draw the opposing king away. Compare mobility and structural defects; merely counting pawns on a wing is insufficient.

### ADV-C16 — Weak color complexes

Pawn moves can permanently reduce control of squares of a given color. If the bishop that could defend those squares is absent, the weakness may become more serious. Knights, queens and pawns can also exploit or repair color complexes. Look for routes to entry squares, not just visually empty squares.

### ADV-C17 — Reserve tempi and pawn timing

A pawn move may preserve or consume a waiting move that matters in a later zugzwang. In king and pawn endings, calculate the timing of each advance and the exact side to move at critical squares. In the middlegame, retain flexible pawn moves unless advancing creates a justified improvement.

---

## D. Advanced piece play

### ADV-D01 — The worst-placed piece

When no forcing tactic or urgent threat exists, identify the piece contributing least to your current plan. Determine where it belongs and how to reach that square safely. Improving the worst piece is a strong default in quiet positions, not a reason to ignore a winning break or imminent attack.

### ADV-D02 — Knight maneuvering and permanent outposts

A strong knight square is difficult for enemy pawns to challenge and relevant to the game. Plan routes by working backward from the destination; compare alternative routes for tempo, vulnerability and interference with friendly pieces. A beautiful knight on the rim is still poor if it influences nothing important.

An outpost is not permanent merely because a pawn cannot attack it immediately. A future pawn break, favorable minor-piece exchange or tactical sequence may undermine it.

### ADV-D03 — Bishop quality and bishop pair

A bishop is often described as bad when its own pawns occupy its color and restrict it. But a nominally bad bishop may defend crucial targets or operate outside the chain. Improve it via pawn breaks, maneuvering, or a favorable exchange. The bishop pair becomes more powerful when the board opens and both color complexes are relevant; it is not an automatic advantage regardless of structure.

### ADV-D04 — Rook coordination and invasion

Open files matter when they lead somewhere. Occupy entry squares, double rooks when useful, and coordinate with other pieces. Seventh-rank invasion can attack pawns and restrict the king. A rook lift may transfer pressure across a rank, but it takes time and can leave the back rank vulnerable.

Do not fight for a file solely because it is open; a blocked entry square may make it irrelevant. Sometimes conceding a file is correct if the opponent has no effective invasion.

### ADV-D05 — Queen placement and batteries

The queen is strongest when it combines attacking power with safety from tempo-gaining attacks. Place it where it supports threats, defends key points and coordinates with pieces. Batteries align major pieces or a queen and bishop toward a target; verify that the lines can actually open. A queen can be trapped by apparently minor restrictions.

### ADV-D06 — Exchange selection and piece asymmetry

Trade the opponent's most important attacker, blockader or defender when the resulting position benefits you. Preserve your piece that enables your plan. Evaluate knight versus bishop, bishop pair versus rook and pawns, or queen versus multiple pieces through king safety, passed pawns, mobility and coordination rather than nominal material alone.

### ADV-D07 — Maneuvering and regrouping

A retreat can improve a piece if it opens routes or removes it from an unfavorable exchange. In quiet positions, identify a destination and sequence maneuvers while checking the opponent's counterplan at each step. Do not assume you have three free moves because the center looks closed.

---

## E. Initiative, attack and conversion

### ADV-E01 — Initiative versus attack

The initiative is the ability to dictate the immediate course of play through credible threats. It does not require a direct attack on the king. An attack is one use of initiative; forcing a structural concession or favorable ending is another. Count the opponent's useful replies, not simply your number of threats.

### ADV-E02 — Development advantage and opening the center

When the opposing king remains central and your pieces are better developed, opening lines may exploit the lead before it disappears. Check whether your own king is safe, whether the opponent can close the center, and whether a tactical sequence actually opens the intended files. Development is temporary; convert it before it evaporates.

### ADV-E03 — Attack prerequisites

A sound king attack often relies on accessible lines, sufficient attacking pieces, weakened shelter, restricted defenders and time. Compare attackers' actual ability to enter the position with defenders' resources. Calculate the defender's escapes, exchanges, counterchecks and central breaks. Do not sacrifice just because the king has moved a pawn.

### ADV-E04 — Opposite-side castling and racing attacks

With kings on opposite wings, pawn advances may attack the opposing shelter while leaving your own king relatively intact. Speed, open files, piece development and central tactics matter more than the number of pawns advanced. Sometimes defending a single move gains time by preventing a decisive threat; sometimes a central break defeats the entire flank attack.

### ADV-E05 — Sacrifices on the king's shelter

Typical sacrifices on h7/h2, g7/g2 or f7/f2 aim to remove defenders, expose the king or open lines. The Greek Gift usually involves Bxh7+ or ...Bxh2+, followed by knight and queen access in favorable circumstances. The king may decline the sacrifice, flee, or defend successfully. Confirm specific continuations and the availability of supporting pieces; do not teach the motif as universally sound.

### ADV-E06 — Attacking with a local superiority

A numerical superiority on one wing can create mating or invasion chances, but piece quality and line access determine effectiveness. A rook behind closed pawns is not yet an attacker. Redirect inactive pieces, prevent reinforcement, and calculate when opening the position helps the defender.

### ADV-E07 — Converting an attack into another advantage

An attack need not end in checkmate. If the defender can survive only by conceding material, structure, a favorable ending or a lasting initiative, that may be the best conversion. Do not reject a reliable gain to chase a spectacular but uncertain finish.

### ADV-E08 — Consolidation after winning material

After gaining material, the opponent may have temporary activity or threats. Neutralize their most dangerous resources, complete development, improve king safety and seek favorable exchanges. Avoid grabbing a second pawn if the first gain has already made a stable win possible. Winning material is not the same as winning the game.

---

## F. Advanced defense and practical resistance

### ADV-F01 — Threat diagnosis

Distinguish a forced threat from an apparent one. Ask what the opponent actually threatens if you do nothing and whether the threatened continuation is legal, sound and urgent. Consider captures of attackers, exchanges, interpositions, king relocation, extra defenders, counterthreats and preventive changes to the pawn structure.

### ADV-F02 — Active defense and counterplay

A passive defender may have no way to improve while the attacker can accumulate pressure. Active defense creates threats, seeks freeing breaks, activates rooks, or contests the opponent's coordination. If immediate mate is threatened, however, counterplay only works if it adequately answers the threat or forces a superior result.

### ADV-F03 — Returning material

Giving back some or all of a material advantage can eliminate dangerous compensation. Exchange attacking pieces, restore king safety, or enter a defensible ending. The relevant comparison is the resulting evaluation, not whether you retain every pawn you won earlier.

### ADV-F04 — Defensive exchanges and defender preservation

Identify the piece that anchors the defense and the piece that enables the opponent's attack. Trading an attacker may relieve pressure; trading a key defender can be fatal. Compare remaining mating threats, pawn weaknesses, color complexes and endgame prospects after the exchange.

### ADV-F05 — King relocation and shelter

Castling is not the only method of achieving safety. A king may escape to the other wing, enter the center after queens are exchanged, or remain behind a stable pawn barrier. Calculate the route, checks, pawn breaks and open lines. A pawn push intended to give luft can create exploitable holes; verify the actual threat first.

### ADV-F06 — Fortress and blockade defenses

A fortress is a setup where the stronger side cannot force progress despite apparent superiority. It may depend on a blockade, protected squares or inability to create a second weakness. Do not label any passive position a fortress: identify what prevents every meaningful breakthrough and whether the defender has sufficient legal waiting moves. Engine evaluations alone may be unreliable in some fortress-like positions; tablebases establish exact results within their coverage.

### ADV-F07 — Perpetual check and repetition

An ongoing checking mechanism can force a draw through repetition or lead to another drawn outcome. Verify the opponent cannot escape, interpose, exchange queens or reach a winning position. Perpetual check is a tactical mechanism, not an independent automatic result under standard rules.

### ADV-F08 — Stalemate resources and defensive sacrifices

A player with few legal moves may be able to force stalemate by sacrificing remaining mobile pieces. Check that the king is not in check and all possible legal moves are absent. Other resources include underpromotion, perpetual attacks on pieces, and exchanges into theoretically drawn endings. These ideas are especially important when materially behind.

### ADV-F09 — Practical resistance in objectively worse positions

Identify the opponent's easiest route to victory, then choose legal resources that complicate or prevent it without unnecessarily worsening the objective position. Preserve activity, create real choices, and seek defensible transitions. A move that relies solely on an opponent missing a trivial tactic is not necessarily good practical resistance.

### ADV-F10 — Defensive strategy as a coherent style

For a player who prefers to force opponents to approach, the goal is controlled counterplay rather than passivity. Build flexible defenses, contest central breaks, deny entry squares, and maintain pieces capable of counterattacking. Invite trades only when they activate your pieces or open useful lines; a bait is sound only if declining it does not defeat your plan. Avoid confusing a cramped position with a secure one.

---

## G. Opening repertoire and transitions

### ADV-G01 — Repertoire design

A repertoire is a connected set of responses and resulting positions, not a collection of memorized move sequences. Build one primary White approach and dependable responses as Black to the main first-move families. Cover plausible sidelines and transpositions rather than only popular main lines. Select structures you enjoy and understand, while deliberately practicing positions that expose your weaknesses.

For each opening branch, record the purpose of key moves, opponent's alternatives, typical pawn skeleton, best and worst pieces, freeing breaks, tactical motifs, and typical endgames. Avoid memorizing moves beyond the point where you understand the position they produce.

### ADV-G02 — Move order and transposition

Different move orders can lead to the same position, but intermediate positions may allow different options. A premature development move can permit a pawn advance, pin or tactical shot that the normal sequence prevents. Compare available replies at each step. Castling rights, en passant availability and side to move are relevant when identifying equivalent positions.

### ADV-G03 — Opening family plan map

| Family | Typical strategic questions (variation-dependent) |
|---|---|
| Italian Game | Central d4 break, maneuvering with c3/d3, bishop activity, f7 pressure and king safety. |
| Ruy Lopez | Pressure on e5, central tension, knight maneuvering, queenside expansion and timing of ...d5. |
| Queen's Gambit Declined | Central tension, light-squared bishop development, ...c5 or ...e5 breaks, Carlsbad or IQP transitions. |
| Slav and Semi-Slav | Preservation of d5, development of the c8 bishop, central ...c5 or ...e5, queenside pawn retention versus development. |
| Sicilian | Asymmetric pawn structure, d-file and c-file activity, central breaks, attack races; no universal plan across all Sicilians. |
| French | Pressure on the d4/e5 chain, freeing the c8 bishop, center versus wing play. |
| Caro-Kann | Stable central structure and bishop development; timely ...c5 or other freeing breaks, depending on the line. |
| King's Indian | Central concessions in exchange for counterattack, timing of flank breaks, handling the locked center. |
| Grünfeld | Attacking White's pawn center with pieces and pawn breaks; dynamic rather than purely static evaluation. |
| Nimzo-Indian | Pressure on c3, control of e4, potential bishop-pair versus structural compensation. |
| English/Réti | Flexible development, control of central squares from the flanks, transposition management. |

These are research prompts, not recommendations of specific theoretical moves. Exact opening lines must be validated separately against a current database and analysis engine.

### ADV-G04 — Gambits and prepared novelties

A gambit offers material for development, initiative, structure or other compensation. Learn how to accept, decline and return the material. A novelty is a move absent from a defined reference dataset, not necessarily an objectively superior move. Use dated opening databases, sample sizes, rating/time-control filters and engine analysis before making novelty or popularity claims.

### ADV-G05 — Exiting theory gracefully

When an unfamiliar move appears, stop trying to recall a memorized answer. Reassess threats, center, development, king safety and relevant breaks. Ask what changed relative to the position you expected. Punish only genuine inaccuracies; unfamiliar does not mean unsound.

### ADV-G06 — Opening preparation against an opponent

Review public games available for the intended competition or training. Study recurring structures and decision errors rather than merely selecting obscure traps. Prepare a playable fallback if the opponent deviates. Avoid external assistance during live games where it is prohibited. Use preparation to reach understandable positions, not to replace independent thinking.

### ADV-G07 — Middlegame and endgame transition

Before an opening exchange or structural change, ask what the resulting middlegame requires. Will a pawn become isolated? Does a bishop become strong or weak? Which side benefits from queens leaving? Which rook file or knight square will matter? This is the bridge from opening memorization to actual opening understanding.

---

## H. Advanced endgame technique

Endgames combine strategic judgment with exact calculation. A single tempo or square may change a win into a draw. Use tablebases for exact covered positions and distinguish theoretical positions from superficially similar ones.

### H1. King and pawn endings

- **ADV-H01 — Key squares:** Identify squares the attacking king must occupy to force promotion under the specific pawn geometry. The rules vary with pawn rank, rook pawns, and blockers. Recalculate rather than applying one diagram everywhere.
- **ADV-H02 — Opposition, distant opposition and corresponding squares:** Opposition is one means of controlling access. Corresponding squares generalize the idea: a defender may need a specific response square to maintain a blockade. When neither king can penetrate directly, map the available entry routes and responses.
- **ADV-H03 — Triangulation:** Use a three-move king route to transfer the move to the opponent while recreating the relevant position. Works only where movement geometry and opponent restrictions permit it.
- **ADV-H04 — Shouldering and body checks:** Use the king to cut off the opposing king's route to a key area. Calculate both kings' travel times, legal adjacency restrictions and pawn races.
- **ADV-H05 — Breakthroughs and outside passed pawns:** A breakthrough may sacrifice pawns to create an unstoppable passer. An outside passer can divert the king from the other wing. Verify capture orders, king access, promotion with check, and counter-promotion.
- **ADV-H06 — Reserve tempi and mutual zugzwang:** Count waiting moves and evaluate the position with either side to move. Before trading into a pawn ending, calculate exact outcomes; do not assume an extra pawn wins.
- **ADV-H07 — Réti-style dual-purpose king moves:** A diagonal king route can simultaneously approach a friendly pawn and pursue an opposing passed pawn. Look for paths that preserve multiple threats rather than treating the goals independently.

### H2. Rook endings

- **ADV-H08 — Rook activity:** Active rooks can attack multiple targets, check the king and support passed pawns. A passive rook protecting one pawn may concede more than that pawn is worth. The best defensive move may activate a rook at the cost of material.
- **ADV-H09 — Cutoff and checking distance:** Use a rook to separate the king from the pawn or from a supporting square. The defending rook needs sufficient distance for checks to remain effective. Check whether the king can approach and attack the rook or find cover.
- **ADV-H10 — Lucena:** A standard winning rook-and-pawn configuration in which the stronger king is in front of an advanced non-rook pawn and the enemy king is sufficiently cut off. The bridge-building technique uses the rook to shield the king from checks. Learn exact conditions and execute from verified positions, not from the name alone.
- **ADV-H11 — Philidor:** A standard drawing rook-and-pawn configuration. The defender uses the third rank from their side (sixth from the attacker's side) to prevent the enemy king from advancing, then uses rear checks after the pawn advances. Exact setup, pawn location and timing matter.
- **ADV-H12 — Vančura defense:** A drawing technique for certain rook-and-rook-pawn versus rook endings with the attacking rook in front of its pawn and the pawn not beyond the sixth rank. The defender's rook attacks the pawn from the side and can check the approaching king laterally; king placement and checking distance are critical. If the pawn advances, the defensive plan may change to rear attack. It is not a universal draw for all rook-pawn endings.
- **ADV-H13 — Short-side defense:** In suitable rook endings, the defender keeps the king on the short side of the passed pawn and checks from the long side to maximize checking distance. This is geometry-dependent; verify whether the king or rook has time to reach the necessary squares.
- **ADV-H14 — Rook behind the passed pawn:** A common placement guideline for supporting one's own passer or attacking an enemy passer from behind. Front or side placement can be better when it permits active checks, cuts off the king, or supports a tactical resource.
- **ADV-H15 — Rook ending conversion:** Coordinate king and rook, restrain counterplay, create a passed pawn or a second target, and exchange into a verified winning pawn ending when available. Avoid becoming passive just to retain a small material lead.

### H3. Minor-piece endings

- **ADV-H16 — Bishop against knight:** Bishops thrive on open positions and targets on both wings; knights may be superior in fixed structures with accessible outposts. Compare mobility, king placement, passed-pawn geometry and accessible targets.
- **ADV-H17 — Same-colored bishops:** Seek active diagonals, favorable pawn placement, king penetration and opportunities to trade into a winning pawn ending. A bad bishop can become decisive when its defensive obligations prevent activity.
- **ADV-H18 — Opposite-colored bishops:** Pure bishop endings often provide drawing chances because each bishop controls squares the other cannot challenge. Two widely separated passed pawns, king penetration or a vulnerable blockade can still win. With other pieces present, the inability to contest the enemy bishop's color can make an attack especially dangerous.
- **ADV-H19 — Wrong-colored bishop and rook pawn:** In the classic bishop-and-rook-pawn ending, the defending king can draw if it reaches the promotion corner that the attacking bishop cannot control and cannot be dislodged in time. If the king cannot reach that corner, the position may win.
- **ADV-H20 — Knight endings:** Calculate routes and reserve tempi, especially where a knight must stop a distant passer. The knight changes square color every move, so its maneuvering options and access to key squares differ from a king's. Do not assume a knight ending with an extra pawn is automatically won.
- **ADV-H21 — Bishop and knight mate:** Learn how to drive the bare king to a corner controlled by the bishop, using coordinated king, bishop and knight movement. The wrong corner requires transferring the king along the edge; practice a verified technique such as the W maneuver. Manage the move-count rule.

### H4. Queen and mixed-material endings

- **ADV-H22 — Queen endings:** Centralize the queen where appropriate, coordinate with king and passed pawns, and calculate perpetual checks and queen trades. A passed pawn near promotion may decide the result despite an apparently small material imbalance. King shelter can be more important than extra pawns.
- **ADV-H23 — Queen versus advanced pawn:** The queen often wins by checking the king away from the pawn and bringing its own king closer. Certain rook-pawn and bishop-pawn configurations near promotion can draw because of stalemate resources, especially when the attacking king is too distant. Validate the exact geometry.
- **ADV-H24 — Queen versus rook:** Use king and queen coordination to restrict the defending king and separate the rook from it; beware of perpetual checks, forks and stalemate resources. Some positions have immediate drawing tactics. Practice with exact tablebases rather than assuming a short conversion.
- **ADV-H25 — Rook versus minor piece:** A rook's nominal material advantage does not guarantee a win. Bare rook versus bishop or knight is often drawn; king position, pawn presence, traps and access to safe defensive squares can change the result.
- **ADV-H26 — Queen versus multiple pieces:** Assess coordination, king safety, protected passed pawns and the ability of minor pieces or rooks to support each other. Nominal point totals do not determine the result. The queen's fork and checking potential must be weighed against durable coordination.

### H5. Exact verification and training

Syzygy tablebases provide exact win/draw/loss information for positions in their coverage, commonly through seven pieces including kings. Access, rules and metric interpretation depend on the implementation. Distinguish distance to zeroing move (DTZ), distance to mate (DTM, when supported), and win/draw/loss (WDL). DTZ is not a mate countdown, and 50-move rule implications must be checked with the current halfmove clock and tablebase semantics. A tablebase outcome is not the same thing as a human-friendly explanation.

Practice by playing both sides from a verified starting position. For winning positions, require preservation of the winning result; for drawing positions, require maintenance of the draw against meaningful resistance. Record alternative successful moves rather than enforcing one arbitrary line.

---

## I. Practical strength and deliberate practice

### ADV-I01 — Time allocation

Use the clock according to decision complexity, not move count alone. Spend more time on irreversible changes, tactical crises and transitions with uncertain consequences. Reserve enough time for the remaining game and account for increment. When time is low, use a short safety scan and choose a viable move instead of trying to solve an entire position from scratch.

### ADV-I02 — Calculation under uncertainty

Distinguish what you know, what you strongly suspect, and what you have not checked. Avoid mistaking a plausible line for a proof. In a balanced position, choose a sound plan you can execute; in a lost position, seek the best genuine resistance; in a winning position, prefer a reliable conversion unless a concrete faster win is established.

### ADV-I03 — Emotional control and risk selection

An opponent's fast move is not proof of preparation or confidence. A prior mistake does not justify a reckless sacrifice. Reset the evaluation after every move and respond to the actual position. Adjust risk to the objective situation, clock, and competition goals; don't conflate an objectively strong move with the best practical decision under all circumstances.

### ADV-I04 — Analyze games before consulting the engine

Mark moments of uncertainty, write candidate moves and intended plans, and record what you thought the opponent threatened. Identify the first decision that caused a meaningful problem rather than only the final blunder. Then compare with engine analysis, check alternative moves, and extract a transferable lesson.

Classify errors by root cause: missed threat, incomplete candidate generation, incorrect visualization, premature pruning, misjudged structure, misunderstanding of a theoretical ending, time pressure, or emotional decision. A single move can have more than one cause; inferred causes should not be presented as established facts without player confirmation.

### ADV-I05 — Engine literacy

Stockfish is an analysis reference, not a human explanation engine. Use a consistent engine version, search budget, options and evaluation perspective. MultiPV can expose several candidate continuations; increasing it typically changes the work devoted to each line. Report depth and other search metadata where meaningful. Evaluation values can shift as search deepens, and normalized centipawn scores are not a literal count of material. WDL output represents the engine's model under its calibration assumptions, not a guaranteed real-world human winning probability.

Compare candidate moves at the same root position, with consistent perspective and suitable analysis budgets. Do not compare unrelated scores from opposite sides to move without normalizing them. Mate scores must be handled separately from ordinary numerical scores. Never let an LLM invent an engine result or imply a searched line is exhaustive simply because it is the principal variation.

### ADV-I06 — Structured improvement cycles

| Session | Suggested activity | Review outcome |
|---|---|---|
| Calculation | Solve difficult positions without moving pieces; write main line and resistance | Identify missed candidates, defensive resources and visualization errors |
| Strategy | Annotate a master game before revealing each important move | Compare plans and structural reasoning, not only exact moves |
| Endgames | Drill verified win/draw positions from both sides | Preserve theoretical outcome under resistance |
| Repertoire | Review one structure and its likely transitions | Explain plans independently of memorized moves |
| Serious game | Play a longer time control and record critical decisions | Identify repeatable process weaknesses |
| Review | Revisit previous failures on new positions | Demonstrate transfer and retention |

Progress should be measured by fewer recurring decision errors, better independent application, and more reliable conversions, not puzzle completion count alone. Rating reflects competitive results over time and is specific to a rating pool and time control.

### I7. Model-game study assignments

Use a reputable PGN source and review full games, not isolated highlights. The following are classic study targets; no move-by-move analysis is claimed here.

| Game | Suggested focus |
|---|---|
| Capablanca–Tartakower, New York 1924 | Rook activity, king activation and pawn conversion |
| Botvinnik–Capablanca, AVRO 1938 | Strategic buildup and tactical transformation |
| Petrosian–Spassky, World Championship 1966, game 10 | Coordination, initiative and exchange-sacrifice ideas |
| Fischer–Taimanov, Candidates 1971, game 4 | Piece quality and technical conversion |
| Kasparov–Topalov, Wijk aan Zee 1999 | Long forcing calculation and king attack |
| Carlsen–Anand, World Championship 2013, game 5 | Practical pressure and endgame conversion |

For each game: identify critical positions, compare candidate moves, examine the losing side's best resistance, explain what changed after each important transformation, and verify lines against a trusted engine or annotated source.

---

## J. Integration with Zero's advanced teaching system

### J1. Concept registry and dependencies

Keep the foundational handbook as the prerequisite curriculum. The advanced IDs are proposals. Where an advanced concept extends an existing entry (e.g. prophylaxis, Lucena, Philidor, Greek Gift), link it to that entry or represent it as a higher competency level; do not create conflicting mastery records for the same concept.

Track distinct capabilities:

| Evidence class | What it actually demonstrates |
|---|---|
| Introduction | The concept was delivered successfully |
| Verbal recall | The player can explain the concept |
| Recognition | The player identifies a relevant feature in a position |
| Application | The player independently executes a valid solution or plan |
| Transfer | The player applies the concept in a materially different position |
| Retention | The player demonstrates competence after an interval |

Verbal fluency is not a substitute for practical application. Do not count assisted moves, coach-revealed solutions, repeated attempts in the same game, or vague agreement as independent evidence. Retain existing production gates and dismissal/receptiveness policy; this guide does not authorize changes to them.

### J2. Teaching through contrasting positions

Advanced concepts require examples where they work and where they fail. For every concept, author a positive example, a superficially similar counterexample, a recognition prompt, an application exercise with acceptable alternatives, and a delayed transfer test. Use the counterexample to prevent the player from learning a slogan instead of the underlying judgment.

Example exercise specification (illustrative schema, not a production payload):

```json
{
  "concept_id": "ADV-B03",
  "prerequisites": ["opponent_threat_recognition", "pawn_breaks"],
  "exercise_status": "requires_position_authoring_and_validation",
  "position_fen": null,
  "prompt": "What does your opponent most want to achieve here?",
  "required_evidence": ["identify_counterplan", "select_viable_response"],
  "accepted_moves": [],
  "counterexample_id": null,
  "validation": {"engine_version": null, "search_budget": null, "verified": false}
}
```

Do not deliver a placeholder exercise as a playable position. Use actual registered prerequisite IDs once the project schema is known.

### J3. Position-aware teaching gates

A position may be suitable for instruction when a concept is genuinely relevant, its factual description is verified, the player has the necessary prerequisites, and the lesson will not conflict with current gameplay or assistance settings. Avoid interrupting a player in a forcing sequence or providing unauthorized live hints. An explicit request and an unsolicited lesson are different delivery intents; respect existing rules for each.

For tactical exercises, verify legal continuations, strongest defenses and alternative solutions. For strategic exercises, define observable success criteria and reasonable candidate alternatives; no single exact move is necessarily required. For endgames, use exact tablebases where possible and ensure move-count semantics are handled.

### J4. Authored four-beat dialogue samples

These are general concept dialogue drafts. Any assertion about a current board must come from verified position evidence, not these templates alone.

#### Prophylaxis — ADV-B03

**Introduction:** “Before you decide what you want to do, Uncle Rad, ask what your opponent wants to do. Sometimes the strongest move is the one that makes their best plan impossible. That's prophylaxis.”

**Recall:** “If we're looking for a prophylactic move, whose plan are we trying to understand first?”

**Correction:** “Not quite. It's not just protecting your pieces. You're identifying their intended plan and deciding whether to prevent it before it becomes a threat.”

**Confirmation:** “Exactly! You're thinking about their next decision, not just their last move.”

#### Two weaknesses — ADV-B05

**Introduction:** “One weakness can keep a defender busy. Two weaknesses on different parts of the board can force them to choose. The trick is creating the second without throwing away the first.”

**Recall:** “Why might we stop attacking a well-defended pawn and look for a target somewhere else?”

**Correction:** “The goal isn't to collect random targets. We want the defender to struggle to protect both at once.”

**Confirmation:** “That's it. Make their pieces work two jobs they can't do at the same time.”

#### Intermediate move — ADV-A05

**Introduction:** “An exchange doesn't always have to happen in the expected order. A check or stronger threat can come first. That's an intermediate move, or zwischenzug.”

**Recall:** “Before automatically recapturing, what alternative should we look for?”

**Correction:** “A recapture might still be right, but check whether a more urgent threat changes the sequence in our favor.”

**Confirmation:** “Yes! The order of moves can matter just as much as the moves themselves.”

#### Dynamic compensation — ADV-B08

**Introduction:** “Material is important, but sometimes you can trade it for activity, control, or a dangerous initiative. Compensation has to survive the opponent's best response.”

**Recall:** “What makes a positional sacrifice different from simply giving away material?”

**Correction:** “A sacrifice needs something real in return. An impressive-looking attack isn't enough if they can neutralize it and keep the material.”

**Confirmation:** “Right. You're evaluating what the material actually buys you.”

#### Active defense — ADV-F02

**Introduction:** “Defending doesn't always mean backing away. You can challenge their attackers, open a useful line, or create counterplay. Just make sure their original threat is still answered.”

**Recall:** “Why can a passive defense fail even when every piece is currently protected?”

**Correction:** “They may be able to improve indefinitely while we have no useful moves. We need to look for a real way to disrupt that.”

**Confirmation:** “Exactly. A good defense doesn't always wait for permission to fight back.”

#### Transforming an advantage — ADV-B07

**Introduction:** “You don't have to keep the same advantage forever. Sometimes you trade activity for a better ending, or return material to remove their counterplay.”

**Recall:** “When deciding whether to trade, what should we evaluate?”

**Correction:** “Not just the pieces that disappear. Evaluate the position we'll actually have afterward.”

**Confirmation:** “That's right. We're trying to win the game, not preserve our favorite advantage.”

### J5. Coaching behavior and deterministic evidence

The game backend owns legal moves, position state, engine results, concept evidence, exercise registration, and authorization. Zero receives read-only position facts and validated analysis, then explains them in character. The dialogue model must not create a legal move list, declare a forced mate without evidence, write directly to a profile, or determine success solely from persuasive player language.

Use precise confidence wording. A proven tablebase outcome may be stated exactly within its supported rules. An engine preference should be attributed to the current analysis. A plausible strategic idea without verification should be labeled a candidate, not a guaranteed win. When alternatives are close or the search is unstable, acknowledge the ambiguity.

### J6. Practical progression

Gate advanced topics by demonstrated readiness rather than a hard Elo threshold. A player may be good at calculating tactics while needing fundamental rook-ending training. Teach relevant concepts opportunistically, reinforce repeated independent failures using the existing recommendation system, and use delayed exercises to test transfer. Keep explanations concise during play and reserve extensive variations for explicit study or post-game review.

The highest level of mastery is not knowing what a concept is called. It is understanding when it matters, when it doesn't, and how to choose among competing principles under resistance.

---

## K. Reference and further study

### Online references

- FIDE Laws of Chess: https://handbook.fide.com/chapter/E012023 — formal rules and results.
- Chess.com, pawn-structure curriculum: https://www.chess.com/lessons/every-pawn-structure-explained — structural families and typical plans.
- Chess.com, Carlsbad structure: https://www.chess.com/terms/carlsbad-pawn-structure-chess — minority attack and alternative plans.
- Rook and pawn versus rook endgame: https://gambiter.com/chess/endgame/Rook_and_pawn_versus_rook_endgame.html — named theoretical setups and defensive techniques.
- Official Stockfish documentation: https://official-stockfish.github.io/docs/stockfish-wiki/Stockfish-FAQ.html — search, evaluation and WDL interpretation.
- Lichess tablebase service: https://tablebase.lichess.ovh/ — exact endgame lookup within supported coverage.

### Books for further study

- Jacob Aagaard — *Grandmaster Preparation: Calculation*.
- Mark Dvoretsky — *Dvoretsky's Endgame Manual*.
- Mauricio Flores Rios — *Chess Structures: A Grandmaster Guide*.
- Johan Hellsten — *Mastering Chess Strategy*.
- Boris Gelfand — *Positional Decision Making in Chess* and *Dynamic Decision Making in Chess*.
- Jesús de la Villa — *100 Endgames You Must Know*.
- John Nunn — *Understanding Chess Endgames*.

These works are suggested study resources, not reproduced content. No claim is made that every entry has been independently verified by running an engine. Exact FENs, principal variations, tablebase queries, authored assessment answers and production registry mappings remain separate implementation work.
