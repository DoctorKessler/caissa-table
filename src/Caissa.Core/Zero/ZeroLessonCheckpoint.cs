using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.IO;

namespace Caissa.Core.Zero;

/// <summary>
/// Versioned, minimum authoritative state for an unfinished educational
/// interaction. It references authored beats and committed ledger attempts by
/// id; it never stores audio position or a second copy of mastery.
/// </summary>
public sealed record ZeroLessonCheckpointState(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("player_profile_id")] string PlayerProfileId,
    [property: JsonPropertyName("concept_id")] string ConceptId,
    [property: JsonPropertyName("concept_revision")] int ConceptRevision,
    [property: JsonPropertyName("rubric_version")] string RubricVersion,
    [property: JsonPropertyName("lesson_id")] string LessonId,
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("question_id")] string? QuestionId,
    [property: JsonPropertyName("quiz_beat_id")] string? QuizBeatId,
    [property: JsonPropertyName("question_hash")] string? QuestionHash,
    [property: JsonPropertyName("node")] ZeroLessonNode Node,
    [property: JsonPropertyName("clarification_attempts")] int ClarificationAttempts,
    [property: JsonPropertyName("branch_depth")] int BranchDepth,
    [property: JsonPropertyName("return_stack")] IReadOnlyList<string>? ReturnStack,
    [property: JsonPropertyName("recall_contaminated")] bool RecallContaminated,
    [property: JsonPropertyName("assisted")] bool Assisted,
    [property: JsonPropertyName("assistance_event_ids")]
    IReadOnlyList<string>? AssistanceEventIds,
    [property: JsonPropertyName("pending_attempt_id")] string? PendingAttemptId,
    [property: JsonPropertyName("pending_feedback_beat_id")] string? PendingFeedbackBeatId,
    [property: JsonPropertyName("active_exercise_id")] string? ActiveExerciseId,
    [property: JsonPropertyName("position_fen")] string? PositionFen,
    [property: JsonPropertyName("game_number")] int? GameNumber,
    [property: JsonPropertyName("suspension_reason")] string? SuspensionReason,
    [property: JsonPropertyName("completed_beat_ids")]
    IReadOnlyList<string>? CompletedBeatIds,
    [property: JsonPropertyName("updated_at_utc")] string? UpdatedAtUtc)
{
    public const string SchemaId = "caissa/zero-lesson-checkpoint/v1";
    public const int Version = 1;

    /// <summary>
    /// Identity of the authored question. A resume that computes a different
    /// hash must not present the old question as if it were still current.
    /// </summary>
    public static string ComputeQuestionHash(
        ZeroConceptDefinition concept,
        string? beatId,
        string? questionText)
    {
        ArgumentNullException.ThrowIfNull(concept);
        var payload = $"{concept.ConceptId}|{concept.Revision}|{beatId ?? string.Empty}|" +
            (questionText ?? string.Empty);
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(payload)))[..32].ToLowerInvariant();
    }
}

/// <summary>Atomic single-file checkpoint store. The ledger remains the fact owner.</summary>
public sealed class ZeroLessonCheckpointStore
{
    private readonly string _path;

    public ZeroLessonCheckpointStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    public string FilePath => _path;
    public bool Exists => File.Exists(_path);

    /// <summary>Load and validate the checkpoint, or null when none exists.</summary>
    /// <exception cref="InvalidDataException">The checkpoint is malformed or from another schema.</exception>
    public ZeroLessonCheckpointState? Load()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        var state = ZeroJson.Deserialize<ZeroLessonCheckpointState>(File.ReadAllText(_path));
        if (!string.Equals(state.Schema, ZeroLessonCheckpointState.SchemaId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"lesson checkpoint schema '{state.Schema}' is not " +
                $"'{ZeroLessonCheckpointState.SchemaId}'");
        }

