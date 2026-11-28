using Caissa.Core.Chess;
using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>The four required authored beats and the bounded optional beats.</summary>
public enum ZeroConceptBeatKind
{
    Introduction,
    Quiz,
    Correction,
    Confirmation,
    Clarification,
    Application,
    Deferred,
    Transition,
    Resume,
}

/// <summary>The educational family a concept belongs to.</summary>
public enum ZeroConceptCategory
{
    SpecialRule,
    TacticalAwareness,
    TacticalPattern,
}

/// <summary>Approximate authoring difficulty, not a player rating.</summary>
public enum ZeroConceptDifficulty
{
    Introductory,
    Developing,
    Intermediate,
}

/// <summary>Authoritative observations a concept may consume.</summary>
public enum ZeroConceptObservationKind
{
    CastlingPerformed,
    EnPassantPerformed,
    HangingCapture,
    ForkCreated,
    MissedTacticalOpportunity,
}

/// <summary>One authored line in Zero's voice. Chess facts stay in the rule text.</summary>
public sealed record ZeroConceptBeat(
    string BeatId,
    ZeroConceptBeatKind Kind,
    string Text,
    string Emotion = "calm",
    string Intent = "explain",
    string? PoseId = null,
    bool TextOnly = false,
    bool AnswerBearing = true);

/// <summary>A rubric criterion with deterministic aliases and explicit contradictions.</summary>
public sealed record ZeroConceptCriterion(
    string CriterionId,
    string Description,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Contradictions,
    bool Required = true);

/// <summary>A versioned concept, its authored content and its grading rubric.</summary>
public sealed record ZeroConceptDefinition(
    string ConceptId,
    int Revision,
    string RubricVersion,
    string Title,
    string RuleSummary,
    string Trigger,
    IReadOnlyList<ZeroConceptBeat> Beats,
    IReadOnlyList<ZeroConceptCriterion> Criteria,
    IReadOnlyList<string>? Prerequisites = null,
    bool Enabled = true,
    string? FixtureFen = null,
    IReadOnlyList<ZeroExerciseDefinition>? Exercises = null,
    ZeroConceptCategory Category = ZeroConceptCategory.SpecialRule,
    ZeroConceptDifficulty Difficulty = ZeroConceptDifficulty.Introductory,
    IReadOnlyList<ZeroConceptObservationKind>? ObservationTypes = null,
    IReadOnlyList<string>? RelatedConceptIds = null,
    string? AssistedConfirmationBeatId = null,
    string? ResumeBeatId = null,
    bool IntroductionEnabled = true,
    bool ReinforcementEnabled = true,
    bool ReviewEnabled = true)
{
    public bool IsActive => Enabled && Beats.Count > 0 && Criteria.Count > 0;
}

/// <summary>
/// The small authored catalog. Phase 5.2 has exactly four production concepts:
/// en passant, castling, hanging pieces and forks. A concept without verified
/// triggers or all required authored roles remains dormant rather than being
/// activated from a name alone.
/// </summary>
public static partial class ZeroConceptCatalog
{
    public const string EnPassantId = "rule.en_passant";
    public const string EnPassantAssistedConfirmationBeatId = "en-passant.confirm-assisted";

