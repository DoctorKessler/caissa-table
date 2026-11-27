using Caissa.Core.Chess;

namespace Caissa.Core.Zero;

/// <summary>The two deterministic exercise shapes Phase 5.1 supports.</summary>
public enum ZeroExerciseKind
{
    SingleChoice,
    LegalMove,
}

/// <summary>Outcome of one structured exercise submission.</summary>
public enum ZeroExerciseOutcome
{
    Correct,
    Incorrect,
    Invalid,
    Skipped,
    Cancelled,
}

/// <summary>One authored choice. Exactly one option is correct.</summary>
public sealed record ZeroExerciseOption(
    string OptionId,
    string Text,
    bool Correct = false);

/// <summary>
/// A deterministic exercise attached to a concept. A move exercise names a
/// validated fixture and its expected referee-legal move; a single-choice
/// exercise names its authored options. Feedback is authored, never generated.
/// </summary>
public sealed record ZeroExerciseDefinition(
    string ExerciseId,
    ZeroExerciseKind Kind,
    ZeroConceptEvidenceKind EvidenceKind,
    string Prompt,
    string SuccessBeatId,
    string CorrectionBeatId,
    string? Fen = null,
    string? ExpectedMoveUci = null,
    IReadOnlyList<ZeroExerciseOption>? Options = null)
{
    public bool IsActive =>
        !string.IsNullOrWhiteSpace(ExerciseId) &&
        !string.IsNullOrWhiteSpace(Prompt) &&
        !string.IsNullOrWhiteSpace(SuccessBeatId) &&
        !string.IsNullOrWhiteSpace(CorrectionBeatId) &&
        Kind switch
        {
            ZeroExerciseKind.SingleChoice => Options is { Count: >= 2 },
            ZeroExerciseKind.LegalMove =>
                !string.IsNullOrWhiteSpace(Fen) &&
                !string.IsNullOrWhiteSpace(ExpectedMoveUci),
            _ => false,
        };
}

/// <summary>
/// One exercise submission with the same provenance required of a verbal answer.
/// The submission is data; the grader decides whether it is admissible.
/// </summary>
public sealed record ZeroExerciseSubmission(
    string ExerciseId,
    string ConceptId,
    int ConceptRevision,
    string PlayerProfileId,
    string SessionId,
    string LessonId,
    string QuestionId,
    string AttemptId,
    ZeroAnswerOrigin InputOrigin,
    string? OptionId = null,
    string? MoveUci = null,
    string SubmittedText = "",
    bool Assisted = false,
    IReadOnlyList<string>? AssistanceEventIds = null);

/// <summary>Auditable deterministic result of one exercise submission.</summary>
public sealed record ZeroExerciseEvaluation(
    ZeroExerciseOutcome Outcome,
    string ExerciseId,
    string ConceptId,
    int ConceptRevision,
    ZeroConceptEvidenceKind EvidenceKind,
    string FeedbackBeatId,
    string? NormalizedAnswer,
    string Explanation,
    IReadOnlyList<string> Evidence);

/// <summary>
/// Referee-backed exercise grader. It never touches the live match, ratings or
/// history: a move is applied to a throwaway session built from the exercise
/// fixture, and an invalid move is rejected before any attempt is recorded.
/// </summary>
public static class ZeroExerciseGrader
{
    public static IReadOnlyList<string> Validate(
        ZeroExerciseDefinition exercise,
        ZeroExerciseSubmission submission,
        string expectedProfileId)
    {
        ArgumentNullException.ThrowIfNull(exercise);
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedProfileId);
        var errors = new List<string>();
        if (!exercise.IsActive)
        {
            errors.Add("exercise definition is incomplete or inactive");
        }

        if (!string.Equals(exercise.ExerciseId, submission.ExerciseId, StringComparison.Ordinal))
        {
            errors.Add("submission names a different exercise");
        }

        if (string.IsNullOrWhiteSpace(submission.ConceptId) ||
            submission.ConceptRevision < 1)
        {
            errors.Add("submission is missing concept identity or revision");
        }

        if (!string.Equals(submission.PlayerProfileId, expectedProfileId, StringComparison.Ordinal))
        {
            errors.Add("submission profile does not match the active educational profile");
        }

        if (string.IsNullOrWhiteSpace(submission.SessionId) ||
            string.IsNullOrWhiteSpace(submission.LessonId) ||
            string.IsNullOrWhiteSpace(submission.QuestionId) ||
            string.IsNullOrWhiteSpace(submission.AttemptId))
        {
            errors.Add("submission is missing session, lesson, question or attempt identity");
        }

        if (!Enum.IsDefined(submission.InputOrigin) ||
            submission.InputOrigin == ZeroAnswerOrigin.Replay)
        {
            errors.Add("submission input origin is not a live player or test origin");
        }

