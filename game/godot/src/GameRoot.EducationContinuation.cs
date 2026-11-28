using System;
using System.Linq;
using System.Threading.Tasks;
using Caissa.Core.Chess;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

/// <summary>
/// Phase 5.1 closure integration: versioned lesson checkpoints, structured
/// exercises and an attributable debug acceptance driver. Every path here uses
/// the existing lesson controller, authored catalog, assistance journal and
/// concept ledger; there is no second lesson or mastery owner.
/// </summary>
public partial class GameRoot
{
    private ZeroLessonCheckpointStore? _lessonCheckpointStore;
    private ZeroLessonCheckpointState? _pendingLessonCheckpoint;
    private bool _checkpointRestoreAttempted;
    private int _checkpointRestoreFailures;
    private ZeroAnswerOrigin _answerOriginOverride = ZeroAnswerOrigin.ProductionPlayer;
    private string _autopilotMode = string.Empty;
    private int _autopilotStep;
    private ulong _autopilotNextAt;
    private int _conceptAutopilotWaits;
    private bool _autopilotHeld;

    private string LessonCheckpointPath()
    {
        var directory = EducationDebugAvailable && _educationDebugProfileActive
            ? EducationDebugDirectory
            : OS.HasFeature("editor")
                ? System.IO.Path.Combine(EngineLocator.RepositoryRoot, "data", "zero")
                : ProjectSettings.GlobalizePath("user://zero");
        return System.IO.Path.Combine(directory, "lesson-checkpoint.json");
    }

    private ZeroLessonCheckpointStore EnsureLessonCheckpointStore()
    {
        _lessonCheckpointStore ??= new ZeroLessonCheckpointStore(LessonCheckpointPath());
        return _lessonCheckpointStore;
    }

    private void LoadLessonCheckpoint()
    {
        try
        {
            _lessonCheckpointStore = new ZeroLessonCheckpointStore(LessonCheckpointPath());
            _pendingLessonCheckpoint = _lessonCheckpointStore.Load();
            _checkpointRestoreAttempted = false;
            if (_pendingLessonCheckpoint is { } checkpoint)
            {
                GD.Print(
                    $"authored-lesson: checkpoint loaded concept={checkpoint.ConceptId} " +
                    $"node={checkpoint.Node} question={checkpoint.QuestionId ?? "-"} " +
                    $"profile={checkpoint.PlayerProfileId} path={_lessonCheckpointStore.FilePath}");
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"lesson checkpoint ignored: {error.Message}");
            _pendingLessonCheckpoint = null;
            try
            {
                _lessonCheckpointStore?.Clear();
            }
            catch (Exception clearError)
            {
                GD.PushWarning($"lesson checkpoint could not be cleared: {clearError.Message}");
            }
        }
    }

    /// <summary>
    /// Persist the minimum unfinished state. Completed or terminal lessons have
    /// no checkpoint; committed attempts and introductions remain ledger facts.
    /// </summary>
    private void SaveLessonCheckpoint(
        ZeroLessonNode? pendingNode = null,
        string? pendingFeedbackBeatId = null)
    {
        if (_lessonState is not { } state || _conceptLedger is null)
        {
            return;
        }

        if (pendingNode is null &&
            state.Node is
                ZeroLessonNode.Complete or
                ZeroLessonNode.Closed or
                ZeroLessonNode.Deferred or
                ZeroLessonNode.ReinforcementScheduled or
                ZeroLessonNode.ReviewDue or
                ZeroLessonNode.Eligible)
        {
            ClearLessonCheckpoint();
            return;
        }

        var checkpointNode = pendingNode ?? state.Node;

        var concept = ZeroConceptCatalog.Get(state.ConceptId);
        if (concept is null)
        {
            return;
        }

        var quizBeat = _lessonQuizBeatId is { } beatId
            ? concept.Beats.FirstOrDefault(beat =>
                string.Equals(beat.BeatId, beatId, StringComparison.Ordinal))
            : null;
        var checkpoint = new ZeroLessonCheckpointState(
            ZeroLessonCheckpointState.SchemaId,
            ZeroLessonCheckpointState.Version,
            _conceptLedger.PlayerProfileId,
            concept.ConceptId,
            state.ConceptRevision,
            state.RubricVersion,
            _lessonInstanceId ?? state.SessionId,
            state.SessionId,
            state.PendingQuestionId,
            quizBeat?.BeatId,
            quizBeat is null
                ? null
                : ZeroLessonCheckpointState.ComputeQuestionHash(
                    concept,
                    quizBeat.BeatId,
                    quizBeat.Text),
            checkpointNode,
            state.ClarificationAttempts,
            state.BranchDepth,
            state.ReturnStack ?? Array.Empty<string>(),
            state.RecallContaminated,
            _lessonQuestionAssisted,
            _lessonAssistanceEventIds,
            state.AttemptId,
            pendingFeedbackBeatId ?? state.PendingFeedbackBeatId,
            state.ActiveExerciseId,
            state.PositionId ?? _session?.Fen,
            state.GameNumber,
            checkpointNode == ZeroLessonNode.Suspended ? state.DeferredReason : null,
            _lessonDeliveredBeats.ToArray(),
            DateTimeOffset.UtcNow.ToString("O"));
        EnsureLessonCheckpointStore().Save(checkpoint);
        _pendingLessonCheckpoint = null;
    }

    private void ClearLessonCheckpoint()
    {
        _pendingLessonCheckpoint = null;
        try
        {
            _lessonCheckpointStore?.Clear();
        }
        catch (Exception error)
        {
            GD.PushWarning($"lesson checkpoint could not be cleared: {error.Message}");
        }
    }

    /// <summary>Restore at a safe authored boundary once the dialogue channel is idle.</summary>
    private void TickLessonContinuation()
    {
        if (_pendingLessonCheckpoint is null ||
            _checkpointRestoreAttempted ||
            _session is null ||
            _conceptLedger is null ||
            _interactions is null ||
            _lessonRequestInFlight ||
            _lessonStage is not null ||
            LessonIsActive ||
            _interactions.HasActive ||
            _interactions.QueueDepth > 0)
        {
            return;
        }

        _checkpointRestoreAttempted = true;
        _ = RestoreLessonCheckpointAsync();
    }