    public static ZeroConceptDefinition EnPassant { get; } = new(
        EnPassantId,
        1,
        "en-passant-rubric-v1",
        "En passant",
        "A pawn may capture an opposing pawn that has just advanced two squares " +
        "from its starting square and landed beside it, as if that pawn had advanced " +
        "only one square. The capture is made on the passed-over square, removes the " +
        "opposing pawn, and is available only on the immediate next move when legal.",
        "authoritative move flag: en passant",
        new[]
        {
            new ZeroConceptBeat(
                "en-passant.intro",
                ZeroConceptBeatKind.Introduction,
                "Uncle Rad, that was en passant. When an enemy pawn moves two squares " +
                "from its starting square and lands beside one of your pawns, your pawn " +
                "can capture it as though it had only moved one square. But you have to " +
                "do it immediately, on your very next move. It still has to be legal, of course.",
                "warm",
                "explain",
                "eureka"),
            new ZeroConceptBeat(
                "en-passant.quiz",
                ZeroConceptBeatKind.Quiz,
                "Hey, Uncle Rad! Remember en passant? When can a pawn do it, and how " +
                "long does that opportunity last?",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "en-passant.correction",
                ZeroConceptBeatKind.Correction,
                "Not quite! Remember, the enemy pawn has to have just moved two squares " +
                "from its starting square and landed beside your pawn. You capture it on " +
                "the square it passed over, and you only have your immediate next move to " +
                "do it, provided the capture is legal.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "en-passant.confirm",
                ZeroConceptBeatKind.Confirmation,
                "Yes! That's exactly right! Two squares, right beside your pawn, and you " +
                "have to take it immediately. You remembered!",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                EnPassantAssistedConfirmationBeatId,
                ZeroConceptBeatKind.Confirmation,
                "That's the right idea. Since we just went over it, call this practice " +
                "rather than a memory test. You still have to take it on your immediate next move.",
                "patient",
                "reassure",
                "talking_3"),
            new ZeroConceptBeat(
                "en-passant.clarify",
                ZeroConceptBeatKind.Clarification,
                "You have the timing right. Can you tell me what the other pawn has to do first?",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat("en-passant.clarify-neutral", ZeroConceptBeatKind.Clarification,
                "I think I see what you mean. Could you explain that last part another way?",
                "patient", "coach", "talking_3", TextOnly: true, AnswerBearing: false),
            new ZeroConceptBeat(
                "en-passant.application",
                ZeroConceptBeatKind.Application,
                "Want to show me which move is en passant in a little practice position?",
                "warm",
                "coach",
                "talking_2"),
            new ZeroConceptBeat(
                "en-passant.exercise.confirm",
                ZeroConceptBeatKind.Confirmation,
                "That's it. Your pawn lands on the square the other pawn passed over; " +
                "the other pawn is removed from the square where it landed. You must capture immediately.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "en-passant.exercise.correct",
                ZeroConceptBeatKind.Correction,
                "Not that move. Look for the pawn that has just made a double step: " +
                "your pawn moves to the square it passed over, and the other pawn is removed. You must capture now.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "en-passant.choice.confirm",
                ZeroConceptBeatKind.Confirmation,
                "Right. It is not a window of several moves; the opportunity exists " +
                "only on your immediate next move.",
                "pleased",
                "reassure",
                "eureka"),
            new ZeroConceptBeat(
                "en-passant.choice.correct",
                ZeroConceptBeatKind.Correction,
                "Not quite. The chance does not wait for another turn: it is only " +
                "there on your immediate next move.",
                "patient",
                "coach",
                "talking_3"),
            new ZeroConceptBeat(
                "en-passant.resume",
                ZeroConceptBeatKind.Resume,
                "Back to the game, Uncle Rad. Keep an eye on those just-advanced pawns.",
                "warm",
                "reassure",
                "talking_1"),
        },
        new[]
        {
            new ZeroConceptCriterion(
                "two_square_advance",
                "The opposing pawn just advanced two squares from its starting square.",
                new[] { "two square", "two-square", "double step", "double-step", "from its start" },
                new[]
                {
                    "one square advance", "three square", "any pawn move",
                    "not two square", "does not move two", "doesn't move two",
                    "did not move two", "didn't move two", "more than two square",
                }),
            new ZeroConceptCriterion(
                "adjacent_passed_square",
                "The pawn is beside the capturing pawn and is taken on the passed-over square.",
                new[] { "beside", "next to", "passed over", "passed-over", "adjacent" },
                new[]
                {
                    "on the same square", "its occupied square", "any adjacent pawn",
                    "not beside", "not next to", "does not land beside",
                    "doesn't land beside",
                }),
            new ZeroConceptCriterion(
                "immediate_next_move",
                "The opportunity exists only on the immediate next move.",
                new[] { "immediate", "next move", "right away", "only once", "that turn" },
                new[]
                {
                    "whenever", "any time", "anytime", "later", "when I want",
                    "not immediately", "doesn't have to be immediate",
                    "does not have to be immediate", "not on my next move", "no rush",
                }),
            new ZeroConceptCriterion(
                "legal_capture",
                "The capture must still be legal, including king safety.",
                new[] { "legal", "king safety", "not in check", "check" },
                new[]
                {
                    "even if it exposes my king", "illegal is fine",
                    "even if it is illegal", "not legal", "doesn't have to be legal",
                    "does not have to be legal", "regardless of legality",
                },
                // The quiz asks when the capture exists and how long it lasts;
                // legality is taught in the correction but is not asked there, so
                // it supports the grade without blocking a complete answer.
                Required: false),
        },
        // The pre-capture position the debug surface loads: Black has just played
        // ...d5, so e5xd6 en passant is legal for White.
        FixtureFen: "rnbqkbnr/ppp1pppp/8/3pP3/8/8/PPPP1PPP/RNBQKBNR w KQkq d6 0 3",
        Exercises: new[]
        {
            new ZeroExerciseDefinition(
                "en-passant.exercise.move",
                ZeroExerciseKind.LegalMove,
                ZeroConceptEvidenceKind.Application,
                "Find the en passant capture in this position. Type the move in UCI, " +
                "for example e2e4.",
                "en-passant.exercise.confirm",
                "en-passant.exercise.correct",
                Fen: "rnbqkbnr/ppp1pppp/8/3pP3/8/8/PPPP1PPP/RNBQKBNR w KQkq d6 0 3",
                ExpectedMoveUci: "e5d6"),
            new ZeroExerciseDefinition(
                "en-passant.exercise.recognize",
                ZeroExerciseKind.SingleChoice,
                ZeroConceptEvidenceKind.Recognition,
                "Choose the correct statement about the en passant opportunity.",
                "en-passant.choice.confirm",
                "en-passant.choice.correct",
                Options: new[]
                {
                    new ZeroExerciseOption(
                        "a",
                        "Only immediately, on your next move.",
                        Correct: true),
                    new ZeroExerciseOption(
                        "b",
                        "Any time in the next three moves."),
                    new ZeroExerciseOption(
                        "c",
                        "Only after the opponent moves again."),
                }),
        },
        Category: ZeroConceptCategory.SpecialRule,
        Difficulty: ZeroConceptDifficulty.Introductory,
        ObservationTypes: new[] { ZeroConceptObservationKind.EnPassantPerformed },
        RelatedConceptIds: new[] { "tactic.hanging_piece" },
        AssistedConfirmationBeatId: EnPassantAssistedConfirmationBeatId,
        ResumeBeatId: "en-passant.resume");

    public static IReadOnlyList<ZeroConceptDefinition> All =>
        new ZeroConceptDefinition[] { EnPassant, Castling, HangingPiece, Fork };

    public static ZeroConceptDefinition? Get(string conceptId) =>
        All.FirstOrDefault(concept => string.Equals(
            concept.ConceptId,
            conceptId,
            StringComparison.Ordinal));

    /// <summary>
    /// Select the one authored beat that answers a grade. Assisted correct answers
    /// use their own confirmation line so practice is never described as recall.
    /// </summary>
    public static ZeroConceptBeat? SelectBeat(
        ZeroConceptDefinition concept,
        ZeroConceptGradeResult grade,
        bool assisted)
    {
        ArgumentNullException.ThrowIfNull(concept);
        if (grade == ZeroConceptGradeResult.Correct)
        {
            if (assisted && concept.AssistedConfirmationBeatId is { } assistedId &&
                concept.Beats.FirstOrDefault(beat =>
                    string.Equals(beat.BeatId, assistedId, StringComparison.Ordinal)) is { } assistedBeat)
            {
                return assistedBeat;
            }

            return concept.Beats.FirstOrDefault(beat =>
                beat.Kind == ZeroConceptBeatKind.Confirmation);
        }

        if (grade == ZeroConceptGradeResult.Ambiguous &&
            concept.Beats.FirstOrDefault(beat => beat.Kind == ZeroConceptBeatKind.Clarification && !beat.AnswerBearing) is { } neutral)
            return neutral;

        var kind = grade switch
        {
            ZeroConceptGradeResult.Incorrect => ZeroConceptBeatKind.Correction,
            ZeroConceptGradeResult.Partial or ZeroConceptGradeResult.Ambiguous =>
                ZeroConceptBeatKind.Clarification,
            _ => ZeroConceptBeatKind.Correction,
        };
        return concept.Beats.FirstOrDefault(beat => beat.Kind == kind);
    }

    /// <summary>
    /// Validate every production definition before it may trigger. Invalid data
    /// is rejected as a whole; a malformed concept can never be enabled by name.
    /// </summary>
    public static IReadOnlyList<string> Validate(
        IReadOnlyCollection<string>? registeredPoseIds = null,
        IReadOnlyCollection<string>? registeredEmotionTags = null,
        IReadOnlyCollection<string>? registeredIntentTags = null)
    {
        var errors = new List<string>();
        var ids = All.Select(concept => concept.ConceptId).ToHashSet(StringComparer.Ordinal);
        var beatIds = new HashSet<string>(StringComparer.Ordinal);
        var exerciseIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var concept in All)
        {
            var prefix = string.IsNullOrWhiteSpace(concept.ConceptId)
                ? "<missing-concept-id>"
                : concept.ConceptId;
            if (string.IsNullOrWhiteSpace(concept.ConceptId) ||
                !System.Text.RegularExpressions.Regex.IsMatch(
                    concept.ConceptId,
                    "^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$"))
            {
                errors.Add($"concept id '{concept.ConceptId}' must look like category.name");
            }

            if (ids.Count(id => string.Equals(id, concept.ConceptId, StringComparison.Ordinal)) > 1)
            {
                errors.Add($"concept id '{concept.ConceptId}' is duplicated");
            }

            if (concept.Revision < 1 || string.IsNullOrWhiteSpace(concept.RubricVersion) ||
                string.IsNullOrWhiteSpace(concept.Title) ||
                string.IsNullOrWhiteSpace(concept.RuleSummary) ||
                string.IsNullOrWhiteSpace(concept.Trigger))
            {
                errors.Add($"{prefix}: identity, revision, title, rule summary and trigger are required");
            }

            if (!Enum.IsDefined(concept.Category) || !Enum.IsDefined(concept.Difficulty))
            {
                errors.Add($"{prefix}: category or difficulty is unknown");
            }

            if (concept.ObservationTypes is not { Count: > 0 } ||
                concept.ObservationTypes.Any(kind => !Enum.IsDefined(kind)))
            {
                errors.Add($"{prefix}: at least one supported observation type is required");
            }

            var kinds = concept.Beats.Select(beat => beat.Kind).ToHashSet();
            foreach (var required in new[]
            {
                ZeroConceptBeatKind.Introduction,
                ZeroConceptBeatKind.Quiz,
                ZeroConceptBeatKind.Correction,
                ZeroConceptBeatKind.Confirmation,
                ZeroConceptBeatKind.Clarification,
                ZeroConceptBeatKind.Application,
                ZeroConceptBeatKind.Resume,
            })
            {
                if (!kinds.Contains(required))
                {
                    errors.Add($"{prefix}: missing {required} beat");
                }
            }

            if (concept.Beats.Count(beat => beat.Kind == ZeroConceptBeatKind.Correction) < 2 ||
                concept.Beats.Count(beat => beat.Kind == ZeroConceptBeatKind.Confirmation) < 3)
            {
                errors.Add(
                    $"{prefix}: needs correction + exercise correction and independent + assisted + exercise confirmations");
            }

            if (string.IsNullOrWhiteSpace(concept.AssistedConfirmationBeatId) ||
                concept.Beats.All(beat =>
                    !string.Equals(beat.BeatId, concept.AssistedConfirmationBeatId, StringComparison.Ordinal) ||
                    beat.Kind != ZeroConceptBeatKind.Confirmation))
            {
                errors.Add($"{prefix}: assisted confirmation beat is missing or not a confirmation");
            }

            if (string.IsNullOrWhiteSpace(concept.ResumeBeatId) ||
                concept.Beats.All(beat =>
                    !string.Equals(beat.BeatId, concept.ResumeBeatId, StringComparison.Ordinal) ||
                    beat.Kind != ZeroConceptBeatKind.Resume))
            {
                errors.Add($"{prefix}: resume beat is missing or not a resume");
            }

            foreach (var beat in concept.Beats)
            {
                if (string.IsNullOrWhiteSpace(beat.BeatId) || !beatIds.Add(beat.BeatId))
                {
                    errors.Add($"{prefix}: beat id '{beat.BeatId}' is missing or duplicated");
                }

                if (string.IsNullOrWhiteSpace(beat.Text))
                {
                    errors.Add($"{prefix}: beat '{beat.BeatId}' has no authored text");
                }

                if (string.IsNullOrWhiteSpace(beat.Emotion) ||
                    string.IsNullOrWhiteSpace(beat.Intent) ||
                    string.IsNullOrWhiteSpace(beat.PoseId))
                {
                    errors.Add($"{prefix}: beat '{beat.BeatId}' needs emotion, intent and pose");
                }

                if (registeredPoseIds is not null &&
                    beat.PoseId is { } pose &&
                    !registeredPoseIds.Contains(pose))
                {
                    errors.Add($"{prefix}: beat '{beat.BeatId}' names unregistered pose '{pose}'");
                }

                if (registeredEmotionTags is not null &&
                    !registeredEmotionTags.Contains(beat.Emotion))
                {
                    errors.Add(
                        $"{prefix}: beat '{beat.BeatId}' names unregistered emotion '{beat.Emotion}'");
                }

                if (registeredIntentTags is not null &&
                    !registeredIntentTags.Contains(beat.Intent))
                {
                    errors.Add(
                        $"{prefix}: beat '{beat.BeatId}' names unregistered intent '{beat.Intent}'");
                }
            }

            var criteriaIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var criterion in concept.Criteria)
            {
                if (string.IsNullOrWhiteSpace(criterion.CriterionId) ||
                    !criteriaIds.Add(criterion.CriterionId) ||
                    string.IsNullOrWhiteSpace(criterion.Description) ||
                    criterion.Aliases.Count == 0)
                {
                    errors.Add($"{prefix}: rubric criterion is missing, duplicated or has no aliases");
                }
            }

            foreach (var prerequisite in concept.Prerequisites ?? Array.Empty<string>())
            {
                if (!ids.Contains(prerequisite) ||
                    string.Equals(prerequisite, concept.ConceptId, StringComparison.Ordinal))
                {
                    errors.Add($"{prefix}: prerequisite '{prerequisite}' is not a registered other concept");
                }
            }

            if (HasPrerequisiteCycle(concept, new HashSet<string>(StringComparer.Ordinal)))
            {
                errors.Add($"{prefix}: prerequisite graph has a cycle");
            }

            foreach (var related in concept.RelatedConceptIds ?? Array.Empty<string>())
            {
                if (!ids.Contains(related) ||
                    string.Equals(related, concept.ConceptId, StringComparison.Ordinal))
                {
                    errors.Add($"{prefix}: related concept '{related}' is not a registered other concept");
                }
            }

            ValidateFixture(prefix, concept.FixtureFen, null, errors);
            foreach (var exercise in concept.Exercises ?? Array.Empty<ZeroExerciseDefinition>())
            {
                if (string.IsNullOrWhiteSpace(exercise.ExerciseId) ||
                    !exerciseIds.Add(exercise.ExerciseId))
                {
                    errors.Add($"{prefix}: exercise id '{exercise.ExerciseId}' is missing or duplicated");
                }

                if (!exercise.IsActive)
                {
                    errors.Add($"{prefix}: exercise '{exercise.ExerciseId}' is incomplete");
                    continue;
                }

                if (exercise.EvidenceKind == ZeroConceptEvidenceKind.VerbalRecall)
                {
                    errors.Add(
                        $"{prefix}: exercise '{exercise.ExerciseId}' must not claim verbal recall");
                }

                if (concept.Beats.All(beat =>
                    !string.Equals(beat.BeatId, exercise.SuccessBeatId, StringComparison.Ordinal)) ||
                    concept.Beats.All(beat =>
                        !string.Equals(beat.BeatId, exercise.CorrectionBeatId, StringComparison.Ordinal)))
                {
                    errors.Add($"{prefix}: exercise '{exercise.ExerciseId}' references unknown feedback beats");
                }

                ValidateFixture(prefix, exercise.Fen, exercise, errors);
                if (exercise.Kind == ZeroExerciseKind.SingleChoice)
                {
                    var options = exercise.Options ?? Array.Empty<ZeroExerciseOption>();
                    if (options.Select(option => option.OptionId)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count)
                    {
                        errors.Add($"{prefix}: exercise '{exercise.ExerciseId}' has duplicate options");
                    }

                    if (options.Count(option => option.Correct) != 1 ||
                        options.Any(option => string.IsNullOrWhiteSpace(option.Text)))
                    {
                        errors.Add($"{prefix}: exercise '{exercise.ExerciseId}' needs one correct authored option");
                    }
                }
            }
        }