        if (string.IsNullOrWhiteSpace(submission.SubmittedText) &&
            string.IsNullOrWhiteSpace(submission.OptionId) &&
            string.IsNullOrWhiteSpace(submission.MoveUci))
        {
            errors.Add("submission is empty");
        }

        return errors;
    }

    public static ZeroExerciseEvaluation Evaluate(
        ZeroExerciseDefinition exercise,
        ZeroExerciseSubmission submission,
        string expectedProfileId)
    {
        var errors = Validate(exercise, submission, expectedProfileId);
        if (errors.Count > 0)
        {
            return new ZeroExerciseEvaluation(
                ZeroExerciseOutcome.Invalid,
                exercise.ExerciseId,
                submission.ConceptId,
                submission.ConceptRevision,
                exercise.EvidenceKind,
                exercise.CorrectionBeatId,
                null,
                string.Join("; ", errors),
                errors);
        }

        return exercise.Kind switch
        {
            ZeroExerciseKind.SingleChoice => EvaluateChoice(exercise, submission),
            ZeroExerciseKind.LegalMove => EvaluateMove(exercise, submission),
            _ => Invalid(exercise, submission, "unsupported exercise kind"),
        };
    }

    private static ZeroExerciseEvaluation EvaluateChoice(
        ZeroExerciseDefinition exercise,
        ZeroExerciseSubmission submission)
    {
        var options = exercise.Options ?? Array.Empty<ZeroExerciseOption>();
        var selected = submission.OptionId?.Trim();
        if (string.IsNullOrWhiteSpace(selected) &&
            int.TryParse(submission.SubmittedText.Trim(), out var index) &&
            index >= 1 && index <= options.Count)
        {
            selected = options[index - 1].OptionId;
        }

        var option = options.FirstOrDefault(item =>
            string.Equals(item.OptionId, selected, StringComparison.OrdinalIgnoreCase));
        if (option is null)
        {
            return Invalid(exercise, submission, $"no authored option '{selected}'");
        }

        return new ZeroExerciseEvaluation(
            option.Correct ? ZeroExerciseOutcome.Correct : ZeroExerciseOutcome.Incorrect,
            exercise.ExerciseId,
            submission.ConceptId,
            submission.ConceptRevision,
            exercise.EvidenceKind,
            option.Correct ? exercise.SuccessBeatId : exercise.CorrectionBeatId,
            option.OptionId,
            option.Correct
                ? "The selected authored option is correct."
                : "The selected authored option is not the rule.",
            new[] { $"option:{option.OptionId}" });
    }

    private static ZeroExerciseEvaluation EvaluateMove(
        ZeroExerciseDefinition exercise,
        ZeroExerciseSubmission submission)
    {
        GameSession session;
        try
        {
            session = new GameSession(exercise.Fen!);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return Invalid(exercise, submission, $"fixture is not playable: {error.Message}");
        }

        var expected = NormaliseMove(exercise.ExpectedMoveUci);
        if (!session.LegalUciMoves.Contains(expected, StringComparer.OrdinalIgnoreCase))
        {
            return Invalid(exercise, submission, "expected move is not legal in the fixture");
        }

        var submitted = NormaliseMove(submission.MoveUci ?? submission.SubmittedText);
        if (submitted.Length < 4 ||
            !session.LegalUciMoves.Contains(submitted, StringComparer.OrdinalIgnoreCase))
        {
            return Invalid(
                exercise,
                submission,
                $"'{submitted}' is not a legal move in the exercise position");
        }

        // Apply only to a copy. The active match, its history and its ratings are
        // never part of an exercise.
        session.ApplyUci(submitted);
        var correct = string.Equals(submitted, expected, StringComparison.OrdinalIgnoreCase);
        return new ZeroExerciseEvaluation(
            correct ? ZeroExerciseOutcome.Correct : ZeroExerciseOutcome.Incorrect,
            exercise.ExerciseId,
            submission.ConceptId,
            submission.ConceptRevision,
            exercise.EvidenceKind,
            correct ? exercise.SuccessBeatId : exercise.CorrectionBeatId,
            submitted,
            correct
                ? "The submitted move is the authored en passant capture and is referee-legal."
                : "The submitted move is legal but is not the authored exercise answer.",
            new[] { $"legal-move:{submitted}", $"fixture:{exercise.Fen}" });
    }

    private static ZeroExerciseEvaluation Invalid(
        ZeroExerciseDefinition exercise,
        ZeroExerciseSubmission submission,
        string reason) =>
        new(
            ZeroExerciseOutcome.Invalid,
            exercise.ExerciseId,
            submission.ConceptId,
            submission.ConceptRevision,
            exercise.EvidenceKind,
            exercise.CorrectionBeatId,
            null,
            reason,
            new[] { "invalid-submission" });

    private static string NormaliseMove(string? move) =>
        new string((move ?? string.Empty)
            .Trim()
            .ToLowerInvariant()
            .Where(character => !char.IsWhiteSpace(character))
            .ToArray());
}
