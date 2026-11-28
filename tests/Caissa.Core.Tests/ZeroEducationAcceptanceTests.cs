using System.Text.Json;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Phase 5.1 closure contracts: structured application/recognition evidence,
/// answer provenance, lesson checkpoints and their resume validation.
/// </summary>
public sealed class ZeroEducationAcceptanceTests
{
    private const string Profile = "acceptance-profile";

    [Fact]
    public void En_passant_move_exercise_uses_the_referee_and_does_not_touch_the_match()
    {
        var concept = ZeroConceptCatalog.EnPassant;
        var exercise = concept.Exercises!.Single(item =>
            item.Kind == ZeroExerciseKind.LegalMove);
        var before = exercise.Fen;

        var correct = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, move: " e5d6 "),
            Profile);

        Assert.Equal(ZeroExerciseOutcome.Correct, correct.Outcome);
        Assert.Equal("e5d6", correct.NormalizedAnswer);
        Assert.Equal(exercise.SuccessBeatId, correct.FeedbackBeatId);
        Assert.Equal(before, exercise.Fen);

        var wrong = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, move: "a2a3"),
            Profile);
        Assert.Equal(ZeroExerciseOutcome.Incorrect, wrong.Outcome);
        Assert.Equal(exercise.CorrectionBeatId, wrong.FeedbackBeatId);

        var illegal = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, move: "e5d5"),
            Profile);
        Assert.Equal(ZeroExerciseOutcome.Invalid, illegal.Outcome);
        Assert.DoesNotContain("legal-move", string.Join(",", illegal.Evidence));
    }

    [Fact]
    public void Single_choice_exercise_accepts_an_authored_option_and_rejects_unknown_ones()
    {
        var concept = ZeroConceptCatalog.EnPassant;
        var exercise = concept.Exercises!.Single(item =>
            item.Kind == ZeroExerciseKind.SingleChoice);

        var byId = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, option: "a"),
            Profile);
        var byNumber = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, option: null, text: "1"),
            Profile);
        var wrong = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, option: "c"),
            Profile);
        var unknown = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, option: "z"),
            Profile);

        Assert.Equal(ZeroExerciseOutcome.Correct, byId.Outcome);
        Assert.Equal(ZeroExerciseOutcome.Correct, byNumber.Outcome);
        Assert.Equal(ZeroExerciseOutcome.Incorrect, wrong.Outcome);
        Assert.Equal(ZeroExerciseOutcome.Invalid, unknown.Outcome);
    }

    [Fact]
    public void Exercise_rejects_missing_or_foreign_provenance()
    {
        var exercise = ZeroConceptCatalog.EnPassant.Exercises!.First();
        var errors = ZeroExerciseGrader.Validate(
            exercise,
            Submission(exercise, move: "e5d6") with
            {
                PlayerProfileId = "someone-else",
                SessionId = string.Empty,
                AttemptId = string.Empty,
            },
            Profile);

        Assert.Contains(errors, error => error.Contains("profile"));
        Assert.Contains(errors, error => error.Contains("identity"));

        var replay = ZeroExerciseGrader.Evaluate(
            exercise,
            Submission(exercise, move: "e5d6") with
            {
                InputOrigin = ZeroAnswerOrigin.Replay,
            },
            Profile);
        Assert.Equal(ZeroExerciseOutcome.Invalid, replay.Outcome);
    }

    [Fact]
    public void Application_credit_cannot_become_independent_verbal_recall()
    {
        var path = TempPath("ledger");
        try
        {
            var concept = ZeroConceptCatalog.EnPassant;
            var ledger = new ZeroConceptLedger(path, Profile, FixedClock);
            ledger.EnsureConcept(concept);
            for (var game = 1; game <= 6; game++) ledger.RecordCompletedGame($"game-{game}");
            ledger.RecordIntroduction(concept.ConceptId, "game-3", "event-intro", 3);

            var record = ledger.RecordAttempt(
                concept,
                Attempt(
                    "attempt-application",
                    6,
                    ZeroConceptAttemptResult.Correct,
                    ZeroConceptEvidenceKind.Application,
                    "e5d6"));

            Assert.Equal(ZeroConceptRecallStatus.Introduced, record.RecallStatus);
            Assert.Null(record.LastQualifiedRecallAtUtc);

            var verbal = ledger.RecordAttempt(
                concept,
                Attempt(
                    "attempt-verbal",
                    6,
                    ZeroConceptAttemptResult.Correct,
                    ZeroConceptEvidenceKind.VerbalRecall,
                    "two squares, immediately"));
            Assert.Equal(ZeroConceptRecallStatus.RecallDemonstrated, verbal.RecallStatus);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Every_attempt_requires_profile_session_lesson_question_and_answer()
    {
        var path = TempPath("ledger-invalid");
        try
        {
            var concept = ZeroConceptCatalog.EnPassant;
            var ledger = new ZeroConceptLedger(path, Profile, FixedClock);
            ledger.EnsureConcept(concept);
            for (var game = 1; game <= 6; game++) ledger.RecordCompletedGame($"game-{game}");
            ledger.RecordIntroduction(concept.ConceptId, "game-3", "event-intro", 3);

            var error = Assert.Throws<ArgumentException>(() => ledger.RecordAttempt(
                concept,
                Attempt(
                    "attempt-missing-origin",
                    6,
                    ZeroConceptAttemptResult.Correct,
                    ZeroConceptEvidenceKind.VerbalRecall,
                    "answer") with
                {
                    SessionId = null,
                }));
            Assert.Contains("provenance", error.Message);

            var profileError = Assert.Throws<ArgumentException>(() => ledger.RecordAttempt(
                concept,
                Attempt(
                    "attempt-wrong-profile",
                    6,
                    ZeroConceptAttemptResult.Correct,
                    ZeroConceptEvidenceKind.VerbalRecall,
                    "answer") with
                {
                    PlayerProfileId = "other",
                }));
            Assert.Contains("profile", profileError.Message);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Clarification_limit_offers_a_bounded_exercise_that_can_be_completed_or_cancelled()
    {
        var concept = ZeroConceptCatalog.EnPassant;
        var exercise = concept.Exercises!.First();
        var state = ZeroLessonController.Start("lesson-exercise", concept);
        state = ZeroLessonController.IntroExposed(state);
        state = ZeroLessonController.IntroCompleted(state);
        state = ZeroLessonController.BeginQuiz(state, "q-1");
        state = ZeroLessonController.QuizExposed(state);
        state = ZeroLessonController.Answer(
            state, ZeroConceptGradeResult.Partial, false, true, "a-1");
        state = ZeroLessonController.ContinueClarification(state);
        state = ZeroLessonController.Answer(
            state, ZeroConceptGradeResult.Ambiguous, false, true, "a-2");
        state = ZeroLessonController.ContinueClarification(state);
        Assert.Equal(ZeroLessonNode.Deferred, state.Node);
        Assert.Equal("clarification-limit", state.DeferredReason);

        var offered = ZeroLessonController.ExerciseExposed(
            ZeroLessonController.OfferExercise(state, exercise.ExerciseId));
        Assert.Equal(ZeroLessonNode.ExerciseAwaiting, offered.Node);
        var completed = ZeroLessonController.ExerciseAnswered(
            offered, correct: true, attemptId: "exercise-1");
        Assert.Equal(ZeroLessonNode.Complete, completed.Node);
        Assert.False(completed.IndependentCredit);

        var cancelled = ZeroLessonController.CancelExercise(offered, "skipped");
        Assert.Equal(ZeroLessonNode.Deferred, cancelled.Node);
        Assert.Equal("skipped", cancelled.DeferredReason);
        Assert.False(cancelled.IndependentCredit);
    }

    [Fact]
    public void Checkpoint_round_trip_is_versioned_and_validates_question_identity()
    {
        var path = TempPath("checkpoint");
        try
        {
            var concept = ZeroConceptCatalog.EnPassant;
            var quiz = concept.Beats.Single(beat => beat.BeatId == "en-passant.quiz");
            var checkpoint = Checkpoint(concept, quiz);
            var store = new ZeroLessonCheckpointStore(path);
            store.Save(checkpoint);

            var loaded = store.Load();
            Assert.NotNull(loaded);
            Assert.Equal(ZeroLessonNode.AwaitAnswer, loaded!.Node);
            Assert.Equal(checkpoint.QuestionHash, loaded.QuestionHash);

            var plan = ZeroLessonResumePlanner.Plan(
                loaded,
                concept,
                Profile,
                concept.FixtureFen,
                pendingAttemptCommitted: false);
            Assert.Equal(ZeroLessonResumeKind.ReplayQuiz, plan.Kind);
            Assert.Equal("question-unanswered", plan.Reason);

            var committed = ZeroLessonResumePlanner.Plan(
                loaded with
                {
                    PendingAttemptId = "attempt-1",
                    PendingFeedbackBeatId = "en-passant.confirm",
                },
                concept,
                Profile,
                concept.FixtureFen,
                pendingAttemptCommitted: true);
            Assert.Equal(ZeroLessonResumeKind.ReplayFeedback, committed.Kind);

            store.Clear();
            Assert.False(store.Exists);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Checkpoint_resume_rejects_foreign_profile_changed_revision_and_position()
    {
        var concept = ZeroConceptCatalog.EnPassant;
        var quiz = concept.Beats.Single(beat => beat.BeatId == "en-passant.quiz");
        var checkpoint = Checkpoint(concept, quiz);

        Assert.Equal(
            "profile-mismatch",
            ZeroLessonResumePlanner.Plan(
                checkpoint, concept, "other-profile", concept.FixtureFen, false).Reason);
        Assert.Equal(
            "catalog-revision-changed",
            ZeroLessonResumePlanner.Plan(
                checkpoint,
                concept with { Revision = concept.Revision + 1 },
                Profile,
                concept.FixtureFen,
                false).Reason);
        Assert.Equal(
            "question-identity-changed",
            ZeroLessonResumePlanner.Plan(
                checkpoint with { QuestionHash = "not-the-hash" },
                concept,
                Profile,
                concept.FixtureFen,
                false).Reason);

        var intro = checkpoint with
        {
            Node = ZeroLessonNode.IntroExposed,
            PositionFen = concept.FixtureFen,
        };
        Assert.Equal(
            "position-changed",
            ZeroLessonResumePlanner.Plan(
                intro, concept, Profile, "start-position", false).Reason);
        Assert.Equal(
            ZeroLessonResumeKind.ReplayIntroduction,
            ZeroLessonResumePlanner.Plan(
                intro, concept, Profile, concept.FixtureFen, false).Kind);
    }

    [Fact]
    public void Checkpoint_rejects_a_malformed_or_foreign_schema()
    {
        var path = TempPath("checkpoint-bad");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(
                path,
                JsonSerializer.Serialize(new
                {
                    schema = "caissa/other/v9",
                    schema_version = 9,
                    player_profile_id = Profile,
                    concept_id = ZeroConceptCatalog.EnPassantId,
                    concept_revision = 1,
                    lesson_id = "lesson-1",
                    session_id = "session-1",
                    node = "await_answer",
                }));
            var store = new ZeroLessonCheckpointStore(path);
            Assert.Throws<InvalidDataException>(() => store.Load());
        }
        finally
        {
            Cleanup(path);
        }
    }

    private static ZeroExerciseSubmission Submission(
        ZeroExerciseDefinition exercise,
        string? option = null,
        string? move = null,
        string text = "") =>
        new(
            exercise.ExerciseId,
            ZeroConceptCatalog.EnPassantId,
            ZeroConceptCatalog.EnPassant.Revision,
            Profile,
            "session-1",
            "lesson-1",
            exercise.ExerciseId,
            $"attempt-{Guid.NewGuid():N}",
            ZeroAnswerOrigin.ProductionPlayer,
            OptionId: option,
            MoveUci: move,
            SubmittedText: text);

    private static ZeroConceptAttempt Attempt(
        string id,
        int gameNumber,
        ZeroConceptAttemptResult result,
        ZeroConceptEvidenceKind kind,
        string answer) =>
        new(
            id,
            ZeroConceptCatalog.EnPassantId,
            ZeroConceptCatalog.EnPassant.Revision,
            ZeroConceptCatalog.EnPassant.RubricVersion,
            $"game-{gameNumber}",
            gameNumber,
            "question-1",
            result,
            kind == ZeroConceptEvidenceKind.VerbalRecall
                ? ZeroConceptEvidenceMode.Deterministic
                : ZeroConceptEvidenceMode.StructuredExercise,
            Assisted: false,
            PlayerProfileId: Profile,
            SessionId: "session-1",
            LessonId: "lesson-1",
            InputOrigin: ZeroAnswerOrigin.ProductionPlayer,
            EvidenceKind: kind,
            SubmittedAnswer: answer,
            LessonTransition: "Complete",
            IndependentRecallEligible: kind == ZeroConceptEvidenceKind.VerbalRecall);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Exercise_feedback_resumes_only_for_the_committed_authored_attempt(bool correct)
    {
        var concept = ZeroConceptCatalog.EnPassant;
        var quiz = concept.Beats.First(beat => beat.Kind == ZeroConceptBeatKind.Quiz);
        var exercise = concept.Exercises!.First();
        var checkpoint = Checkpoint(concept, quiz) with
        {
            Node = correct ? ZeroLessonNode.Complete : ZeroLessonNode.Deferred,
            ActiveExerciseId = exercise.ExerciseId,
            PendingAttemptId = "committed-attempt",
            PendingFeedbackBeatId = correct ? exercise.SuccessBeatId : exercise.CorrectionBeatId,
        };

        Assert.Equal(ZeroLessonResumeKind.ReplayFeedback,
            ZeroLessonResumePlanner.Plan(checkpoint, concept, Profile, null, true).Kind);
        Assert.Equal(ZeroLessonResumeKind.Abandon,
            ZeroLessonResumePlanner.Plan(checkpoint, concept, Profile, null, false).Kind);
        Assert.Equal(ZeroLessonResumeKind.Abandon,
            ZeroLessonResumePlanner.Plan(checkpoint with
            {
                PendingFeedbackBeatId = correct ? exercise.CorrectionBeatId : exercise.SuccessBeatId,
            }, concept, Profile, null, true).Kind);
    }

    private static ZeroLessonCheckpointState Checkpoint(
        ZeroConceptDefinition concept,
        ZeroConceptBeat quiz) =>
        new(
            ZeroLessonCheckpointState.SchemaId,
            ZeroLessonCheckpointState.Version,
            Profile,
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            "lesson-1",
            "session-1",
            "quiz:game-1:0:2",
            quiz.BeatId,
            ZeroLessonCheckpointState.ComputeQuestionHash(concept, quiz.BeatId, quiz.Text),
            ZeroLessonNode.AwaitAnswer,
            0,
            0,
            Array.Empty<string>(),
            RecallContaminated: false,
            Assisted: false,
            AssistanceEventIds: Array.Empty<string>(),
            PendingAttemptId: null,
            PendingFeedbackBeatId: null,
            ActiveExerciseId: null,
            PositionFen: concept.FixtureFen,
            GameNumber: 3,
            SuspensionReason: null,
            CompletedBeatIds: Array.Empty<string>(),
            UpdatedAtUtc: "2026-01-01T00:00:00+00:00");

    private static readonly Func<DateTimeOffset> FixedClock =
        () => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static string TempPath(string label) =>
        Path.Combine(
            Path.GetTempPath(),
            "caissa-education-tests",
            $"{label}-{Guid.NewGuid():N}.json");

    private static void Cleanup(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