        return errors;
    }

    private static void ValidateFixture(
        string prefix,
        string? fen,
        ZeroExerciseDefinition? exercise,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(fen)) return;
        try
        {
            var session = new GameSession(fen);
            if (exercise is { Kind: ZeroExerciseKind.LegalMove, ExpectedMoveUci: { } expected } &&
                !session.LegalUciMoves.Contains(expected, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"{prefix}: exercise '{exercise.ExerciseId}' expected move is not legal");
            }
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            errors.Add($"{prefix}: fixture is invalid: {error.Message}");
        }
    }

    private static bool HasPrerequisiteCycle(
        ZeroConceptDefinition concept,
        HashSet<string> visiting)
    {
        if (!visiting.Add(concept.ConceptId)) return true;
        foreach (var prerequisite in concept.Prerequisites ?? Array.Empty<string>())
        {
            var next = Get(prerequisite);
            if (next is not null && HasPrerequisiteCycle(next, visiting)) return true;
        }

        visiting.Remove(concept.ConceptId);
        return false;
    }
}

/// <summary>Deterministic result of applying the authored rubric to an answer.</summary>
public enum ZeroConceptGradeResult
{
    Correct,
    Partial,
    Incorrect,
    Ambiguous,
}

/// <summary>Auditable rubric result; never a model-authored mastery command.</summary>
public sealed record ZeroConceptGrade(
    string ConceptId,
    string RubricVersion,
    ZeroConceptGradeResult Result,
    IReadOnlyList<string> SatisfiedCriteria,
    IReadOnlyList<string> MissingCriteria,
    IReadOnlyList<string> Contradictions,
    string Explanation);