        if (state.SchemaVersion != ZeroLessonCheckpointState.Version)
        {
            throw new InvalidDataException(
                $"lesson checkpoint version {state.SchemaVersion} is not " +
                $"{ZeroLessonCheckpointState.Version}");
        }

        if (string.IsNullOrWhiteSpace(state.PlayerProfileId) ||
            string.IsNullOrWhiteSpace(state.ConceptId) ||
            string.IsNullOrWhiteSpace(state.LessonId) ||
            string.IsNullOrWhiteSpace(state.SessionId) ||
            state.ConceptRevision < 1)
        {
            throw new InvalidDataException("lesson checkpoint is missing identity");
        }

        return state;
    }

    /// <summary>Write through a temporary file, then replace the checkpoint atomically.</summary>
    public void Save(ZeroLessonCheckpointState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, ZeroJson.Serialize(state));
        File.Move(temporary, _path, overwrite: true);
    }

    public void Clear()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}

/// <summary>What a validated checkpoint permits after a restart.</summary>
public enum ZeroLessonResumeKind
{
    Abandon,
    ReplayIntroduction,
    ReplayQuiz,
    ReplayFeedback,
    ReplayExercise,
    ResumeSuspended,
}

/// <summary>One safe post-restart plan. Never resumes audio at a timestamp.</summary>
public sealed record ZeroLessonResumePlan(
    ZeroLessonResumeKind Kind,
    ZeroLessonCheckpointState Checkpoint,
    string Reason);

