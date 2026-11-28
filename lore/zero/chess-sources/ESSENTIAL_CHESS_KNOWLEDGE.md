# Essential Chess Knowledge

**A structured reference and teaching curriculum for Piece Between Worlds**\
Version 1.0 | Standard chess | Beginner through practical intermediate play

## Purpose and scope

This handbook teaches what a player needs to understand to play legal chess, recognize threats, form plans, calculate variations, and convert advantages. It is organized by dependency rather than by estimated Elo. A player can know an advanced idea while still having gaps in foundational knowledge.

Rules are distinguished from heuristics. Rules determine legal moves and results; heuristics are useful defaults that can be overridden by concrete calculation. Named tactical patterns and opening principles are not guarantees of success. The authoritative reference for formal rules is the [FIDE Laws of Chess, effective 1 January 2023](https://handbook.fide.com/chapter/E012023), especially Articles 1–3, 5–6 and 9 and Appendix C. Tournament procedures may vary with the event and online implementation.

## Curriculum at a glance

| Stage | Subject | Demonstrated outcome |
|---|---|---|
| 1 | Board, pieces, legal moves | Completes a legal game and understands why moves are illegal |
| 2 | Safety, threats and basic tactics | Notices immediate threats and wins undefended material |
| 3 | Opening and development | Reaches a playable middlegame with an active army and a reasonably safe king |
| 4 | Calculation and tactical patterns | Finds and verifies multi-move combinations |
| 5 | Positional strategy | Chooses plans based on the specific board rather than memorized rules |
| 6 | Endgames and conversion | Converts basic winning positions and recognizes drawing resources |
| 7 | Practical play and analysis | Manages time, evaluates decisions and learns from complete games |

---

## 1. Board and rules

### 1.1 Board literacy

- **R01 — Board geometry.** The board contains 64 squares, arranged into eight files (a–h), eight ranks (1–8), and diagonals. White's right-hand corner is light. The four central squares are d4, e4, d5 and e5.
- **R02 — Starting position.** White's back rank from a1 to h1 is rook, knight, bishop, queen, king, bishop, knight, rook. Black mirrors it on rank 8, with its queen on d8 and king on e8. Pawns occupy ranks 2 and 7. White moves first; turns alternate.
- **R03 — Occupancy and captures.** A piece may not land on a friendly piece. An ordinary capture removes an enemy piece from the destination. Sliding pieces cannot move through occupied squares. The king is never captured; checkmate ends the game.

### 1.2 Piece movement and approximate values

| ID | Piece | Movement | Approximate relative value |
|---|---|---|---:|
| R04 | Pawn | One square forward if empty; optionally two from its starting rank if both squares are empty; captures one square diagonally forward | 1 |
| R05 | Knight | Two squares along one axis and one along the other; can jump intervening pieces | 3 |
| R06 | Bishop | Any unobstructed distance diagonally; stays on its original square color | 3 |
| R07 | Rook | Any unobstructed distance horizontally or vertically | 5 |
| R08 | Queen | Any unobstructed distance horizontally, vertically or diagonally | 9 |
| R09 | King | One square in any direction, provided the destination is safe | Not meaningfully exchangeable |

Values are planning approximations, not points awarded by the rules. Bishops and knights are not always equal in practice; a pawn can be worth more than a piece when it is close to promotion. The king is indispensable, not infinitely valuable as an ordinary material unit.

### 1.3 Special moves

- **R10 — Castling.** The king moves two squares toward its original rook; the rook passes to the adjacent square on the king's other side. The king and that rook must never have moved, the intervening squares must be empty, and the king cannot begin, cross or finish on an attacked square. The rook may be attacked. Kingside castling: O-O. Queenside: O-O-O. Returning the king or rook to its original square does not restore lost rights.
- **R11 — En passant.** When a pawn advances two squares from its starting rank and finishes beside an opposing pawn, that opposing pawn may capture it as if it had advanced only one square. This is available only on the immediately following move and only if the capture is legal with respect to king safety. Example: White pawn e5, Black plays d7–d5; White may play exd6, removing the pawn on d5.
- **R12 — Promotion.** A pawn reaching the far rank must become a queen, rook, bishop or knight of its own color, even if no such piece was previously captured. The new piece acts immediately. Choosing a non-queen piece is called underpromotion; it can avoid stalemate or create a unique tactical resource.

### 1.4 King safety and results

- **R13 — Check.** A king is in check when an enemy piece attacks its square. A legal response must remove the check: move the king, capture the checker, or interpose a piece where possible. A double check requires a king move. A player cannot leave their own king attacked, and kings cannot stand next to each other. A pinned enemy piece can still attack a square for purposes of king safety.
- **R14 — Checkmate.** The side to move is in check and has no legal move. The checking side wins. Material superiority is irrelevant once mate occurs.
- **R15 — Stalemate.** The side to move is not in check and has no legal move. The result is a draw, even if the other side has overwhelming material.
- **R16 — Dead position.** Neither player can deliver checkmate by any possible sequence of legal moves. Common examples are king versus king, king and bishop versus king, and king and knight versus king. Inability to force mate is not necessarily a dead position: two knights against a bare king can produce mate with cooperation.
- **R17 — Repetition.** A player may claim a draw at the third occurrence of the same position (including a qualifying intended move under FIDE procedure); five occurrences cause an automatic draw. Positions must have the same side to move, same pieces on the same squares and same available moves, including relevant castling and en passant rights. The occurrences need not be consecutive.
- **R18 — Move-count draws.** A draw can be claimed after 50 moves by each side without a pawn move or capture; after 75 by each side it is automatic unless the final move delivers checkmate. A qualifying intended move can also support the 50-move claim under FIDE procedures. Digital platforms may automate claims differently.
- **R19 — Other results.** Resignation normally concedes the game; draw by agreement is possible subject to event rules. A time loss normally awards the opponent a win unless they could not possibly mate by any legal sequence, in which case it is a draw. Formal game result notation: 1-0, 0-1, 1/2-1/2.
- **R20 — Chess clock.** Each player has an allotted time. Increment adds time per completed move; delay postpones clock consumption under the specific clock mode. A 10+5 control means ten minutes initially and a five-second increment per move.

### 1.5 Notation

- **R21 — Standard algebraic notation (SAN).** K king, Q queen, R rook, B bishop, N knight; pawn moves have no piece letter. `Nf3` means a knight moves to f3; `exd5` means an e-file pawn captures on d5; `Qh7+` gives check; `Qh7#` gives mate. Ambiguous same-type moves include origin file, rank or both as needed, e.g. `Nbd2`. A promotion is written `e8=Q` in common digital SAN. `1. e4 e5 2. Nf3` records a move sequence.
- **R22 — Position and game records.** FEN describes a position, side to move, castling rights, en passant target, halfmove counter and fullmove number. PGN stores games and annotations. UCI coordinate moves such as `e2e4` identify origin and destination; a promotion appends a piece letter, e.g. `e7e8q`. FEN alone does not encode the complete repetition history.

**Mastery checkpoint:** Identify the board coordinates and legal destinations of every piece; demonstrate castling, promotion and en passant; distinguish checkmate, stalemate and other draws; read a short game in SAN.

---

## 2. Safety and fundamental tactical awareness

- **S01 — Attacked vs. defended.** A piece is attacked if an enemy piece threatens its square, and defended if a friendly piece can recapture or protect it in the relevant context. Count legal captures, not just geometric attackers: pins and king safety can change what is possible.
- **S02 — Hanging piece.** Material that can be captured without adequate compensation. A defended piece can also hang if its defender cannot legally or profitably recapture.
- **S03 — Loose piece.** An undefended piece is a potential tactical target even if it is not currently attacked. Multiple loose pieces make forks and double attacks more dangerous.
- **S04 — Threat recognition.** After every opponent move, ask what changed: which lines opened, which squares are attacked, which defenders moved, and whether mate or a material loss is threatened.
- **S05 — Safe squares.** Before moving a piece, identify whether the destination is attacked and what happens after the opponent's strongest capture or threat. A square can be attacked yet safe to occupy if a capture is unfavorable or impossible.
- **S06 — Exchanges and recaptures.** A capture sequence may change material and position. Start from the opponent's best response, not an assumed automatic recapture. Zwischenzugs, pins and threats can change exchange outcomes.
- **S07 — Checks, captures, threats.** Examine forcing moves for both sides. Checks are not automatically good and not all forcing threats are checks. A quiet defense may be the best move.
- **S08 — Mate threats.** Look for checks that restrict escape squares, attacks on undefended king-adjacent squares and threats of mate on the next move.
- **S09 — Blunder check.** Before committing: is my king safe, does my opponent have a forcing reply, did I leave material undefended, and did my move open a line against me?

**Practice:** Given an unfamiliar position, name every immediate opponent threat, find a legal response and explain why the tempting unsafe move fails. Repeat without move highlighting or coaching.

---

## 3. Opening fundamentals

The opening is the transition from the starting position into a functional middlegame. Its end is not determined by a fixed move number.

- **O01 — Center control.** Central squares provide mobility and access to both wings. Control them with pawns, pieces, or pressure from a distance; occupying every central square is not necessary.
- **O02 — Development.** Bring pieces off their starting squares to useful locations. A developed piece influences relevant squares and participates in a plan. Knights and bishops usually develop before major pieces, subject to tactics.
- **O03 — Tempo.** A unit of move opportunity. Repeatedly moving a piece without a concrete reason can surrender development time; forcing an opponent to respond can gain time. A forced move is not always a useful tempo gain.
- **O04 — King safety.** Castle when it improves safety and coordination, but assess the actual pawn structure, enemy activity and available alternatives. Castling into an attack is not automatically safe.
- **O05 — Early queen exposure.** Developing the queen too early can invite attacks that also develop the opponent's pieces. Early queen moves are justified when the position calls for them.
- **O06 — Connect the rooks.** Clear the back rank between the rooks, often by developing minor pieces, moving the queen and castling. Connected rooks defend one another and can coordinate on files.
- **O07 — Pawn moves and commitment.** Pawns cannot retreat. Opening pawn moves should contest space, release pieces or support a plan; excessive or careless pawn moves can weaken squares and delay development.
- **O08 — Opening families.** Open games often arise from 1.e4 e5; semi-open games from other replies to 1.e4; closed and semi-closed families commonly arise from 1.d4 and its replies. These names classify openings, not guaranteed pawn structures.
- **O09 — Opening preparation.** Learn a small set of playable structures, typical plans and threats before memorizing long move sequences. Know why each move is played and what to do when the opponent deviates.
- **O10 — Transpositions.** Different move orders can reach the same position. A move order matters when one sequence permits a tactical or strategic option another avoids.
- **O11 — Gambit.** An intentional early material offer for development, initiative, space or attack. Compensation must be evaluated concretely; declining a gambit is often possible.
- **O12 — Opening traps.** A tempting move can allow a tactical punishment. Learn the threat and its defense, not merely the trap's memorized sequence. Sound development takes precedence over hoping for a mistake.

### Opening repertoire orientation

These are examples to recognize, not required memorization or an opening prescription.

| Family | Typical identifying moves | What it illustrates |
|---|---|---|
| Italian Game | 1.e4 e5 2.Nf3 Nc6 3.Bc4 | Rapid development and pressure toward f7 |
| Spanish (Ruy Lopez) | 1.e4 e5 2.Nf3 Nc6 3.Bb5 | Indirect central pressure and long-term planning |
| Queen's Gambit | 1.d4 d5 2.c4 | Challenging Black's center |
| Slav Defense | 1.d4 d5 2.c4 c6 | Supporting d5 with the c-pawn |
| Sicilian Defense | 1.e4 c5 | Asymmetric central contest |
| French Defense | 1.e4 e6 2.d4 d5 | Pawn chains and central breaks |
| Caro-Kann Defense | 1.e4 c6 2.d4 d5 | Solid central challenge and bishop development plans |
| King's Indian Defense | 1.d4 Nf6 2.c4 g6 3.Nc3 Bg7 | Piece pressure, later central counterplay |

**Mastery checkpoint:** Develop several pieces, contest the center, address king safety and explain the resulting middlegame plan without relying on a memorized script.

---

## 4. Tactical patterns

A tactic is a concrete sequence exploiting a temporary feature of the position. Identify the target, calculate the response and verify that the final position is favorable.

| ID | Pattern | Definition and recognition cue |
|---|---|---|
| T01 | Double attack | One move creates two significant threats. Look for two vulnerable targets. |
| T02 | Fork | One piece attacks multiple targets at once. Knights are especially effective, but all piece types can fork. |
| T03 | Absolute pin | A piece cannot legally move in a way that exposes its own king to attack. Some movement along the pin line may remain legal. |
| T04 | Relative pin | Moving a piece exposes a valuable target other than its king; the move may be legal but costly. |
| T05 | Skewer | A higher-priority target is attacked in front of another target; moving the first exposes the second. |
| T06 | Discovered attack | Moving one piece opens an attack by a different friendly piece. |
| T07 | Discovered check / double check | A move uncovers a check; if the moving piece also checks, both attack the king simultaneously. |
| T08 | Removal of the defender | Capture or otherwise neutralize a piece protecting an important target. |
| T09 | Deflection | Force a defender away from its defensive duty. |
| T10 | Decoy | Lure a piece onto a specific disadvantageous square. |
| T11 | Overloading | A defender has multiple duties it cannot fulfill simultaneously after a forcing move. |
| T12 | Interference | Insert a piece to disrupt a defensive line or coordination between enemy pieces. |
| T13 | Clearance | Vacate a square, file or diagonal so another piece can exploit it. |
| T14 | Zwischenzug (in-between move) | Insert a stronger forcing move before an expected continuation, often before recapturing. |
| T15 | Desperado | A doomed piece makes a useful capture or threat before it is lost. |
| T16 | X-ray | A sliding piece exerts latent influence through an intervening piece or square; this may become direct when the obstruction moves. |
| T17 | Sacrifice | Intentionally give up material for a concrete or positional return. Verify the compensation rather than assuming it. |
| T18 | Trapped piece | A piece has no satisfactory escape route and can be attacked or won. |
| T19 | Perpetual check | Repeated checking that the opponent cannot escape without unacceptable consequences. It can lead to repetition; it is not a separate formal draw rule. |
| T20 | Quiet move | A non-forcing-looking move that creates or prepares a decisive threat or defense. Do not overlook it merely because it is not a check or capture. |

### Essential mating patterns

| ID | Pattern | Key feature |
|---|---|---|
| M01 | Back-rank mate | A rook or queen checks along the back rank while the king's escape is blocked. Creating luft (an escape square) can help. |
| M02 | Ladder mate | Two major pieces progressively restrict the king along ranks or files. |
| M03 | Supported queen mate | A queen delivers close-range check protected by another piece; all escapes must be covered. |
| M04 | Smothered mate | A knight mates a king whose available adjacent squares are blocked, typically by its own pieces. |
| M05 | Arabian mate | Rook and knight coordinate against a king near a corner. |
| M06 | Anastasia's mate | A knight restricts escape while a rook or queen delivers mate along an edge, often with a blocking pawn. |
| M07 | Greek gift | The classic Bxh7+ or ...Bxh2+ sacrifice against a castled king, often followed by knight and queen activity. It is an attacking motif, not automatically sound or a forced mate. |
| M08 | Scholar's mate | A common beginner mating idea combining queen and bishop pressure against f7 (or f2 for Black). Learn how to defend and develop rather than chase it. |

**Mastery checkpoint:** Solve positions containing both successful and unsound examples of a pattern. Name the pattern only after demonstrating the best response and the resulting gain or defense.

---

## 5. Calculation and decision-making

- **C01 — Candidate moves.** Identify plausible checks, captures, threats, defensive necessities and strategic improvements before committing to one line.
- **C02 — Variation.** A hypothetical sequence of moves. Calculate the opponent's strongest reply, then your response. Do not assume cooperation.
- **C03 — Ply and depth.** A ply is one side's move; a full move consists of a White and a Black move. Think in concrete variations rather than claiming a fixed number of moves ahead.
- **C04 — Visualization.** Mentally update piece locations, captured material and attack lines as a variation develops. Return to the original position when comparing a different candidate.
- **C05 — Branching.** More than one enemy response may be plausible. Prioritize forcing replies and refutations, then test relevant alternatives.
- **C06 — Calculation stopping point.** Continue until the immediate tactical uncertainty is resolved or the remaining position can reasonably be evaluated. A material gain midway through a line may be temporary.
- **C07 — Evaluation.** Compare material, king safety, activity, pawn structure, space, initiative and concrete tactical possibilities. No single factor is decisive in every position.
- **C08 — Refutation.** Find the strongest answer that makes your intended move fail. Test a sacrifice or mating attack against the opponent's least cooperative defense.
- **C09 — Static exchange awareness.** Consider the sequence of captures and recaptures on a contested square, including changing attackers and defenders. The cheapest attacker is a useful starting point, not an inviolable rule.
- **C10 — Prophylaxis.** Identify what the opponent wants to accomplish and take action to prevent or reduce it. Preventing counterplay is useful even when no immediate threat exists.
- **C11 — Forcing vs. positional decisions.** If a concrete tactical sequence exists, calculate it first. If not, choose a positionally justified improvement and test it for tactical safety.

### A repeatable move-selection routine

1. What did the opponent's last move change?
2. Is either king in immediate danger? Is any material hanging?
3. What are my strongest candidate moves, including necessary defensive ones?
4. What is the opponent's best reply to each?
5. Which final position is most favorable and practical?
6. Before moving, run one last blunder check.

Use the full routine at critical moments. With little time, prioritize immediate threats, legal king safety and a short blunder scan.

---

## 6. Positional strategy and pawn structure

### 6.1 Activity and coordination

- **P01 — Piece activity.** A piece is active when it influences important squares, creates threats or supports the plan. Raw legal move count is not the same as usefulness.
- **P02 — Improve the worst piece.** In a quiet position, identify the least useful piece and find a meaningful route to improve it. Urgent tactical demands override this principle.
- **P03 — Coordination.** Pieces work together when they cover one another, support shared targets and allow forcing operations without leaving essential defenses behind.
- **P04 — Initiative.** The ability to make threats that constrain the opponent's choices. Initiative may disappear if the opponent consolidates.
- **P05 — Space.** Control of useful territory, especially in the center, which gives pieces room to maneuver and may restrict the opponent. Overextension can create weaknesses.
- **P06 — Open and closed positions.** Open lines usually improve sliding-piece activity; locked pawn structures often reward knight maneuvering and well-timed pawn breaks. Actual piece placement matters more than the label.
- **P07 — Open and semi-open files.** An open file has no pawns; a semi-open file has no friendly pawns. Rooks can use them to pressure targets and penetrate, when entry squares are available.
- **P08 — Outpost.** A useful square, often for a knight, where the opponent cannot easily drive the piece away with a pawn. Protection and strategic relevance matter.
- **P09 — Bishop pair.** Two bishops can cover both square colors and often excel with open diagonals. Their advantage depends on the structure and opposing pieces.
- **P10 — Good and bad bishops.** A bishop may be restricted by its own pawns, especially on its color complex, or have a poor role in the plan. An apparently bad bishop can still defend vital squares or become active outside its pawn chain.
- **P11 — Color complexes and weak squares.** A network of weak light or dark squares can provide invasion routes. Losing a bishop of the relevant color can make these weaknesses harder to defend.

### 6.2 Pawn structures

| ID | Concept | Meaning and practical significance |
|---|---|---|
| P12 | Pawn chain | Pawns connected diagonally so one protects another. The base may be a target, but attacking the head or undermining the chain can also work. |
| P13 | Isolated pawn | No friendly pawn exists on either adjacent file. Can be weak, but may provide open lines, space or dynamic play. |
| P14 | Doubled pawns | Two friendly pawns occupy one file. May be vulnerable, but can open files, control useful squares or reinforce the center. |
| P15 | Backward pawn | A pawn that has fallen behind adjacent friendly pawns and cannot safely advance in the relevant structure. It can be a long-term target. |
| P16 | Passed pawn | No enemy pawn on its own or adjacent files can block or capture it through normal forward progress. Its promotion potential demands attention. |
| P17 | Protected / connected passers | A passer defended by a friendly pawn, or adjacent-file passers that can cooperate. They can restrict the enemy and create promotion threats. |
| P18 | Pawn majority | More pawns on one region of the board than the opponent. Can sometimes create a passed pawn, but structure and activity determine feasibility. |
| P19 | Pawn break | Advance a pawn to challenge an opposing structure, open lines, gain space or create a passer. Timing and resulting weaknesses are crucial. |
| P20 | Blockade | Stop a pawn's advance by occupying a square in front of it. Knights can be effective blockaders, but other pieces may be appropriate. |
| P21 | Pawn islands | Groups of pawns on contiguous occupied files, separated by empty files. More islands can mean more defensive targets, not automatic inferiority. |
| P22 | Minority attack | Use a smaller pawn group to create weaknesses in a larger opposing group, often on a wing. Requires appropriate structural conditions. |

### 6.3 King safety, defense and planning

- **P23 — Pawn shelter and luft.** Pawns near a king can shield it; creating an escape square can prevent back-rank threats, but may weaken the shelter. Assess the tradeoff.
- **P24 — Open lines toward the king.** Open files and diagonals can allow enemy pieces to attack. Count attackers, defenders and entry squares before opening or closing lines.
- **P25 — Exchange strategy.** Decide whether an exchange improves your position, removes counterplay, changes the structure or leads to a favorable ending. Being ahead in material often favors exchanging pieces, not necessarily pawns; never simplify blindly into a draw or loss.
- **P26 — Counterplay.** Active threats or resources that force the opponent to respond. Passive defense can be necessary, but active defense often prevents a stronger side from attacking freely.
- **P27 — Weakness and target selection.** Prefer attainable targets that cannot easily be defended or repaired. Do not attack a theoretical weakness if reaching it costs more than it is worth.
- **P28 — Two weaknesses.** Stretch a defender by creating or attacking a second weakness when the first alone cannot be converted. Avoid allowing tactical counterplay while switching targets.
- **P29 — Restriction and maneuvering.** Limit opposing activity, improve piece placement and prepare a favorable break. A useful waiting move maintains flexibility rather than wasting time.
- **P30 — Plan formation.** Evaluate what is favorable, choose a realistic objective, identify the pieces needed and plan the pawn breaks or routes that support it. Re-evaluate when the opponent changes the position.

**Mastery checkpoint:** Explain a plan using at least two features of the actual position, predict the opponent's likely counterplay, and identify a concrete candidate move that supports the plan.

---

## 7. Endgames and conversion

### 7.1 Basic mating technique

- **E01 — King and queen versus king.** Restrict the enemy king, progressively shrink its available area, bring your king into support and mate at the edge. Avoid stalemate while restricting the king.
- **E02 — King and rook versus king.** Use the rook to cut off territory and the king to support the shrinking barrier. Drive the enemy king to an edge, then mate with king support.
- **E03 — Material and mate potential.** King and two bishops versus king and king, bishop and knight versus king can force mate with correct play. The latter is advanced and lower priority than pawn and rook endings. King and two knights against a bare king generally cannot force mate.
- **E04 — Stalemate awareness.** Before a non-checking move in a dominant position, verify the opponent has a legal reply. Promote carefully when extra queens unnecessarily eliminate escape squares.

### 7.2 King and pawn endings

- **E05 — Active king.** When immediate mating dangers diminish, the king becomes a strong attacking and defensive piece. Centralize or approach key targets when safe.
- **E06 — Opposition.** In direct opposition, kings face each other along a rank or file with one square between them. The side not to move often has the ability to force the other to yield ground, but the objective and pawn placement determine its value. Distant and diagonal forms also exist.
- **E07 — Key squares.** Squares the stronger king can occupy to guarantee promotion in specified king-and-pawn positions with correct play. Their locations depend on the pawn's rank, file and position; rook pawns have special exceptions.
- **E08 — Rule of the square.** Imagine a square extending from an advancing pawn to its promotion rank. In a simple unassisted pawn race, a defending king that can enter the square on its turn can generally catch the pawn. Account for initial double moves, blockers and tactical interference.
- **E09 — Zugzwang.** The obligation to move worsens a position; a player would prefer to pass if that were legal. Common in king-and-pawn and other endings, not simply any forced loss.
- **E10 — Triangulation.** Use a three-move king maneuver or analogous sequence to return to a strategically equivalent position with the move transferred to the opponent, often creating zugzwang.
- **E11 — Outside passed pawn.** A distant passer can distract the defending king while the attacking king wins pawns elsewhere. Calculate whether the opponent can ignore it or race to promotion.
- **E12 — Pawn race.** Compare both sides' promotion times, king routes and checking promotions. The first promotion is not always decisive; calculate the exact resulting position.
- **E13 — Rook pawn exceptions.** A defending king in the appropriate corner may draw king-and-rook-pawn endings even against a more active king. Wrong-colored bishop plus rook pawn is a famous example when the defender reaches the promotion corner.

### 7.3 Rook and minor-piece endings

- **E14 — Active rook.** A rook often belongs behind a passed pawn, friendly or enemy, where it can support or restrain it. Side attacks and cutting off the king may be better in some positions.
- **E15 — Lucena position.** A fundamental winning rook-and-pawn ending pattern: the stronger king is advanced in front of a non-rook passer, the enemy king is cut off, and the rook can build a bridge to shield the king from checks. Exact setup matters.
- **E16 — Philidor position.** A fundamental drawing rook-and-pawn pattern: with the defending king in front of the pawn, use the rook on the appropriate third rank from the defender's perspective to restrict the attacking king, then give rear checks after the pawn advances. The classic defense has specific positional prerequisites.
- **E17 — Opposite-colored bishops.** Pure bishop endings with opposite-colored bishops are frequently drawish even with material imbalances because each bishop controls squares the other cannot challenge. In middlegames with other pieces, opposite-colored bishops may strengthen attacks instead.
- **E18 — Knight versus bishop.** Knights may excel in restricted structures and on stable outposts; bishops can work across both wings and on open diagonals. Compare the actual pawn structure and targets.
- **E19 — Fortresses.** A defensible configuration the stronger side cannot penetrate with best play. Material and engine evaluations alone do not prove a win.
- **E20 — Conversion and drawing resources.** With an advantage, reduce unnecessary risks, activate the king and preserve winning chances. When worse, look for activity, repetition, stalemate, exchanges into drawn endings and fortresses rather than resigning automatically.

**Mastery checkpoint:** Mate with king and queen and king and rook; solve opposition and pawn-race exercises; recognize common rook-endgame positions and explain what creates their win or draw.

---

## 8. Practical play, analysis and ratings

- **A01 — Time management.** Spend more time when the position changes sharply or several plausible candidates exist. Avoid burning most of your clock on familiar opening moves or hopelessly exhaustive calculations.
- **A02 — Playing the position.** A rating, opponent personality or prior result may inform practical choices but does not change legal moves or prove the current evaluation.
- **A03 — Elo.** Ratings estimate relative playing strength within a population. They are not a checklist of concepts mastered. Online, over-the-board, engine and custom game ratings are not automatically interchangeable.
- **A04 — Engine evaluation.** A numerical score commonly estimates advantage in pawn-related units; an engine may use a calibrated scale. A mate score indicates a predicted forced mate within a search result. An evaluation is not a guarantee, and perspective must be specified.
- **A05 — Best move vs. practical move.** Several moves may be viable. A practical choice can prioritize manageable calculation or time constraints, but a losing tactic cannot be excused merely by calling it practical.
- **A06 — Analyze without assistance first.** Review the game, mark critical decisions, reconstruct what you were thinking and propose alternatives before consulting an engine.
- **A07 — Learn from errors.** Separate missed threats, rule gaps, visualization errors, tactical pattern gaps, strategic misunderstandings and clock trouble. Find the earliest meaningful mistake, not just the final blunder.
- **A08 — Engine-assisted review.** Compare candidate moves, inspect relevant variations and verify the reason an alternative works. Do not memorize unexplained evaluation swings.
- **A09 — Deliberate practice.** Study a concept, solve varied examples, revisit it after a delay, and look for independent application in real games. Mixed practice prevents recognition based solely on a puzzle label.
- **A10 — Fair play.** Do not use external assistance in games where it is prohibited. Training and explicitly assisted modes are separate from independent performance measurements.

## 9. Zero's teaching reference

The preceding IDs are proposed curriculum identifiers, not a claim about existing game code or registry keys. Map them to the actual registered concept IDs before integration. The handbook is a knowledge reference, not a set of engine-validated exercise positions.

Each concept should support four authored dialogue beats: introduction, delayed recall question, correction and confirmation. Verbal recall and practical application remain different evidence. A player who can define a fork may still miss one in an unfamiliar game.

| Concept | Introduction | Delayed recall question | Correction | Confirmation |
|---|---|---|---|---|
| R11 — En passant | A pawn can sometimes capture an adjacent pawn that has just advanced two squares. It must do so immediately. | When can you capture en passant, and where does your pawn land? | Not quite. It is only on the next move after the two-square advance; your pawn lands on the square the enemy pawn crossed. | Exactly. You remembered both the timing and the destination. |
| R15 — Stalemate | No legal moves and no check means a draw, not a win. | What happens when your opponent is not in check but has no legal moves? | Remember: checkmate requires check. Without check, no legal moves means stalemate. | Correct. Even a huge material advantage cannot change that draw. |
| T02 — Fork | A single piece can threaten multiple targets at once. | What makes an attack a fork? | A fork uses one piece to attack at least two targets simultaneously. | That's it. Now look for the pattern in a real position. |
| C10 — Prophylaxis | Sometimes the strongest move stops the opponent's plan before it begins. | What are we doing when we play prophylactically? | We are anticipating and limiting the opponent's intended play, not simply defending a piece already under attack. | Exactly. You are thinking about both sides of the board. |
| E09 — Zugzwang | Sometimes the obligation to move is itself the disadvantage. | What is zugzwang? | The key is that every available move worsens the position compared with being able to pass. | Correct. The right to move can become a liability. |

### Recommended evidence model

- **Introduction:** record that a specific teaching beat was actually delivered. Encountering a position alone is not proof of exposure.
- **Recall:** record independent correct, incorrect, partial or unknown responses against an authored rubric. Do not mark correctness merely because the player repeats a supplied answer.
- **Recognition:** distinguish identifying a labeled or highlighted pattern from finding it independently.
- **Application:** require a validated legal move or sequence that achieves the concept's registered objective in its position. A different sound move is not automatically a failure; the exercise must genuinely measure the concept.
- **Reinforcement:** revisit concepts after meaningful delay or repeated independent application failures, using a different example where possible. Keep assisted practice separate from independent evidence. Respect dismissal and explicit requests.
- **Mastery:** treat recall and transfer into real play as separate, revisable records. Avoid equating a concept checklist with an Elo estimate.

The authoritative chess backend should own legal moves, board history, results and exercise verification. The dialogue model should explain verified facts, not invent moves, adjudicate outcomes or change mastery state on its own. Formal rules and position-specific claims should be grounded in validated game state. For a hover overlay, distinguish geometrically attacked squares from legal destinations and from hypothetical moves for the side not currently to move.

## 10. Reference and further study

- [FIDE Laws of Chess](https://handbook.fide.com/chapter/E012023) — official rules, draw procedures, clocks and notation.
- [Lichess Learn](https://lichess.org/learn) — interactive piece movement and basic rules practice.
- [Lichess Practice](https://lichess.org/practice) — tactics, checkmates and fundamental endgame drills.

The examples and wording in this handbook are instructional summaries. Opening theory, advanced theoretical endgames, tournament adjudication edge cases and exhaustive tactical taxonomies are intentionally outside the essential scope.