/// <summary>
/// Bounded lexical rubric. It is deliberately conservative: free-form semantic
/// equivalence can be extracted by an untrusted model, but this deterministic
/// grader owns the result and never awards credit from an unknown answer.
/// </summary>
public static class ZeroConceptGrader
{
    private static readonly Regex Uncertain = new(
        @"\b(?:i\s+(?:do\s+not|don't|dont)\s+(?:know|think|believe)|no\s+(?:idea|clue)|not\s+sure|unsure|uncertain|maybe|perhaps|guess(?:ing)?|whether|might\s+be|could\s+be|never|not\s+(?:necessarily|true|called|named)|isn't\s+true|is\s+false|(?:must not|mustn't|cannot|can't|can not|should not|shouldn't|does not|doesn't)\s+(?:actually\s+)?(?:capture|take|win))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Quoted = new(
        "[\\\"“”]|(?<![\\p{L}\\p{N}])'[^']+'(?![\\p{L}\\p{N}])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CastlingCheckPermission = new(
        @"\b(?:can|may|allowed to)\s+(?:still\s+)?(?:castle|start|begin|pass|cross|finish|end|land|move|go)\b[^.!?;]{0,60}\b(?:in|out of|through|into)\s+check\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex NegatedQuantity = new(
        @"\b(?:not|isn't|is not|no)\s+(?:only\s+)?(?:one|two|multiple|a single|the same)\s+(?:pieces?|targets?|threats?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ForkBothAnswers = new(
        @"\b(?:can|could)\s+(?:(?:always|easily|usually)\s+)?(?:answer|resolve|defend|save)\s+(?:them\s+)?both\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static ZeroConceptGrade Grade(
        ZeroConceptDefinition concept,
        string? answer)
    {
        ArgumentNullException.ThrowIfNull(concept);
        var text = Normalise(answer);
        if (text.Length == 0)
        {
            return new ZeroConceptGrade(
                concept.ConceptId,
                concept.RubricVersion,
                ZeroConceptGradeResult.Ambiguous,
                Array.Empty<string>(),
                concept.Criteria.Select(criterion => criterion.CriterionId).ToArray(),
                Array.Empty<string>(),
                "No answer was supplied.");
        }

        // A matching phrase in a question, quotation, guess, or denial of a
        // false rule does not establish what the player believes. Clarify;
        // do not count it as either a correct answer or a definite error.
        if (text.Contains('?') || Quoted.IsMatch(text) || Uncertain.IsMatch(text) ||
            NegatedQuantity.IsMatch(text) ||
            (concept.ConceptId == ZeroConceptCatalog.ForkId && ForkBothAnswers.IsMatch(text)))
            return new ZeroConceptGrade(concept.ConceptId, concept.RubricVersion,
                ZeroConceptGradeResult.Ambiguous, Array.Empty<string>(),
                concept.Criteria.Select(criterion => criterion.CriterionId).ToArray(),
                Array.Empty<string>(), "The answer's meaning is uncertain; ask for clarification.");

        var satisfied = new List<string>();
        var missing = new List<string>();
        var requiredMissing = new List<string>();
        var contradictions = new List<string>();
        foreach (var criterion in concept.Criteria)
        {
            var contradicted = criterion.Contradictions.Any(
                phrase => MatchesPhrase(text, phrase));
            if (contradicted)
            {
                contradictions.Add(criterion.CriterionId);
                continue;
            }

            if (criterion.Aliases.Any(
                phrase => MatchesPhrase(text, phrase)))
            {
                satisfied.Add(criterion.CriterionId);
            }
            else
            {
                missing.Add(criterion.CriterionId);
                if (criterion.Required)
                {
                    requiredMissing.Add(criterion.CriterionId);
                }
            }
        }

        if (contradictions.Count > 0)
        {
            return new ZeroConceptGrade(
                concept.ConceptId,
                concept.RubricVersion,
                ZeroConceptGradeResult.Incorrect,
                satisfied,
                missing,
                contradictions,
                "The answer contradicts an essential rubric criterion.");
        }

        if (concept.ConceptId == ZeroConceptCatalog.CastlingId && CastlingCheckPermission.IsMatch(text))
            return new ZeroConceptGrade(concept.ConceptId, concept.RubricVersion,
                ZeroConceptGradeResult.Ambiguous, Array.Empty<string>(),
                concept.Criteria.Select(criterion => criterion.CriterionId).ToArray(),
                Array.Empty<string>(), "The castling explanation needs clarification.");

        if (requiredMissing.Count == 0)
        {
            return new ZeroConceptGrade(
                concept.ConceptId,
                concept.RubricVersion,
                ZeroConceptGradeResult.Correct,
                satisfied,
                missing,
                contradictions,
                "All criteria the question asks for are present.");
        }

        return new ZeroConceptGrade(
            concept.ConceptId,
            concept.RubricVersion,
            satisfied.Count == 0 ? ZeroConceptGradeResult.Ambiguous : ZeroConceptGradeResult.Partial,
            satisfied,
            missing,
            contradictions,
            satisfied.Count == 0
                ? "No essential criterion was identified."
                : "Some essential criteria are present; a targeted follow-up is required.");
    }

    private static string Normalise(string? text) =>
        string.Join(
            ' ',
            (text ?? string.Empty)
                .Trim()
                .ToLowerInvariant().Replace('’', '\'')
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool MatchesPhrase(string text, string phrase)
    {
        var value = Normalise(phrase);
        if (value.Length == 0) return false;
        // The authored aliases intentionally use stems such as "two square"
        // and "immediate". Allow only common plural/adverb endings, never an
        // arbitrary substring ("fork" must not match "forklift").
        return Regex.IsMatch(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(value) +
            @"(?:s|ly)?(?![\p{L}\p{N}])", RegexOptions.CultureInvariant);
    }
}