    private async Task RestoreLessonCheckpointAsync()
    {
        var checkpoint = _pendingLessonCheckpoint;
        if (checkpoint is null || _session is null || _conceptLedger is null)
        {
            return;
        }

        _pendingLessonCheckpoint = null;
        var concept = ZeroConceptCatalog.Get(checkpoint.ConceptId);
        var committed = checkpoint.PendingAttemptId is { } attemptId &&
            _conceptLedger.Attempts.Any(attempt =>
                string.Equals(attempt.AttemptId, attemptId, StringComparison.Ordinal));
        var plan = ZeroLessonResumePlanner.Plan(
            checkpoint,
            concept,
            _conceptLedger.PlayerProfileId,
            _session.Fen,
            committed);
        if (plan.Kind == ZeroLessonResumeKind.Abandon || concept is null)
        {
            GD.PushWarning(
                $"authored-lesson: checkpoint abandoned reason={plan.Reason} " +
                $"concept={checkpoint.ConceptId} node={checkpoint.Node}");
            ClearLessonCheckpoint();
            return;
        }

        _lessonState = StateFromCheckpoint(checkpoint);
        _lessonInstanceId = checkpoint.LessonId;
        _lessonQuizBeatId = checkpoint.QuizBeatId;
        _lessonQuestionAssisted = checkpoint.Assisted;
        _lessonAssistanceEventIds =
            checkpoint.AssistanceEventIds ?? Array.Empty<string>();
        _lessonDeliveredBeats.Clear();
        if (checkpoint.CompletedBeatIds is { } delivered)
        {
            _lessonDeliveredBeats.AddRange(delivered);
        }

        GD.Print(
            $"authored-lesson: restoring kind={plan.Kind} reason={plan.Reason} " +
            $"node={checkpoint.Node} question={checkpoint.QuestionId ?? "-"} " +
            $"committed_attempt={committed}");
        switch (plan.Kind)
        {
            case ZeroLessonResumeKind.ReplayIntroduction:
                // The introduction is re-delivered; the ledger is written only
                // when that delivery completes.
                _lessonState = null;
                _pendingConceptIntroduction = concept.ConceptId;
                ClearLessonCheckpoint();
                _ = TryPlayPendingConceptIntroductionAsync();
                break;

            case ZeroLessonResumeKind.ReplayQuiz:
                await ReplayRestoredQuizAsync(concept, checkpoint);
                break;

            case ZeroLessonResumeKind.ReplayFeedback:
                await ReplayRestoredFeedbackAsync(concept, checkpoint);
                break;

            case ZeroLessonResumeKind.ReplayExercise:
                await ReplayRestoredExerciseAsync(concept, checkpoint);
                break;

            case ZeroLessonResumeKind.ResumeSuspended:
                await ResumeRestoredLessonAsync(concept, checkpoint);
                break;
        }

        RefreshEducationDebug();
    }

    private ZeroLessonState StateFromCheckpoint(ZeroLessonCheckpointState checkpoint) =>
        new(
            checkpoint.SessionId,
            checkpoint.ConceptId,
            checkpoint.ConceptRevision,
            checkpoint.RubricVersion,
            checkpoint.Node,
            checkpoint.QuestionId,
            checkpoint.PendingAttemptId,
            checkpoint.ReturnStack ?? Array.Empty<string>(),
            Array.Empty<string>(),
            checkpoint.AssistanceEventIds ?? Array.Empty<string>(),
            checkpoint.PositionFen,
            checkpoint.GameNumber,
            checkpoint.SuspensionReason,
            checkpoint.BranchDepth,
            checkpoint.ClarificationAttempts,
            IndependentCredit: false,
            ExerciseAttempts: 0,
            ActiveExerciseId: checkpoint.ActiveExerciseId,
            PendingFeedbackBeatId: checkpoint.PendingFeedbackBeatId,
            RecallContaminated: checkpoint.RecallContaminated);

