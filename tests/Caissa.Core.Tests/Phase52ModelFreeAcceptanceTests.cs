using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Model-free acceptance for the four production concepts. These are the same
/// controller, flow, checkpoint and exercise classes used by the scene; no LLM,
/// voice provider or Godot node participates.
/// </summary>
public sealed class Phase52ModelFreeAcceptanceTests
{
    private const string Profile = "model-free-acceptance";
    private static readonly DateTimeOffset Now =
        new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Concepts =>
        ZeroConceptCatalog.All.Select(concept => new object[] { concept.ConceptId });

    [Theory]
    [MemberData(nameof(Concepts))]
    public void Introduction_quiz_correction_confirmation_and_exercise_are_model_free(
        string conceptId)
    {
        var concept = ZeroConceptCatalog.Get(conceptId)!;
        var state = ZeroLessonController.Start("lesson-acceptance", concept);
        Assert.Equal(ZeroLessonNode.IntroOffered, state.Node);
        state = ZeroLessonController.IntroExposed(state);
        Assert.Equal(ZeroLessonNode.IntroExposed, state.Node);
        state = ZeroLessonController.IntroCompleted(state);
        Assert.Equal(ZeroLessonNode.Complete, state.Node);

        state = ZeroLessonController.BeginQuiz(state, $"{concept.ConceptId}.quiz");
        state = ZeroLessonController.QuizExposed(state);
        Assert.Equal(ZeroLessonNode.AwaitAnswer, state.Node);

        var correct = Grade(concept, ZeroConceptGradeResult.Correct);
        var confirmed = ZeroLessonFlow.ApplyAnswer(
            state,
            concept,
            correct,
            assisted: false,
            reviewEligible: true,
            attemptId: "correct-1");
        Assert.Equal(ZeroLessonNode.Complete, confirmed.State.Node);
        Assert.True(confirmed.AwardedIndependentCredit);
        Assert.Equal(ZeroConceptBeatKind.Confirmation, confirmed.Beat!.Kind);

        var incorrect = ZeroLessonFlow.ApplyAnswer(
            state,
            concept,
            Grade(concept, ZeroConceptGradeResult.Incorrect),
            assisted: false,
            reviewEligible: true,
            attemptId: "incorrect-1");
        Assert.Equal(ZeroLessonNode.ReinforcementScheduled, incorrect.State.Node);
        Assert.Equal(ZeroConceptBeatKind.Correction, incorrect.Beat!.Kind);

        var clarified = ZeroLessonFlow.ApplyAnswer(
            state,
            concept,
            Grade(concept, ZeroConceptGradeResult.Partial),
            assisted: false,
            reviewEligible: true,
            attemptId: "partial-1");
        Assert.Equal(ZeroLessonNode.AwaitAnswer, clarified.State.Node);
        clarified = ZeroLessonFlow.ApplyAnswer(
            clarified.State,
            concept,
            Grade(concept, ZeroConceptGradeResult.Partial),
            assisted: false,
            reviewEligible: true,
            attemptId: "partial-2");
        Assert.Equal(ZeroLessonNode.Deferred, clarified.State.Node);

        var exercise = concept.Exercises!.First(item => item.IsActive);
        var offered = ZeroLessonController.ExerciseExposed(
            ZeroLessonController.OfferExercise(clarified.State, exercise.ExerciseId));
        Assert.Equal(ZeroLessonNode.ExerciseAwaiting, offered.Node);
        var evaluated = ZeroExerciseGrader.Evaluate(
            exercise,
            ExerciseSubmission(concept, exercise),
            Profile);
        Assert.Equal(ZeroExerciseOutcome.Correct, evaluated.Outcome);
        var completed = ZeroLessonController.ExerciseAnswered(
            offered,
            correct: true,
            attemptId: "exercise-1");
        Assert.Equal(ZeroLessonNode.Complete, completed.Node);
        Assert.False(completed.IndependentCredit);
    }

    [Theory]
    [MemberData(nameof(Concepts))]
    public void Restart_revalidates_the_supported_lesson_flow_without_a_model(
        string conceptId)
    {
        var concept = ZeroConceptCatalog.Get(conceptId)!;
        var quiz = concept.Beats.Single(beat => beat.Kind == ZeroConceptBeatKind.Quiz);
        var state = ZeroLessonController.Start("lesson-restart", concept);
        state = ZeroLessonController.IntroExposed(state);
        state = ZeroLessonController.IntroCompleted(state);
        state = ZeroLessonController.BeginQuiz(state, quiz.BeatId);
        state = ZeroLessonController.QuizExposed(state);
        state = ZeroLessonController.Suspend(state, "application-restart");
        var resumed = ZeroLessonController.Resume(state, revalidated: true);
        Assert.Equal(ZeroLessonNode.AwaitAnswer, resumed.Node);
        Assert.Equal(quiz.BeatId, resumed.PendingQuestionId);

        var checkpoint = Checkpoint(concept, quiz);
        var plan = ZeroLessonResumePlanner.Plan(
            checkpoint,
            concept,
            Profile,
            concept.FixtureFen,
            pendingAttemptCommitted: false);
        Assert.Equal(ZeroLessonResumeKind.ReplayQuiz, plan.Kind);
        Assert.Equal("question-unanswered", plan.Reason);
    }