/// <summary>
/// Pure checkpoint validation. It checks profile, catalog revision, authored
/// question identity, position dependency and committed attempts before the UI
/// is allowed to resume anything.
/// </summary>
public static class ZeroLessonResumePlanner
{
    public static ZeroLessonResumePlan Plan(
        ZeroLessonCheckpointState checkpoint,
        ZeroConceptDefinition? concept,
        string expectedProfileId,
        string? currentFen,
        bool pendingAttemptCommitted)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedProfileId);
        if (!string.Equals(checkpoint.PlayerProfileId, expectedProfileId, StringComparison.Ordinal))
        {
            return Abandon(checkpoint, "profile-mismatch");
        }

        if (concept is null ||
            !string.Equals(concept.ConceptId, checkpoint.ConceptId, StringComparison.Ordinal))
        {
            return Abandon(checkpoint, "concept-missing");
        }

        if (concept.Revision != checkpoint.ConceptRevision ||
            !string.Equals(concept.RubricVersion, checkpoint.RubricVersion, StringComparison.Ordinal))
        {
            return Abandon(checkpoint, "catalog-revision-changed");
        }

        if (checkpoint.QuizBeatId is { } beatId &&
            checkpoint.QuestionHash is { } hash)
        {
            var beat = concept.Beats.FirstOrDefault(item =>
                string.Equals(item.BeatId, beatId, StringComparison.Ordinal));
            if (beat is null ||
                !string.Equals(
                    ZeroLessonCheckpointState.ComputeQuestionHash(concept, beat.BeatId, beat.Text),
                    hash,
                    StringComparison.Ordinal))
            {
                return Abandon(checkpoint, "question-identity-changed");
            }
        }

        var positionDependent = checkpoint.Node is
            ZeroLessonNode.IntroOffered or ZeroLessonNode.IntroExposed;
        if (positionDependent &&
            (string.IsNullOrWhiteSpace(checkpoint.PositionFen) ||
                string.IsNullOrWhiteSpace(currentFen) ||
                !string.Equals(
                    checkpoint.PositionFen, currentFen, StringComparison.Ordinal)))
        {
            return Abandon(checkpoint, "position-changed");
        }

        if (positionDependent)
        {
            return new ZeroLessonResumePlan(
                ZeroLessonResumeKind.ReplayIntroduction,
                checkpoint,
                "introduction-not-completed");
        }

        return checkpoint.Node switch
        {
            ZeroLessonNode.Complete or ZeroLessonNode.Deferred
                when checkpoint.ActiveExerciseId is not null &&
                    checkpoint.PendingFeedbackBeatId is not null =>
                PlanExerciseFeedback(checkpoint, concept, pendingAttemptCommitted),
            ZeroLessonNode.QuizOffered => Replay(checkpoint, ZeroLessonResumeKind.ReplayQuiz, "quiz-not-exposed"),
            ZeroLessonNode.AwaitAnswer when pendingAttemptCommitted &&
                checkpoint.PendingFeedbackBeatId is not null =>
                Replay(checkpoint, ZeroLessonResumeKind.ReplayFeedback, "attempt-committed-before-feedback"),
            ZeroLessonNode.AwaitAnswer =>
                Replay(checkpoint, ZeroLessonResumeKind.ReplayQuiz, "question-unanswered"),
            ZeroLessonNode.Correction or ZeroLessonNode.Confirmation =>
                checkpoint.PendingFeedbackBeatId is null
                    ? Abandon(checkpoint, "feedback-beat-missing")
                    : Replay(checkpoint, ZeroLessonResumeKind.ReplayFeedback, "feedback-interrupted"),
            ZeroLessonNode.Partial or ZeroLessonNode.Ambiguous =>
                checkpoint.PendingFeedbackBeatId is null
                    ? Abandon(checkpoint, "clarification-beat-missing")
                    : Replay(
                        checkpoint,
                        ZeroLessonResumeKind.ReplayFeedback,
                        checkpoint.ClarificationAttempts >= ZeroLessonController.MaxClarifications
                            ? "clarification-limit-interrupted"
                            : "clarification-interrupted"),
            ZeroLessonNode.ExerciseOffered or ZeroLessonNode.ExerciseAwaiting =>
                checkpoint.ActiveExerciseId is null
                    ? Abandon(checkpoint, "exercise-identity-missing")
                    : Replay(checkpoint, ZeroLessonResumeKind.ReplayExercise, "exercise-interrupted"),
            ZeroLessonNode.Suspended =>
                checkpoint.SuspensionReason is null
                    ? Abandon(checkpoint, "suspension-reason-missing")
                    : new ZeroLessonResumePlan(
                        ZeroLessonResumeKind.ResumeSuspended,
                        checkpoint,
                        checkpoint.SuspensionReason),
            _ => Abandon(checkpoint, $"terminal-or-unsupported-node:{checkpoint.Node}"),
        };
    }

    private static ZeroLessonResumePlan PlanExerciseFeedback(
        ZeroLessonCheckpointState checkpoint,
        ZeroConceptDefinition concept,
        bool pendingAttemptCommitted)
    {
        if (!pendingAttemptCommitted || string.IsNullOrWhiteSpace(checkpoint.PendingAttemptId))
        {
            return Abandon(checkpoint, "exercise-attempt-not-committed");
        }

        var exercise = concept.Exercises?.FirstOrDefault(item =>
            item.IsActive && item.ExerciseId == checkpoint.ActiveExerciseId);
        var expectedBeat = checkpoint.Node == ZeroLessonNode.Complete
            ? exercise?.SuccessBeatId
            : exercise?.CorrectionBeatId;
        return expectedBeat is not null && expectedBeat == checkpoint.PendingFeedbackBeatId
            ? Replay(checkpoint, ZeroLessonResumeKind.ReplayFeedback, "exercise-feedback-interrupted")
            : Abandon(checkpoint, "exercise-feedback-identity-changed");
    }

    private static ZeroLessonResumePlan Replay(
        ZeroLessonCheckpointState checkpoint,
        ZeroLessonResumeKind kind,
        string reason) =>
        new(kind, checkpoint, reason);

    private static ZeroLessonResumePlan Abandon(
        ZeroLessonCheckpointState checkpoint,
        string reason) =>
        new(ZeroLessonResumeKind.Abandon, checkpoint, reason);
}
