namespace Caissa.Core.Zero;

/// <summary>
/// Phase 5.2 production concepts. Definitions are declarative: shared lesson,
/// rubric, exercise and persistence code interprets them. Concept-specific chess
/// truth stays in the observation layer.
/// </summary>
public static partial class ZeroConceptCatalog
{
    public const string CastlingId = "rule.castling";
    public const string HangingPieceId = "tactic.hanging_piece";
    public const string ForkId = "tactic.fork";

    public static ZeroConceptDefinition Castling { get; } = new(
        CastlingId,
        1,
        "castling-rubric-v1",
        "Castling",
        "Castling moves the king two squares toward one rook and places that rook " +
        "on the square immediately on the other side of the king. It requires the " +
        "relevant castling rights, empty intervening squares, and a king that is not " +
        "in check, does not pass through an attacked square and does not finish in check.",
        "authoritative move flag: king moved two squares from its home square",
        new[]
        {
            new ZeroConceptBeat(
                "castling.intro",
                ZeroConceptBeatKind.Introduction,
                "Ah, castling! That's one of my favorite little exceptions to the normal " +
                "rules. Your king moves two squares toward a rook, and that rook jumps over " +
                "to the other side. It's a useful way to tuck your king somewhere safer while " +
                "bringing a rook into play. Just remember, you can't castle out of check, " +
                "through check, or into check.",
                "warm",
                "explain",
                "eureka"),
            new ZeroConceptBeat(
                "castling.quiz",
                ZeroConceptBeatKind.Quiz,
                "Hey, Uncle Rad, do you remember the three restrictions involving check " +
                "that determine whether you're allowed to castle?",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "castling.correction",
                ZeroConceptBeatKind.Correction,
                "Not quite. Think about the king's entire journey. He can't start in check, " +
                "pass through an attacked square, or finish in check. All three parts have " +
                "to be safe.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "castling.confirm",
                ZeroConceptBeatKind.Confirmation,
                "Exactly! It's not enough for the destination to be safe. The king's " +
                "starting square and the square he crosses matter too.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "castling.confirm-assisted",
                ZeroConceptBeatKind.Confirmation,
                "That's the right idea. Since we just went over it, treat this as practice " +
                "rather than a memory test: start, crossing square and destination all have " +
                "to be safe.",
                "patient",
                "reassure",
                "talking_3"),
            new ZeroConceptBeat(
                "castling.clarify",
                ZeroConceptBeatKind.Clarification,
                "You have part of it. Which squares does the king have to cross, and what " +
                "must be true about each one?",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat("castling.clarify-neutral", ZeroConceptBeatKind.Clarification,
                "I think I see what you mean. Could you explain that last part another way?",
                "patient", "coach", "talking_3", TextOnly: true, AnswerBearing: false),
            new ZeroConceptBeat(
                "castling.application",
                ZeroConceptBeatKind.Application,
                "Want to check a few castling positions with me? Tell me whether the king " +
                "can castle, and why.",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "castling.exercise.confirm",
                ZeroConceptBeatKind.Confirmation,
                "That's it. Rights, empty squares and all three check restrictions are " +
                "separate requirements; one failure is enough to forbid castling.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "castling.exercise.correct",
                ZeroConceptBeatKind.Correction,
                "Not that one. Check the king's start, the square it crosses and its " +
                "destination separately. Also remember that castling rights and empty " +
                "intervening squares are required.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "castling.resume",
                ZeroConceptBeatKind.Resume,
                "Back to the game. Castling is often useful for king safety and rook " +
                "development, but it is not automatically the best move in every position.",
                "warm",
                "reassure",
                "talking_1"),
        },
        new[]
        {
            new ZeroConceptCriterion(
                "king_start_not_attacked",
                "The king cannot castle while it is in check.",
                new[] { "in check", "start in check", "currently in check", "king is attacked", "can't castle out of check" },
                new[] { "can castle out of check", "castle while in check", "in check is fine" }),
            new ZeroConceptCriterion(
                "crossing_square_safe",
                "The king cannot pass through an attacked square.",
                new[] { "through check", "crosses an attacked", "cross an attacked", "crossing an attacked", "passes through an attacked", "pass through an attacked", "crossing square", "through an attacked square" },
                new[] { "can pass through check", "can cross an attacked", "can cross through check", "through check is fine", "attacked crossing square is fine" }),
            new ZeroConceptCriterion(
                "destination_safe",
                "The king cannot finish on an attacked square.",
                new[] { "into check", "destination is attacked", "finish in check", "onto an attacked square", "lands in check" },
                new[] { "can castle into check", "into check is fine", "attacked destination is fine" }),
            new ZeroConceptCriterion(
                "king_moves_two",
                "The king moves two squares toward the rook.",
                new[] { "two squares", "king moves two", "two squares toward" },
                new[] { "king moves one square", "king moves three" },
                Required: false),
            new ZeroConceptCriterion(
                "rook_crosses",
                "The rook moves to the other side of the king.",
                new[] { "rook", "jumps over", "other side", "rook moves" },
                new[] { "rook stays", "rook does not move" },
                Required: false),
        },
        FixtureFen: "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1",
        Exercises: new[]
        {
            new ZeroExerciseDefinition(
                "castling.exercise.kingside",
                ZeroExerciseKind.LegalMove,
                ZeroConceptEvidenceKind.Application,
                "White can castle here. Submit the legal kingside castling move in UCI.",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1",
                ExpectedMoveUci: "e1g1"),
            new ZeroExerciseDefinition(
                "castling.exercise.queenside",
                ZeroExerciseKind.LegalMove,
                ZeroConceptEvidenceKind.Application,
                "White can castle here. Submit the legal queenside castling move in UCI.",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1",
                ExpectedMoveUci: "e1c1"),
            new ZeroExerciseDefinition(
                "castling.exercise.blocked",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "The bishop stands on f1. Can White castle kingside?",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "r3k2r/8/8/8/8/8/8/R3KB1R w KQkq - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, the king can still castle."),
                    new ZeroExerciseOption("b", "No, an intervening square is occupied.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "castling.exercise.in-check",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "The black rook attacks e1. Can White castle kingside?",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "4r1k1/8/8/8/8/8/8/R3K2R w KQ - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, the rook is not on the king's path."),
                    new ZeroExerciseOption("b", "No, the king starts in check.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "castling.exercise.through-check",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "The black rook attacks f1. Can White castle kingside?",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "5r1k/8/8/8/8/8/8/R3K2R w KQ - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, only the destination matters."),
                    new ZeroExerciseOption("b", "No, the king would pass through an attacked square.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "castling.exercise.into-check",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "The black rook attacks g1. Can White castle kingside?",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "6rk/8/8/8/8/8/8/R3K2R w KQ - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, the rook attacks only an empty square."),
                    new ZeroExerciseOption("b", "No, the king would finish in check.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "castling.exercise.no-rights",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "The pieces look ready, but White has no castling rights. Can White castle?",
                "castling.exercise.confirm",
                "castling.exercise.correct",
                Fen: "r3k2r/8/8/8/8/8/8/R3K2R w - - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, the pieces are on their home squares."),
                    new ZeroExerciseOption("b", "No, the king or rook has lost the right to castle.", Correct: true),
                }),
        },
        Category: ZeroConceptCategory.SpecialRule,
        Difficulty: ZeroConceptDifficulty.Introductory,
        ObservationTypes: new[] { ZeroConceptObservationKind.CastlingPerformed },
        RelatedConceptIds: new[] { "rule.en_passant" },
        AssistedConfirmationBeatId: "castling.confirm-assisted",
        ResumeBeatId: "castling.resume");

    public static ZeroConceptDefinition HangingPiece { get; } = new(
        HangingPieceId,
        1,
        "hanging-piece-rubric-v1",
        "Hanging pieces",
        "A hanging piece can be captured without adequate compensation. An attacked " +
        "piece is not automatically hanging: its defence, the recapture and the " +
        "opponent's tactical resources all matter. Bounded exchange evidence is " +
        "never exhaustive strategic proof.",
        "player captures after a bounded favorable exchange, or a supported capture " +
        "opportunity is identified from referee-legal moves",
        new[]
        {
            new ZeroConceptBeat(
                "hanging.intro",
                ZeroConceptBeatKind.Introduction,
                "See that? Sometimes a piece is just sitting there without enough " +
                "protection. We call that a hanging piece. Before you grab it, though, " +
                "make sure it's actually free. Chess players have a rather irritating " +
                "habit of leaving presents that turn out to be traps.",
                "warm",
                "explain",
                "eureka"),
            new ZeroConceptBeat(
                "hanging.quiz",
                ZeroConceptBeatKind.Quiz,
                "What do we mean when we say a piece is hanging?",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "hanging.correction",
                ZeroConceptBeatKind.Correction,
                "Almost. A piece being attacked doesn't necessarily mean it's hanging. " +
                "What matters is whether it can be captured without the other player " +
                "getting enough compensation in return.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "hanging.confirm",
                ZeroConceptBeatKind.Confirmation,
                "That's it. An attacked piece isn't automatically a free piece. You've " +
                "got to consider what happens after the capture.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "hanging.confirm-assisted",
                ZeroConceptBeatKind.Confirmation,
                "That's the right idea. Since we just covered it, call this practice: " +
                "look at the defence and the recapture, not just the attack.",
                "patient",
                "reassure",
                "talking_3"),
            new ZeroConceptBeat(
                "hanging.clarify",
                ZeroConceptBeatKind.Clarification,
                "You are close. What has to be true after the capture for the piece to " +
                "count as hanging?",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat("hanging.clarify-neutral", ZeroConceptBeatKind.Clarification,
                "I think I see what you mean. Could you explain that last part another way?",
                "patient", "coach", "talking_3", TextOnly: true, AnswerBearing: false),
            new ZeroConceptBeat(
                "hanging.application",
                ZeroConceptBeatKind.Application,
                "Want to try one? Find the capture that makes the best use of this " +
                "little position.",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "hanging.exercise.confirm",
                ZeroConceptBeatKind.Confirmation,
                "Correct. The piece could be taken, and the bounded exchange did not " +
                "show enough compensation for the other side.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "hanging.exercise.correct",
                ZeroConceptBeatKind.Correction,
                "Not that capture. Check whether the piece is defended, whether a " +
                "recapture follows, and whether the exchange still helps you.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "hanging.resume",
                ZeroConceptBeatKind.Resume,
                "Back to the game. A legal capture is only a start; the defence and the " +
                "recapture decide whether it is really free.",
                "warm",
                "reassure",
                "talking_1"),
        },
        new[]
        {
            new ZeroConceptCriterion(
                "inadequate_protection",
                "The piece is not adequately defended or protected.",
                new[] { "not defended", "undefended", "not protected", "not enough protection", "insufficiently protected", "inadequate protection" },
                new[] { "any attacked piece", "attacked means hanging", "always free", "every attacked piece" }),
            new ZeroConceptCriterion(
                "capturable",
                "The piece can be legally captured.",
                new[] { "can be captured", "capture it", "can capture", "legally captured", "take it", "available to capture" },
                new[] { "cannot be captured", "illegal capture", "not capturable" }),
            new ZeroConceptCriterion(
                "material_gain",
                "The capture wins material without adequate compensation.",
                new[] { "without compensation", "enough compensation", "wins material", "lose material", "free piece", "material gain", "material" },
                new[] { "always wins material", "guaranteed material", "every capture wins material" }),
        },
        FixtureFen: "4k3/8/8/3q4/8/8/3Q4/4K3 w - - 0 1",
        Exercises: new[]
        {
            new ZeroExerciseDefinition(
                "hanging.exercise.capture",
                ZeroExerciseKind.LegalMove,
                ZeroConceptEvidenceKind.Application,
                "Find the capture that wins material in this position. Submit it in UCI.",
                "hanging.exercise.confirm",
                "hanging.exercise.correct",
                Fen: "4k3/8/8/3q4/8/8/3Q4/4K3 w - - 0 1",
                ExpectedMoveUci: "d2d5"),
            new ZeroExerciseDefinition(
                "hanging.exercise.recognize",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "Which description best fits a hanging piece?",
                "hanging.exercise.confirm",
                "hanging.exercise.correct",
                Options: new[]
                {
                    new ZeroExerciseOption(
                        "a",
                        "A piece that can be captured without adequate compensation.",
                        Correct: true),
                    new ZeroExerciseOption("b", "Every piece that is attacked."),
                    new ZeroExerciseOption("c", "Any piece that has not moved yet."),
                }),
            new ZeroExerciseDefinition(
                "hanging.exercise.defended",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "The black king can recapture on d5. Does Qxd5 win material?",
                "hanging.exercise.confirm",
                "hanging.exercise.correct",
                Fen: "8/8/4k3/3q4/8/8/3Q4/4K3 w - - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, the queen is attacked."),
                    new ZeroExerciseOption("b", "No, the recapture restores the material.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "hanging.exercise.illegal",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "Can White's knight on a1 capture the black queen on h8?",
                "hanging.exercise.confirm",
                "hanging.exercise.correct",
                Fen: "4k2q/8/8/8/8/8/8/N3K3 w - - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, the queen is undefended."),
                    new ZeroExerciseOption("b", "No, the knight does not attack that square.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "hanging.exercise.multiple",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "How many legal captures does White's queen have in this position?",
                "hanging.exercise.confirm",
                "hanging.exercise.correct",
                Fen: "4k3/8/8/3q3r/8/8/8/3QK3 w - - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "One."),
                    new ZeroExerciseOption("b", "Two.", Correct: true),
                    new ZeroExerciseOption("c", "Three."),
                }),
        },
        Category: ZeroConceptCategory.TacticalAwareness,
        Difficulty: ZeroConceptDifficulty.Developing,
        ObservationTypes: new[] { ZeroConceptObservationKind.HangingCapture },
        RelatedConceptIds: new[] { "tactic.fork", "rule.en_passant" },
        AssistedConfirmationBeatId: "hanging.confirm-assisted",
        ResumeBeatId: "hanging.resume");

    public static ZeroConceptDefinition Fork { get; } = new(
        ForkId,
        1,
        "fork-rubric-v1",
        "Forks",
        "A fork is one piece attacking two or more opposing targets at the same " +
        "time. Its tactical value depends on whether the threats are legal and " +
        "exploitable. Geometric forks and material-winning forks are different " +
        "claims; every fork does not win material.",
        "referee-legal move creates a piece with two or more attacked valuable targets",
        new[]
        {
            new ZeroConceptBeat(
                "fork.intro",
                ZeroConceptBeatKind.Introduction,
                "Oh, that's a fork! One piece attacking two or more targets at the same " +
                "time. Your opponent suddenly has more problems than moves available to " +
                "solve them. Knights are particularly good at causing that sort of " +
                "inconvenience.",
                "warm",
                "explain",
                "eureka"),
            new ZeroConceptBeat(
                "fork.quiz",
                ZeroConceptBeatKind.Quiz,
                "Suppose one of your pieces attacks two opposing pieces at once. What do " +
                "we call that, and why can it be useful?",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "fork.correction",
                ZeroConceptBeatKind.Correction,
                "Not quite. A fork is about one piece creating multiple threats at the " +
                "same time. The trick is making those threats difficult to answer together.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "fork.confirm",
                ZeroConceptBeatKind.Confirmation,
                "Exactly! One piece, multiple problems. And if your opponent can't solve " +
                "them all, that's where the tactical advantage comes from.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "fork.confirm-assisted",
                ZeroConceptBeatKind.Confirmation,
                "That's the right pattern. Since we just discussed it, treat this as " +
                "practice: one piece, two or more threats, and the opponent may not be " +
                "able to answer all of them.",
                "patient",
                "reassure",
                "talking_3"),
            new ZeroConceptBeat(
                "fork.clarify",
                ZeroConceptBeatKind.Clarification,
                "You have the idea. Can you say which single piece is creating the " +
                "multiple threats?",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat("fork.clarify-neutral", ZeroConceptBeatKind.Clarification,
                "I think I see what you mean. Could you explain that last part another way?",
                "patient", "coach", "talking_3", TextOnly: true, AnswerBearing: false),
            new ZeroConceptBeat(
                "fork.application",
                ZeroConceptBeatKind.Application,
                "Want to find a fork in a practice position? Show me the move that " +
                "gives the knight its most active square.",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "fork.exercise.confirm",
                ZeroConceptBeatKind.Confirmation,
                "That's the fork. Seeing two attacks is not the same as proving you will " +
                "win material; the opponent still has to answer both problems.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "fork.exercise.correct",
                ZeroConceptBeatKind.Correction,
                "Not that move. Look for one piece that can attack two valuable targets at " +
                "the same time, then check whether the opponent can neutralize it.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "fork.resume",
                ZeroConceptBeatKind.Resume,
                "Back to the game. A fork is a pattern, not a promise; always check the " +
                "defence and whether the fork can be broken.",
                "warm",
                "reassure",
                "talking_1"),
        },
        new[]
        {
            new ZeroConceptCriterion(
                "one_piece_multiple_attacks",
                "One piece attacks two or more targets at the same time.",
                new[] { "one piece", "same piece", "two targets", "two pieces", "multiple targets", "at the same time", "simultaneously", "two threats" },
                new[] { "two pieces attack", "two moves", "separate pieces", "one target" }),
            new ZeroConceptCriterion(
                "named_fork",
                "The pattern is called a fork.",
                new[] { "fork" },
                new[] { "not a fork", "called a pin" }),
            new ZeroConceptCriterion(
                "difficult_to_answer",
                "Responding to one threat can leave another exploitable.",
                new[] { "can't answer both", "cannot answer both", "one threat", "other threat", "respond to one", "difficult to answer", "more problems", "solve them all" },
                new[] { "every fork wins material", "always wins material", "guaranteed material", "always wins", "automatically wins" }),
        },
        FixtureFen: "8/3q1k2/8/8/2N5/8/8/4K3 w - - 0 1",
        Exercises: new[]
        {
            new ZeroExerciseDefinition(
                "fork.exercise.knight",
                ZeroExerciseKind.LegalMove,
                ZeroConceptEvidenceKind.Application,
                "Find the knight move that creates a fork. Submit it in UCI.",
                "fork.exercise.confirm",
                "fork.exercise.correct",
                Fen: "8/3q1k2/8/8/2N5/8/8/4K3 w - - 0 1",
                ExpectedMoveUci: "c4e5"),
            new ZeroExerciseDefinition(
                "fork.exercise.queen",
                ZeroExerciseKind.LegalMove,
                ZeroConceptEvidenceKind.Application,
                "Forks are not only for knights. Find the queen move that creates a fork.",
                "fork.exercise.confirm",
                "fork.exercise.correct",
                Fen: "r3k3/8/8/8/3Q4/8/8/4K3 w - - 0 1",
                ExpectedMoveUci: "d4e4"),
            new ZeroExerciseDefinition(
                "fork.exercise.recognize",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "What is a fork?",
                "fork.exercise.confirm",
                "fork.exercise.correct",
                Options: new[]
                {
                    new ZeroExerciseOption(
                        "a",
                        "One piece attacking two or more targets at the same time.",
                        Correct: true),
                    new ZeroExerciseOption("b", "Two pieces attacking one target."),
                    new ZeroExerciseOption("c", "A move that always wins material."),
                }),
            new ZeroExerciseDefinition(
                "fork.exercise.uncertain",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "Does every fork win material?",
                "fork.exercise.confirm",
                "fork.exercise.correct",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, by definition."),
                    new ZeroExerciseOption("b", "No, the opponent may have an adequate defence.", Correct: true),
                }),
            new ZeroExerciseDefinition(
                "fork.exercise.neutralized",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "After Ne5+, Black's f6-pawn can capture the knight. Does the fork guarantee material?",
                "fork.exercise.confirm",
                "fork.exercise.correct",
                Fen: "8/3q1k2/5p2/8/2N5/8/8/4K3 w - - 0 1",
                Options: new[]
                {
                    new ZeroExerciseOption("a", "Yes, a fork always wins material."),
                    new ZeroExerciseOption("b", "No, Black can capture the forking piece.", Correct: true),
                }),
        },
        Category: ZeroConceptCategory.TacticalPattern,
        Difficulty: ZeroConceptDifficulty.Intermediate,
        ObservationTypes: new[] { ZeroConceptObservationKind.ForkCreated },
        RelatedConceptIds: new[] { "tactic.hanging_piece" },
        AssistedConfirmationBeatId: "fork.confirm-assisted",
        ResumeBeatId: "fork.resume");
}