    [Fact]
    public void Answer_exposure_survives_checkpoint_reload_and_nonexposure_does_not()
    {
        var concept = ZeroConceptCatalog.EnPassant;
        var quiz = concept.Beats.Single(beat => beat.Kind == ZeroConceptBeatKind.Quiz);
        var path = Path.Combine(Path.GetTempPath(), $"zero-recall-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ZeroLessonCheckpointStore(path);
            var checkpoint = Checkpoint(concept, quiz);
            store.Save(checkpoint);
            Assert.False(store.Load()!.RecallContaminated);
            store.Save(checkpoint with { RecallContaminated = true });
            var restored = store.Load()!;
            Assert.True(restored.RecallContaminated);
            Assert.Equal(ZeroLessonResumeKind.ReplayQuiz,
                ZeroLessonResumePlanner.Plan(restored, concept, Profile, concept.FixtureFen, false).Kind);
            var state = ZeroLessonController.Start("lesson", concept);
            state = ZeroLessonController.IntroCompleted(ZeroLessonController.IntroExposed(state));
            state = ZeroLessonController.QuizExposed(ZeroLessonController.BeginQuiz(state, quiz.BeatId));
            state = state with { RecallContaminated = restored.RecallContaminated };
            var result = ZeroLessonFlow.ApplyAnswer(state, concept, Grade(concept, ZeroConceptGradeResult.Correct),
                false, true, "after-restart");
            Assert.False(result.AwardedIndependentCredit);
            Assert.False(result.IndependentAssessmentEligible);
            Assert.Equal(concept.AssistedConfirmationBeatId, result.Beat?.BeatId);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static ZeroLessonCheckpointState Checkpoint(
        ZeroConceptDefinition concept,
        ZeroConceptBeat quiz) =>
        new(
            Schema: ZeroLessonCheckpointState.SchemaId,
            SchemaVersion: ZeroLessonCheckpointState.Version,
            PlayerProfileId: Profile,
            ConceptId: concept.ConceptId,
            ConceptRevision: concept.Revision,
            RubricVersion: concept.RubricVersion,
            LessonId: "lesson-acceptance",
            SessionId: "session-acceptance",
            QuestionId: quiz.BeatId,
            QuizBeatId: quiz.BeatId,
            QuestionHash: ZeroLessonCheckpointState.ComputeQuestionHash(
                concept, quiz.BeatId, quiz.Text),
            Node: ZeroLessonNode.AwaitAnswer,
            ClarificationAttempts: 0,
            BranchDepth: 0,
            ReturnStack: Array.Empty<string>(),
            RecallContaminated: false,
            Assisted: false,
            AssistanceEventIds: null,
            PendingAttemptId: null,
            PendingFeedbackBeatId: null,
            ActiveExerciseId: null,
            PositionFen: concept.FixtureFen,
            GameNumber: 1,
            SuspensionReason: null,
            CompletedBeatIds: Array.Empty<string>(),
            UpdatedAtUtc: Now.ToString("O"));

    private static ZeroConceptGrade Grade(
        ZeroConceptDefinition concept,
        ZeroConceptGradeResult result) =>
        new(
            concept.ConceptId,
            concept.RubricVersion,
            result,
            Array.Empty<string>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "model-free acceptance grade");

    private static ZeroExerciseSubmission ExerciseSubmission(
        ZeroConceptDefinition concept,
        ZeroExerciseDefinition exercise) =>
        new(
            exercise.ExerciseId,
            concept.ConceptId,
            concept.Revision,
            Profile,
            "session-acceptance",
            "lesson-acceptance",
            exercise.ExerciseId,
            "exercise-attempt-1",
            ZeroAnswerOrigin.AutomatedAcceptance,
            OptionId: exercise.Kind == ZeroExerciseKind.SingleChoice
                ? exercise.Options!.Single(option => option.Correct).OptionId
                : null,
            MoveUci: exercise.Kind == ZeroExerciseKind.LegalMove
                ? exercise.ExpectedMoveUci
                : null,
            SubmittedText: "model-free acceptance");
}