    private async Task ReplayRestoredQuizAsync(
        ZeroConceptDefinition concept,
        ZeroLessonCheckpointState checkpoint)
    {
        if (_interactions is null || _lessonState is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        var quiz = concept.Beats.FirstOrDefault(beat =>
            string.Equals(beat.BeatId, checkpoint.QuizBeatId, StringComparison.Ordinal)) ??
            concept.Beats.FirstOrDefault(beat => beat.Kind == ZeroConceptBeatKind.Quiz);
        if (quiz is null || checkpoint.QuestionId is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        _lessonState = _lessonState with
        {
            Node = ZeroLessonNode.QuizOffered,
            PendingQuestionId = checkpoint.QuestionId,
        };
        _lessonQuizBeatId = quiz.BeatId;
        _lessonInteractionId = $"lesson-quiz-{Guid.NewGuid():N}";
        _lessonInstanceId ??= _lessonInteractionId;
        SaveLessonCheckpoint();
        var result = await _interactions.RequestAsync(BuildLessonRequest(
            concept,
            quiz,
            "quiz",
            _lessonInteractionId,
            requireRevision: false));
        if (!result.Completed || _lessonState is null)
        {
            _lessonState = null;
            ClearLessonCheckpoint();
            return;
        }

        _lessonState = ZeroLessonController.QuizExposed(_lessonState);
        SetZeroBusy(false);
        AppendZeroNotice(
            "We were interrupted. Here is the question again; no credit was lost.");
        SaveLessonCheckpoint();
        GD.Print($"authored-lesson: restored quiz question={checkpoint.QuestionId}");
    }

    private async Task ReplayRestoredFeedbackAsync(
        ZeroConceptDefinition concept,
        ZeroLessonCheckpointState checkpoint)
    {
        if (_interactions is null || _lessonState is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        var beat = checkpoint.PendingFeedbackBeatId is { } beatId
            ? concept.Beats.FirstOrDefault(item =>
                string.Equals(item.BeatId, beatId, StringComparison.Ordinal))
            : null;
        if (beat is null)
        {
            GD.PushWarning("authored-lesson: checkpoint feedback beat is unavailable");
            ClearLessonCheckpoint();
            return;
        }

        var restoringState = _lessonState;
        var previousStage = _lessonStage;
        _lessonStage = "feedback";
        CharacterInteractionResult result;
        try
        {
            result = await _interactions.RequestAsync(BuildLessonRequest(
                concept,
                beat,
                "feedback",
                $"lesson-feedback-{Guid.NewGuid():N}",
                requireRevision: false));
        }
        finally
        {
            if (_lessonState?.SessionId == restoringState.SessionId && _lessonInstanceId == checkpoint.LessonId)
            {
                _lessonStage = previousStage;
            }
        }
        if (_lessonState?.SessionId != restoringState.SessionId || _lessonInstanceId != checkpoint.LessonId)
        {
            return;
        }

        if (!result.Completed)
        {
            _checkpointRestoreFailures++;
            if (_checkpointRestoreFailures >= 2)
            {
                GD.PushWarning(
                    "authored-lesson: checkpoint feedback could not be delivered; abandoning");
                _lessonState = null;
                ClearLessonCheckpoint();
            }
            else
            {
                _pendingLessonCheckpoint = checkpoint;
                _checkpointRestoreAttempted = false;
            }

            return;
        }

        _lessonDeliveredBeats.Add(beat.BeatId);
        var node = checkpoint.Node;
        var attempt = checkpoint.PendingAttemptId is { } pendingId
            ? _conceptLedger?.Attempts.FirstOrDefault(item =>
                string.Equals(item.AttemptId, pendingId, StringComparison.Ordinal))
            : null;
        if (node == ZeroLessonNode.AwaitAnswer && attempt is not null)
        {
            // The attempt committed before the transition. Reconstruct the node
            // from the ledger result, then finish the same authored flow.
            node = attempt.Result switch
            {
                ZeroConceptAttemptResult.Correct => ZeroLessonNode.Confirmation,
                ZeroConceptAttemptResult.Incorrect => ZeroLessonNode.Correction,
                _ => ZeroLessonNode.Partial,
            };
            _lessonState = _lessonState with
            {
                Node = node,
                AttemptId = attempt.AttemptId,
            };
        }

        _lessonState = node switch
        {
            ZeroLessonNode.Confirmation => ZeroLessonController.Confirmed(_lessonState),
            ZeroLessonNode.Correction => ZeroLessonController.Corrected(_lessonState),
            ZeroLessonNode.Partial or ZeroLessonNode.Ambiguous =>
                ZeroLessonController.ContinueClarification(_lessonState),
            _ => _lessonState,
        };
        _lessonState = _lessonState with { PendingFeedbackBeatId = null };
        if (_lessonState.Node == ZeroLessonNode.Deferred &&
            string.Equals(
                _lessonState.DeferredReason,
                "clarification-limit",
                StringComparison.Ordinal))
        {
            SaveLessonCheckpoint();
            await MaybeOfferStructuredExerciseAsync(concept);
        }
        else
        {
            SaveLessonCheckpoint();
        }

        GD.Print(
            $"authored-lesson: restored feedback beat={beat.BeatId} result_node={_lessonState.Node}");
    }

    private async Task ReplayRestoredExerciseAsync(
        ZeroConceptDefinition concept,
        ZeroLessonCheckpointState checkpoint)
    {
        if (_lessonState is null || _interactions is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        var exercise = concept.Exercises?.FirstOrDefault(item =>
            string.Equals(item.ExerciseId, checkpoint.ActiveExerciseId, StringComparison.Ordinal));
        if (exercise is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        _lessonState = _lessonState with
        {
            Node = ZeroLessonNode.ExerciseOffered,
            ActiveExerciseId = exercise.ExerciseId,
            PendingQuestionId = exercise.ExerciseId,
        };
        SaveLessonCheckpoint();
        var prompt = concept.Beats.FirstOrDefault(beat =>
            beat.Kind == ZeroConceptBeatKind.Application);
        if (prompt is not null)
        {
            await _interactions.RequestAsync(BuildLessonRequest(
                concept,
                prompt,
                "exercise",
                $"lesson-exercise-{Guid.NewGuid():N}",
                requireRevision: false));
            _lessonDeliveredBeats.Add(prompt.BeatId);
        }

        if (_lessonState is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        _lessonState = ZeroLessonController.ExerciseExposed(_lessonState);
        SaveLessonCheckpoint();
        AppendZeroNotice(
            "We were interrupted. Here is the practice exercise again. " +
            ExercisePrompt(exercise));
        GD.Print($"authored-lesson: restored exercise={exercise.ExerciseId}");
    }

    private async Task ResumeRestoredLessonAsync(
        ZeroConceptDefinition concept,
        ZeroLessonCheckpointState checkpoint)
    {
        if (_lessonState is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        ZeroLessonState resumed;
        try
        {
            resumed = ZeroLessonController.Resume(
                _lessonState,
                revalidated: true,
                _session?.Fen);
        }
        catch (Exception error)
        {
            GD.PushWarning($"authored-lesson: suspended checkpoint could not resume: {error.Message}");
            ClearLessonCheckpoint();
            return;
        }

        _lessonState = resumed;
        switch (resumed.Node)
        {
            case ZeroLessonNode.AwaitAnswer:
                await ReplayRestoredQuizAsync(concept, checkpoint);
                break;

            case ZeroLessonNode.IntroExposed or ZeroLessonNode.IntroOffered:
                _lessonState = null;
                _pendingConceptIntroduction = concept.ConceptId;
                ClearLessonCheckpoint();
                _ = TryPlayPendingConceptIntroductionAsync();
                break;

            default:
                GD.PushWarning(
                    $"authored-lesson: suspended checkpoint resumed to {resumed.Node}; abandoning");
                ClearLessonCheckpoint();
                break;
        }
    }

    /// <summary>
    /// Offer the authored application exercise after clarification or as a
    /// production practical recommendation. A recommendation names the exact
    /// registered exercise that produced the qualifying failures; it is never
    /// replaced by an unrelated drill.
    /// </summary>
    private async Task MaybeOfferStructuredExerciseAsync(
        ZeroConceptDefinition concept,
        string? requestedExerciseId = null,
        ZeroEducationalOpportunity? opportunity = null)
    {
        var exercise = requestedExerciseId is null
            ? concept.Exercises?.FirstOrDefault(item =>
                item.Kind == ZeroExerciseKind.LegalMove) ??
                concept.Exercises?.FirstOrDefault()
            : concept.Exercises?.FirstOrDefault(item =>
                string.Equals(
                    item.ExerciseId,
                    requestedExerciseId,
                    StringComparison.Ordinal) &&
                item.IsActive &&
                item.EvidenceKind == ZeroConceptEvidenceKind.Application);
        if (exercise is null || _lessonState is null)
        {
            ClearLessonCheckpoint();
            return;
        }

        if (opportunity is not null)
        {
            _activeCurriculumOpportunity = opportunity;
        }

        _lessonState = ZeroLessonController.OfferExercise(
            _lessonState,
            exercise.ExerciseId);
        _lessonQuizBeatId = null;
        _lessonInstanceId ??= $"lesson-exercise-{Guid.NewGuid():N}";
        SaveLessonCheckpoint();
        var prompt = concept.Beats.FirstOrDefault(beat =>
            beat.Kind == ZeroConceptBeatKind.Application);
        if (prompt is not null)
        {
            try
            {
                await PlayAuthoredLessonBeatAsync(concept, prompt, "exercise");
                _lessonDeliveredBeats.Add(prompt.BeatId);
            }
            catch (Exception error)
            {
                GD.PushWarning($"exercise prompt failed: {error.Message}");
            }
        }

        if (_lessonState is null)
        {
            return;
        }

        _lessonState = ZeroLessonController.ExerciseExposed(_lessonState);
        SaveLessonCheckpoint();
        AppendZeroNotice(ExercisePrompt(exercise));
        GD.Print(
            $"authored-lesson: exercise offered id={exercise.ExerciseId} " +
            $"kind={exercise.Kind} evidence={exercise.EvidenceKind}");
        if (opportunity is not null)
        {
            RecordCurriculumDelivery();
        }
    }

    /// <summary>Show the grader's fixture while accepting an exercise answer.</summary>
    private void UpdateExerciseBoard()
    {
        if (_exerciseBoardLabel is null || _session is null)
        {
            return;
        }

        var fen = _lessonState is { Node: ZeroLessonNode.ExerciseAwaiting } state
            ? ZeroConceptCatalog.Get(state.ConceptId)?.Exercises?
                .FirstOrDefault(exercise => exercise.ExerciseId == state.ActiveExerciseId)?.Fen
            : null;
        if (string.Equals(_exerciseBoardFen, fen, StringComparison.Ordinal))
        {
            return;
        }

        _exerciseBoardFen = fen;
        _exerciseBoard = fen is null ? null : new GameSession(fen);
        _exerciseBoardLabel.Visible = _exerciseBoard is not null;
        if (_exerciseBoard is { } fixture)
        {
            var turn = fixture.WhiteToMove ? "White" : "Black";
            _exerciseBoardLabel.Text = $"Practice board · {turn} to move · a1 at bottom left";
        }

        _status.Visible = _exerciseBoard is null;
        UpdateBoard();
        if (EducationDebugAvailable)
        {
            GD.Print($"education-practice-board: visible={_exerciseBoardLabel.Visible} fen={fen ?? "-"}");
        }
    }

    private static string ExercisePrompt(ZeroExerciseDefinition exercise) =>
        exercise.Kind == ZeroExerciseKind.LegalMove
            ? $"{exercise.Prompt} Put the starting and destination squares together in the chat box."
            : exercise.Prompt + " " + string.Join(
                " ",
                (exercise.Options ?? Array.Empty<ZeroExerciseOption>())
                    .Select((option, index) => $"{index + 1}) {option.Text}"));

    private async Task SubmitExerciseAnswerAsync(
        string answer,
        ZeroAnswerOrigin origin = ZeroAnswerOrigin.ProductionPlayer)
    {
        var text = (answer ?? string.Empty).Trim();
        if (_lessonAnswerInFlight ||
            _lessonState is not { Node: ZeroLessonNode.ExerciseAwaiting } state ||
            _conceptLedger is null ||
            text.Length == 0)
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(state.ConceptId);
        var exercise = concept?.Exercises?.FirstOrDefault(item =>
            string.Equals(item.ExerciseId, state.ActiveExerciseId, StringComparison.Ordinal));
        if (concept is null || exercise is null)
        {
            GD.Print("authored-lesson: exercise-rejected reason=missing-definition");
            return;
        }

        _lessonAnswerInFlight = true;
        try
        {
            var assistedLevel = _assistanceJournal?.AssistanceFor(
                _matchId, _session?.Ply ?? 0) ?? ZeroAssistanceLevel.None;
            var assisted = assistedLevel != ZeroAssistanceLevel.None ||
                _activeAssistanceLevel != ZeroAssistanceLevel.None;
            var assistanceIds = assistedLevel == ZeroAssistanceLevel.None
                ? Array.Empty<string>()
                : new[] { $"assistance:{assistedLevel}" };
            var attemptId = $"lesson-exercise-{_matchId}-{++_lessonSequence}";
            var submission = new ZeroExerciseSubmission(
                exercise.ExerciseId,
                concept.ConceptId,
                concept.Revision,
                _conceptLedger.PlayerProfileId,
                state.SessionId,
                _lessonInstanceId ?? state.SessionId,
                state.PendingQuestionId ?? exercise.ExerciseId,
                attemptId,
                origin,
                OptionId: exercise.Kind == ZeroExerciseKind.SingleChoice ? text : null,
                MoveUci: exercise.Kind == ZeroExerciseKind.LegalMove ? text : null,
                SubmittedText: text,
                Assisted: assisted,
                AssistanceEventIds: assistanceIds);
            var evaluation = ZeroExerciseGrader.Evaluate(
                exercise,
                submission,
                _conceptLedger.PlayerProfileId);
            if (evaluation.Outcome == ZeroExerciseOutcome.Invalid)
            {
                GD.Print(
                    $"authored-lesson: exercise-rejected reason={evaluation.Explanation}");
                AppendZeroNotice(
                    exercise.Kind == ZeroExerciseKind.LegalMove
                        ? "That is not a legal move in this position. Try again with a legal UCI move."
                        : "Choose one of the listed options.");
                return;
            }

            var correct = evaluation.Outcome == ZeroExerciseOutcome.Correct;
            var next = ZeroLessonController.ExerciseAnswered(state, correct, attemptId);
            var attempt = new ZeroConceptAttempt(
                attemptId,
                concept.ConceptId,
                concept.Revision,
                concept.RubricVersion,
                _matchId,
                _conceptLedger.CompletedGames + 1,
                state.PendingQuestionId ?? exercise.ExerciseId,
                correct
                    ? ZeroConceptAttemptResult.Correct
                    : ZeroConceptAttemptResult.Incorrect,
                ZeroConceptEvidenceMode.StructuredExercise,
                assisted,
                assistanceIds,
                PlayerProfileId: _conceptLedger.PlayerProfileId,
                SessionId: state.SessionId,
                LessonId: _lessonInstanceId ?? state.SessionId,
                InputOrigin: origin,
                EvidenceKind: exercise.EvidenceKind,
                ApplicationContext: ZeroApplicationContext.StructuredExercise,
                SubmittedAnswer: text,
                LessonTransition: next.Node.ToString(),
                SatisfiedCriteria: Array.Empty<string>(),
                MissingCriteria: Array.Empty<string>(),
                Contradictions: Array.Empty<string>());
            try
            {
                _conceptLedger.RecordAttempt(concept, attempt);
            }
            catch (Exception error)
            {
                GD.PushWarning(
                    $"exercise attempt rejected origin={origin}: {error.Message}");
                return;
            }

            _zeroInput.Text = string.Empty;
            AppendZeroLine("You", text);
            if (origin == ZeroAnswerOrigin.ProductionPlayer) RememberPlayerText(_matchId, text);
            var pendingFeedback = next with
            {
                PendingFeedbackBeatId = evaluation.FeedbackBeatId,
            };
            _lessonState = pendingFeedback;
            UpdateEducationControls();
            SaveLessonCheckpoint(pendingNode: next.Node);
            SetZeroBusy(true);
            try
            {
                var feedback = concept.Beats.FirstOrDefault(beat =>
                    string.Equals(
                        beat.BeatId,
                        evaluation.FeedbackBeatId,
                        StringComparison.Ordinal));
                if (feedback is not null &&
                    !await PlayAuthoredLessonBeatAsync(concept, feedback, "feedback"))
                {
                    return;
                }

                if (!ReferenceEquals(_lessonState, pendingFeedback))
                {
                    return;
                }

                if (feedback is not null)
                {
                    _lessonDeliveredBeats.Add(feedback.BeatId);
                }
            }
            finally
            {
                SetZeroBusy(false);
            }

            _lessonState = pendingFeedback with { PendingFeedbackBeatId = null };
            SaveLessonCheckpoint();
            AppendLog(
                "Teaching",
                $"{concept.Title}: exercise {evaluation.Outcome}" +
                (assisted ? " (assisted practice)" : string.Empty));
            GD.Print(
                $"authored-lesson: exercise id={exercise.ExerciseId} outcome={evaluation.Outcome} " +
                $"assisted={assisted} node={_lessonState.Node} attempt={attemptId} " +
                $"origin={origin} profile={_conceptLedger.PlayerProfileId}");
        }
        finally
        {
            _lessonAnswerInFlight = false;
        }
    }

    /// <summary>
    /// Debug-only automated acceptance driver. Answers travel through the real
    /// chat submission path; the only injected state is the answer-origin label.
    /// </summary>
    private void TickEducationAutopilot()
    {
        if (!EducationDebugAvailable || _autopilotHeld)
        {
            return;
        }

        if (string.IsNullOrEmpty(_autopilotMode))
        {
            _autopilotMode =
                System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTOPILOT") ?? string.Empty;
            if (_autopilotMode.Length == 0)
            {
                return;
            }

            GD.Print($"acceptance-autopilot: mode={_autopilotMode}");
        }

        if (_session is null ||
            _conceptLedger is null ||
            _interactions is null ||
            _pendingLessonCheckpoint is not null ||
            _lessonRequestInFlight ||
            _lessonStage is not null ||
            _lessonAnswerInFlight ||
            _interactions.HasActive ||
            _interactions.QueueDepth > 0 ||
            Time.GetTicksMsec() < _autopilotNextAt)
        {
            return;
        }

        var state = _lessonState;
        var introduced = _conceptLedger.Get(ZeroConceptCatalog.EnPassantId)?.IntroducedAtUtc is not null;
        var focusIntroduced = _conceptLedger.Get(_educationFocusConceptId)?.IntroducedAtUtc is not null;
        switch (_autopilotMode)
        {
            case "full":
                RunFullAcceptance(state, introduced);
                break;

            case "concept":
                RunConceptAcceptance(state, focusIntroduced);
                break;

            case "practical":
                RunPracticalAcceptance(state);
                break;

            case "restart-answer":
                RunRestartAnswerAcceptance(state);
                break;

            case "hold-question":
            case "restart-quiz":
                if (state?.Node == ZeroLessonNode.AwaitAnswer)
                {
                    _autopilotHeld = true;
                    GD.Print(
                        $"acceptance-hold: question id={state.PendingQuestionId} " +
                        $"checkpoint={_lessonCheckpointStore?.FilePath}");
                    QuitAcceptanceIfRequested();
                }
                else if (_autopilotStep == 0 && focusIntroduced && !LessonIsActive)
                {
                    OfferAcceptanceQuiz();
                    NextAutopilotStep(1);
                }

                break;

            case "restart-feedback":
            case "restart-confirmation":
                if (state?.Node == ZeroLessonNode.AwaitAnswer && !_autopilotHeld)
                {
                    AutopilotAnswer(_autopilotMode == "restart-confirmation"
                        ? "The pawn moved two squares beside mine, and I take it immediately " +
                            "on the passed-over square, if it is legal."
                        : "I can take it whenever I want, even later.");
                    NextAutopilotStep(2);
                }
                else if (_autopilotStep == 0 && introduced && !LessonIsActive)
                {
                    OfferAcceptanceQuiz();
                    NextAutopilotStep(1);
                }
                else if (_autopilotHeld)
                {
                    GD.Print("acceptance-hold: feedback waiting for restart");
                }

                break;
        }
    }

    /// <summary>
    /// Debug-only quiz setup: establish only the introduction, never a practical
    /// recommendation, so the restart scenario exercises the retention path.
    /// </summary>
    private void SeedQuizAcceptanceEvidence()
    {
        if (!EducationDebugAvailable || !_educationDebugProfileActive || _conceptLedger is null)
        {
            GD.PushWarning("acceptance quiz seed ignored: disposable debug profile is not active");
            return;
        }

        var concept = ZeroConceptCatalog.Get(_educationFocusConceptId);
        if (concept is null)
        {
            return;
        }

        if (_conceptLedger.Get(concept.ConceptId)?.IntroducedAtUtc is null)
        {
            _conceptLedger.RecordIntroduction(
                concept.ConceptId,
                "seed-quiz-intro-game",
                $"seed:quiz:intro:{concept.ConceptId}",
                _conceptLedger.CompletedGames + 1);
            GD.Print($"acceptance-seed: quiz-introduced concept={concept.ConceptId} seeded=true");
        }

        MakeEducationQuizDue();
    }

    private void RunRestartAnswerAcceptance(ZeroLessonState? state)
    {
        switch (_autopilotStep)
        {
            case 0 when state?.Node == ZeroLessonNode.AwaitAnswer:
                GD.Print(
                    $"acceptance-restart: answering restored question id={state.PendingQuestionId} " +
                    $"concept={state.ConceptId}");
                AutopilotAnswer(CorrectConceptAnswer(_educationFocusConceptId));
                NextAutopilotStep(1);
                break;

            case 1 when state?.Node == ZeroLessonNode.Complete:
                _autopilotHeld = true;
                GD.Print(
                    $"acceptance-restart: done concept={_educationFocusConceptId} " +
                    $"node={state.Node} independent={state.IndependentCredit}");
                QuitAcceptanceIfRequested();
                break;
        }
    }

    private void RunFullAcceptance(ZeroLessonState? state, bool introduced)
    {
        switch (_autopilotStep)
        {
            case 0:
                if (!introduced)
                {
                    _replayEnPassantOverride = false;
                    _pendingConceptIntroduction = ZeroConceptCatalog.EnPassantId;
                    _ = TryPlayPendingConceptIntroductionAsync();
                    NextAutopilotStep(0);
                }
                else if (!LessonIsActive)
                {
                    OfferAcceptanceQuiz();
                    NextAutopilotStep(1);
                }

                break;

            case 1 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer("I can take it whenever I want, even later.");
                NextAutopilotStep(2);
                break;

            case 2 when state?.Node == ZeroLessonNode.ReinforcementScheduled:
                OfferAcceptanceQuiz();
                NextAutopilotStep(3);
                break;

            case 3 when state?.Node == ZeroLessonNode.AwaitAnswer:
                MarkAcceptanceAssistance();
                AutopilotAnswer(
                    "The pawn moved two squares beside mine, and I take it immediately " +
                    "on the passed-over square, if it is legal.");
                NextAutopilotStep(4);
                break;

            case 4 when state?.Node == ZeroLessonNode.Complete:
                // Assistance is scoped to the match and ply. A new session is a
                // real boundary that leaves the assisted practice behind.
                GD.Print("acceptance-autopilot: new session before independent recall");
                StartNewGame();
                NextAutopilotStep(40);
                break;

            case 40 when !LessonIsActive && !_lessonRequestInFlight && _lessonStage is null:
                OfferAcceptanceQuiz();
                NextAutopilotStep(5);
                break;

            case 5 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer(
                    "The pawn moved two squares beside mine, and I take it immediately " +
                    "on the passed-over square, if it is legal.");
                NextAutopilotStep(6);
                break;

            case 6 when state?.Node == ZeroLessonNode.Complete:
                OfferAcceptanceQuiz();
                NextAutopilotStep(7);
                break;

            case 7 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer("It is available later in the game.");
                NextAutopilotStep(8);
                break;

            case 8 when state?.Node == ZeroLessonNode.ReinforcementScheduled:
                OfferAcceptanceQuiz();
                NextAutopilotStep(9);
                break;

            case 9 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer("Hmm, I am not sure.");
                NextAutopilotStep(10);
                break;

            case 10 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer("Still not sure.");
                NextAutopilotStep(11);
                break;

            case 11 when state?.Node == ZeroLessonNode.ExerciseAwaiting:
                AutopilotAnswer("e5d6");
                NextAutopilotStep(12);
                break;

            case 12 when state?.Node is ZeroLessonNode.Complete or ZeroLessonNode.Deferred:
                _autopilotHeld = true;
                GD.Print($"acceptance-autopilot: done node={state.Node}");
                QuitAcceptanceIfRequested();
                break;
        }
    }

    /// <summary>
    /// Phase 5.2 acceptance: observe the real event, complete the authored intro,
    /// then verify one wrong and one correct independent answer. Hanging and fork
    /// then use the authored structured exercise instead of a verbal quiz.
    /// </summary>
    private void RunConceptAcceptance(ZeroLessonState? state, bool introduced)
    {
        if (!introduced)
        {
            if (_pendingConceptIntroduction is not null ||
                _pendingCurriculumOpportunities.Count > 0)
            {
                NextAutopilotStep(0);
                return;
            }

            if (++_conceptAutopilotWaits < 4)
            {
                GD.Print(
                    $"acceptance-autopilot: waiting for observation concept={_educationFocusConceptId}");
                NextAutopilotStep(0);
                return;
            }

            GD.Print(
                $"acceptance-autopilot: no event reached the queue; using authored request " +
                $"concept={_educationFocusConceptId}");
            QueueConceptIntroduction(_educationFocusConceptId);
            NextAutopilotStep(0);
            return;
        }

        if (string.Equals(_educationFocusConceptId, ZeroConceptCatalog.EnPassantId, StringComparison.Ordinal) ||
            string.Equals(_educationFocusConceptId, ZeroConceptCatalog.CastlingId, StringComparison.Ordinal))
        {
            RunConceptQuizAcceptance(state);
        }
        else
        {
            RunConceptExerciseAcceptance(state);
        }
    }

    private void RunConceptQuizAcceptance(ZeroLessonState? state)
    {
        switch (_autopilotStep)
        {
            case 0 when !LessonIsActive:
                // Retention is per game and starts at the next real session
                // boundary; never immediately after the introduction.
                GD.Print("acceptance-autopilot: new session before concept quiz");
                StartNewGame();
                NextAutopilotStep(10);
                break;

            case 10 when !LessonIsActive && !_lessonRequestInFlight && _lessonStage is null:
                OfferAcceptanceQuiz();
                NextAutopilotStep(1);
                break;

            case 1 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer(WrongConceptAnswer(_educationFocusConceptId));
                NextAutopilotStep(2);
                break;

            case 2 when state?.Node == ZeroLessonNode.ReinforcementScheduled:
                // Retention and reinforcement are budgeted per game. A new
                // session is the real boundary for the independent retry.
                GD.Print("acceptance-autopilot: new session before concept retry");
                StartNewGame();
                NextAutopilotStep(20);
                break;

            case 20 when !LessonIsActive && !_lessonRequestInFlight && _lessonStage is null:
                OfferAcceptanceQuiz();
                NextAutopilotStep(3);
                break;

            case 3 when state?.Node == ZeroLessonNode.AwaitAnswer:
                AutopilotAnswer(CorrectConceptAnswer(_educationFocusConceptId));
                NextAutopilotStep(4);
                break;

            case 4 when state?.Node == ZeroLessonNode.Complete:
                _autopilotHeld = true;
                GD.Print(
                    $"acceptance-autopilot: done concept={_educationFocusConceptId} " +
                    $"node={state.Node} independent={state.IndependentCredit}");
                QuitAcceptanceIfRequested();
                break;
        }
    }

    /// <summary>
    /// Debug-only live closure for Scenario F. Historical evidence is seeded
    /// through the ledger API; the recommendation itself must come from the
    /// normal observation/selector/exercise path.
    /// </summary>
    private void RunPracticalAcceptance(ZeroLessonState? state)
    {
        if (state?.Node == ZeroLessonNode.ExerciseAwaiting)
        {
            var answer = System.Environment.GetEnvironmentVariable(
                "CAISSA_ZERO_AUTOPILOT_ANSWER") == "wrong"
                    ? WrongExerciseMove(state.ConceptId)
                    : ExpectedExerciseMove(state.ConceptId);
            GD.Print(
                $"acceptance-practical: offered concept={state.ConceptId} " +
                $"exercise={state.ActiveExerciseId} node={state.Node} answer={answer}");
            AutopilotAnswer(answer);
            NextAutopilotStep(1);
            return;
        }

        if (_autopilotStep == 1 &&
            state?.Node is ZeroLessonNode.Complete or ZeroLessonNode.Deferred)
        {
            var concept = ZeroConceptCatalog.Get(state.ConceptId);
            var record = concept is null ? null : _conceptLedger?.Get(concept.ConceptId);
            var assessment = concept is null || record is null
                ? null
                : ZeroPracticalReinforcement.Evaluate(
                    concept,
                    record,
                    _conceptLedger?.Attempts ?? Array.Empty<ZeroConceptAttempt>());
            GD.Print(
                $"acceptance-practical: done concept={state.ConceptId} " +
                $"node={state.Node} recommendation_eligible={assessment?.Eligible.ToString() ?? "n/a"} " +
                $"reason={assessment?.Reason ?? "n/a"} " +
                $"introduced={record?.IntroducedAtUtc is not null} " +
                $"recall={record?.LastQualifiedRecallAtUtc is not null}");
            _autopilotHeld = true;
            QuitAcceptanceIfRequested();

            return;
        }

        if (!LessonIsActive &&
            state is null &&
            _pendingCurriculumOpportunities.Count == 0 &&
            !_lessonRequestInFlight &&
            _lessonStage is null)
        {
            GD.Print("acceptance-practical: waiting for production recommendation");
        }
    }

    private void SeedPracticalAcceptanceEvidence()
    {
        if (!EducationDebugAvailable ||
            !_educationDebugProfileActive ||
            _conceptLedger is null)
        {
            GD.PushWarning("acceptance seed ignored: disposable debug profile is not active");
            return;
        }

        var concept = ZeroConceptCatalog.Get(_educationFocusConceptId);
        var exercise = concept?.Exercises?.FirstOrDefault(item =>
            item.IsActive && item.EvidenceKind == ZeroConceptEvidenceKind.Application);
        if (concept is null || exercise is null)
        {
            GD.PushWarning("acceptance seed ignored: concept has no application exercise");
            return;
        }

        var profile = _conceptLedger.PlayerProfileId;
        var record = _conceptLedger.Get(concept.ConceptId);
        if (record?.IntroducedAtUtc is null)
        {
            _conceptLedger.RecordIntroduction(
                concept.ConceptId,
                "seed-intro-game",
                $"seed:intro:{concept.ConceptId}",
                _conceptLedger.CompletedGames + 1);
            GD.Print($"acceptance-seed: introduced concept={concept.ConceptId} seeded=true");
        }

        record = _conceptLedger.Get(concept.ConceptId);
        if (record is null)
        {
            return;
        }

        while (_conceptLedger.CompletedGames < record.NextEligibleCompletedGames)
        {
            _conceptLedger.RecordCompletedGame(
                $"seed-completed-{_conceptLedger.CompletedGames + 1}");
        }

        var verbal = new ZeroConceptAttempt(
            $"seed-verbal-{concept.ConceptId}",
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            "seed-verbal-game",
            _conceptLedger.CompletedGames + 1,
            $"{concept.ConceptId}.quiz",
            ZeroConceptAttemptResult.Correct,
            ZeroConceptEvidenceMode.Deterministic,
            false,
            PlayerProfileId: profile,
            SessionId: "seed-session",
            LessonId: "seed-lesson",
            InputOrigin: ZeroAnswerOrigin.AutomatedAcceptance,
            EvidenceKind: ZeroConceptEvidenceKind.VerbalRecall,
            SubmittedAnswer: "seed recall",
            LessonTransition: "Confirmation",
            IndependentRecallEligible: true);
        _conceptLedger.RecordAttempt(concept, verbal);
        GD.Print(
            $"acceptance-seed: verbal-recall concept={concept.ConceptId} seeded=true");

        foreach (var game in new[] { 5, 6 })
        {
            var failure = new ZeroConceptAttempt(
                $"seed-failure-{concept.ConceptId}-{game}",
                concept.ConceptId,
                concept.Revision,
                concept.RubricVersion,
                $"seed-failure-game-{game}",
                game,
                exercise.ExerciseId,
                ZeroConceptAttemptResult.Incorrect,
                ZeroConceptEvidenceMode.StructuredExercise,
                false,
                PlayerProfileId: profile,
                SessionId: $"seed-failure-session-{game}",
                LessonId: "seed-exercise-lesson",
                InputOrigin: ZeroAnswerOrigin.AutomatedAcceptance,
                EvidenceKind: ZeroConceptEvidenceKind.Application,
                SubmittedAnswer: "seed wrong application",
                LessonTransition: "Deferred",
                ApplicationContext: ZeroApplicationContext.StructuredExercise);
            _conceptLedger.RecordAttempt(concept, failure);
            GD.Print(
                $"acceptance-seed: application-failure concept={concept.ConceptId} " +
                $"exercise={exercise.ExerciseId} game={game} seeded=true");
        }

        var assessment = ZeroPracticalReinforcement.Evaluate(
            concept,
            _conceptLedger.Get(concept.ConceptId)!,
            _conceptLedger.Attempts);
        GD.Print(
            $"acceptance-seed: evidence-complete concept={concept.ConceptId} " +
            $"recommendation_eligible={assessment.Eligible} reason={assessment.Reason} " +
            $"exercise={assessment.ExerciseId ?? "-"} seeded=true");
    }

    private void RunConceptExerciseAcceptance(ZeroLessonState? state)
    {
        switch (_autopilotStep)
        {
            case 0 when !LessonIsActive:
                if (_lessonState is null)
                {
                    return;
                }

                _lessonState = _lessonState with
                {
                    Node = ZeroLessonNode.Deferred,
                    DeferredReason = "acceptance-exercise",
                };
                var concept = ZeroConceptCatalog.Get(_educationFocusConceptId);
                if (concept is not null)
                {
                    _ = MaybeOfferStructuredExerciseAsync(concept);
                }

                NextAutopilotStep(1);
                break;

            case 1 when state?.Node == ZeroLessonNode.ExerciseAwaiting:
                AutopilotAnswer(ExpectedExerciseMove(_educationFocusConceptId));
                NextAutopilotStep(2);
                break;

            case 2 when state?.Node is ZeroLessonNode.Complete or ZeroLessonNode.Deferred:
                _autopilotHeld = true;
                GD.Print(
                    $"acceptance-autopilot: done concept={_educationFocusConceptId} " +
                    $"node={state.Node} verbal_recall={state.IndependentCredit}");
                QuitAcceptanceIfRequested();
                break;
        }
    }

    private void QuitAcceptanceIfRequested()
    {
        if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTOPILOT_QUIT") == "1")
        {
            GetTree().Quit(0);
        }
    }

    private static string ExpectedExerciseMove(string conceptId) => conceptId switch
    {
        ZeroConceptCatalog.HangingPieceId => "d2d5",
        ZeroConceptCatalog.ForkId => "c4e5",
        ZeroConceptCatalog.CastlingId => "e1g1",
        _ => "e5d6",
    };

    private static string WrongExerciseMove(string conceptId) => conceptId switch
    {
        ZeroConceptCatalog.HangingPieceId => "d2d3",
        ZeroConceptCatalog.ForkId => "c4b2",
        ZeroConceptCatalog.CastlingId => "a1a2",
        _ => "a2a3",
    };

    private static string WrongConceptAnswer(string conceptId) => conceptId switch
    {
        ZeroConceptCatalog.CastlingId =>
            "I can pass through check as long as the destination is safe.",
        ZeroConceptCatalog.HangingPieceId =>
            "Any attacked piece is hanging, even if it is defended.",
        ZeroConceptCatalog.ForkId =>
            "Every fork wins material immediately.",
        _ => "I can take it whenever I want, even later.",
    };

    private static string CorrectConceptAnswer(string conceptId) => conceptId switch
    {
        ZeroConceptCatalog.CastlingId =>
            "The king cannot start in check, cannot cross an attacked square, and cannot finish in check.",
        ZeroConceptCatalog.HangingPieceId =>
            "A hanging piece can be captured and the exchange is favorable, or it is undefended.",
        ZeroConceptCatalog.ForkId =>
            "One piece attacks two targets at once, and the opponent cannot answer both.",
        _ => "The pawn moved two squares beside mine, and I take it immediately " +
            "on the passed-over square, if it is legal.",
    };

    private void OfferAcceptanceQuiz()
    {
        MakeEducationQuizDue();
        OfferEducationQuiz();
    }

    private void MarkAcceptanceAssistance()
    {
        if (_session is null || _lessonState is null)
        {
            return;
        }

        _assistanceJournal?.Expose(
            $"debug-assist-{_matchId}-{_session.Ply}-{++_lessonSequence}",
            _matchId,
            _session.Ply,
            ZeroAssistanceLevel.DirectionalHint,
            ZeroAssistanceChannel.UiHint,
            conceptId: _lessonState.ConceptId,
            decisionId: _lessonState.PendingQuestionId);
        GD.Print($"acceptance-autopilot: assistance exposed question={_lessonState.PendingQuestionId}");
    }

    private void AutopilotAnswer(string text)
    {
        if (_zeroInput is null)
        {
            return;
        }

        _answerOriginOverride = ZeroAnswerOrigin.AutomatedAcceptance;
        _zeroInput.Text = text;
        OnZeroChatSubmitted();
        GD.Print($"acceptance-autopilot: submitted text=\"{text}\"");
    }

    private void NextAutopilotStep(int step)
    {
        _autopilotStep = step;
        _autopilotNextAt = Time.GetTicksMsec() + 1200;
    }
}
