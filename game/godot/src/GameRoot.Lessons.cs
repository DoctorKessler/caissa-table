using System;
using System.Linq;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

/// <summary>
/// Bounded educational integration for the first verified concept. The authored
/// catalog owns the words, the referee owns the en-passant fact, the ledger owns
/// the durable milestones, and <see cref="ZeroLessonController"/> owns every live
/// transition. An interrupted lesson is suspended and must revalidate its concept
/// revision and position before it can continue.
/// </summary>
public partial class GameRoot
{
    private const string LessonClipDirectory = "res://assets/voice/zero/lessons";

    private ZeroLessonState? _lessonState;
    private string? _lessonInteractionId;
    private string? _lessonStage;
    private bool _lessonRequestInFlight;
    private bool _lessonAnswerInFlight;
    private int _lessonSequence;
    private string? _pendingConceptIntroduction;
    private string? _lessonInstanceId;
    private string? _lessonQuizBeatId;
    private bool _lessonQuestionAssisted;
    private IReadOnlyList<string> _lessonAssistanceEventIds = Array.Empty<string>();
    private readonly List<string> _lessonDeliveredBeats = new();

    /// <summary>True only while the controller is waiting for a graded answer.</summary>
    private bool LessonAwaitingAnswer =>
        _lessonState?.Node == ZeroLessonNode.AwaitAnswer;

    /// <summary>True only for a lesson that currently owns the dialogue channel.</summary>
    private bool LessonIsActive =>
        _lessonState?.Node is
            ZeroLessonNode.IntroOffered or
            ZeroLessonNode.IntroExposed or
            ZeroLessonNode.QuizOffered or
            ZeroLessonNode.AwaitAnswer or
            ZeroLessonNode.ExerciseOffered or
            ZeroLessonNode.ExerciseAwaiting or
            ZeroLessonNode.Confirmation or
            ZeroLessonNode.Correction;

    /// <summary>
    /// Debug-only replay of the en passant introduction for a profile whose
    /// ledger already records it. The ledger write stays idempotent, so the
    /// original introduction provenance is never overwritten.
    /// </summary>
    private bool ReplayingEnPassantIntroduction =>
        OS.IsDebugBuild() &&
        (_replayEnPassantOverride ||
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_REPLAY_EN_PASSANT") == "1");

    private void QueueEnPassantIntroduction()
    {
        QueueConceptIntroduction(ZeroConceptCatalog.EnPassantId);
    }

    /// <summary>Queue any registered concept; the caller does not start delivery.</summary>
    private bool QueueConceptIntroduction(string conceptId)
    {
        if (_conceptLedger is null || LessonIsActive || _lessonRequestInFlight)
        {
            return false;
        }

        var record = _conceptLedger.Get(conceptId);
        if (record?.IntroducedAtUtc is not null &&
            !string.Equals(_replayConceptId, conceptId, StringComparison.Ordinal) &&
            !(string.Equals(conceptId, ZeroConceptCatalog.EnPassantId, StringComparison.Ordinal) &&
                ReplayingEnPassantIntroduction))
        {
            return false;
        }

        _pendingConceptIntroduction = conceptId;
        return true;
    }

    private bool IsReplayOverride(string conceptId) =>
        string.Equals(_replayConceptId, conceptId, StringComparison.Ordinal) ||
        (string.Equals(conceptId, ZeroConceptCatalog.EnPassantId, StringComparison.Ordinal) &&
            ReplayingEnPassantIntroduction);

    private async Task TryPlayPendingConceptIntroductionAsync()
    {
        if (_pendingConceptIntroduction is null ||
            _conceptLedger is null ||
            _interactions is null ||
            _session is null ||
            _finished ||
            _lessonRequestInFlight ||
            _lessonStage is not null ||
            LessonIsActive ||
            _interactions.HasActive ||
            _interactions.QueueDepth > 0)
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(_pendingConceptIntroduction);
        if (concept is null || !concept.IsActive)
        {
            _pendingConceptIntroduction = null;
            return;
        }

        if (!RevalidateQueuedOpportunity(_pendingConceptOpportunity))
        {
            GD.Print(
                $"curriculum: delivery-revalidation-rejected concept={concept.ConceptId} " +
                $"reason=position-assistance-or-receptiveness");
            _pendingConceptIntroduction = null;
            _pendingConceptOpportunity = null;
            _educationalPacing?.RemoveQueued();
            return;
        }

        var record = _conceptLedger.Get(concept.ConceptId);
        var replay = record?.IntroducedAtUtc is not null && IsReplayOverride(concept.ConceptId);
        if (record?.IntroducedAtUtc is not null && !replay)
        {
            _pendingConceptIntroduction = null;
            return;
        }

        if (replay)
        {
            GD.Print(
                $"authored-lesson: replay override concept={concept.ConceptId} " +
                $"profile={_conceptLedger.PlayerProfileId}");
        }

        var intro = concept.Beats.FirstOrDefault(beat =>
            beat.Kind == ZeroConceptBeatKind.Introduction);
        if (intro is null)
        {
            GD.PushWarning($"concept {concept.ConceptId} has no introduction beat");
            _pendingConceptIntroduction = null;
            return;
        }

        _pendingConceptIntroduction = null;
        _replayConceptId = null;
        _lessonRequestInFlight = true;
        _lessonStage = "introduction";
        _activeCurriculumOpportunity = _pendingConceptOpportunity;
        _unsolicitedLessonOpportunity = _pendingConceptOpportunity is { } queued &&
            !queued.ExplicitRequest &&
            queued.Category != ZeroOpportunityCategory.ExplicitRequest
                ? queued
                : null;
        _pendingConceptOpportunity = null;
        _lessonInstanceId = $"lesson-{concept.ConceptId.Replace('.', '-')}-{Guid.NewGuid():N}";
        _lessonInteractionId = _lessonInstanceId;
        _lessonQuizBeatId = null;
        _lessonDeliveredBeats.Clear();
        _lessonState = ZeroLessonController.Start(
            $"lesson-{_matchId}-{++_lessonSequence}",
            concept,
            _session.Fen,
            _conceptLedger.CompletedGames + 1);
        SaveLessonCheckpoint();
        try
        {
            await _interactions.RequestAsync(BuildLessonRequest(
                concept,
                intro,
                "introduction",
                _lessonInteractionId,
                requireRevision: true));
        }
        catch (Exception error)
        {
            _lessonState = null;
            _lessonInteractionId = null;
            _activeCurriculumOpportunity = null;
            _educationalPacing?.RemoveQueued();
            ClearLessonCheckpoint();
            GD.PushWarning($"concept introduction failed: {error.Message}");
        }
        finally
        {
            _lessonRequestInFlight = false;
            _lessonStage = null;
        }
    }

    private void RememberLessonExposure(CharacterInteractionNotice notice)
    {
        if (_lessonState is null ||
            !notice.DialogueProvider.StartsWith("authored:lesson:", StringComparison.Ordinal))
        {
            return;
        }

        _lessonInteractionId = notice.InteractionId;
        if (_lessonState.Node == ZeroLessonNode.IntroOffered)
        {
            _lessonState = ZeroLessonController.IntroExposed(_lessonState);
        }

        GD.Print(
            $"authored-lesson: exposed concept={_lessonState.ConceptId} " +
            $"beat={notice.DialogueProvider} interaction={notice.InteractionId}");
        SaveLessonCheckpoint();
        if (EducationDebugAvailable &&
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_ACCEPTANCE_HOLD") == "intro")
        {
            GD.Print(
                $"acceptance-hold: intro concept={_lessonState.ConceptId} " +
                $"beat={notice.DialogueProvider} checkpoint={_lessonCheckpointStore?.FilePath}");
        }
    }

    /// <summary>Persist answer-bearing feedback or assistance only once it is displayed or spoken.</summary>
    private void RememberRecallAnswerExposure(CharacterInteractionNotice notice)
    {
        if (_lessonState is not { PendingQuestionId: not null } state ||
            notice.SessionId != _matchId) return;
        var beat = _lessonStage == "feedback" && state.PendingFeedbackBeatId is { } beatId
            ? ZeroConceptCatalog.Get(state.ConceptId)?.Beats.FirstOrDefault(item => item.BeatId == beatId)
            : null;
        var feedbackExposed = notice.DialogueProvider == "authored" && beat is not null &&
            (beat.Kind is ZeroConceptBeatKind.Correction or ZeroConceptBeatKind.Clarification) && beat.AnswerBearing &&
            string.Equals(notice.Speech, Caissa.Core.Dialogue.DialogueClient.Sanitise(beat.Text, 600), StringComparison.Ordinal);
        var assistanceExposed = notice.AssistanceLevel != ZeroAssistanceLevel.None &&
            state.Node == ZeroLessonNode.AwaitAnswer;
        if (!feedbackExposed && !assistanceExposed) return;
        _lessonState = ZeroLessonController.AnswerExposed(state);
        if (feedbackExposed)
            SaveLessonCheckpoint(beat!.Kind == ZeroConceptBeatKind.Correction
                ? ZeroLessonNode.Correction : ZeroLessonNode.Partial, beat.BeatId);
        else SaveLessonCheckpoint();
    }

    /// <summary>
    /// Finalize the introduction only after the authored content actually
    /// completed. A scheduled, cancelled or failed delivery leaves the ledger
    /// untouched so the introduction can be retried.
    /// </summary>
    private void CompletePendingLesson(CharacterInteractionResult result)
    {
        if (_lessonStage != "introduction" ||
            _lessonState is not { } state ||
            _conceptLedger is null)
        {
            return;
        }

        var interaction = _lessonInteractionId;
        _lessonInteractionId = null;
        if (!result.Completed ||
            (interaction is not null &&
                !string.Equals(result.InteractionId, interaction, StringComparison.Ordinal)))
        {
            if (!result.Completed)
            {
                _lessonState = null;
                // The board moved on before this introduction finished. Re-queue
                // it: TryPlay is still gated by _lessonRequestInFlight here, so
                // the next channel-free retry delivers it at the new revision
                // instead of dropping the concept for the rest of the session.
                if (result.CancelledReason == "stale-board-revision")
                {
                    // The introduction was never exposed, so keep its budget
                    // reservation with the re-queued attempt.
                    _pendingConceptOpportunity = _activeCurriculumOpportunity;
                    _activeCurriculumOpportunity = null;
                    _pendingConceptIntroduction = state.ConceptId;
                    _ = TryPlayPendingConceptIntroductionAsync();
                    GD.Print(
                        $"authored-lesson: re-queued concept={state.ConceptId} " +
                        $"cancelled_at_revision={_boardRevision} " +
                        $"reason={result.CancelledReason}");
                }
            }

            return;
        }

        if (state.Node == ZeroLessonNode.IntroOffered)
        {
            state = ZeroLessonController.IntroExposed(state);
        }

        if (state.Node != ZeroLessonNode.IntroExposed)
        {
            return;
        }

        if (EducationDebugAvailable &&
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_ACCEPTANCE_HOLD") == "intro")
        {
            GD.Print(
                $"acceptance-hold: intro concept={state.ConceptId} " +
                $"checkpoint={_lessonCheckpointStore?.FilePath}");
            return;
        }

        _lessonState = ZeroLessonController.IntroCompleted(state);
        _unsolicitedLessonOpportunity = null;
        UpdateEducationControls();
        ClearLessonCheckpoint();
        try
        {
            var gameNumber = _conceptLedger.CompletedGames + 1;
            var eventId = $"lesson.intro:{result.InteractionId}";
            var record = _conceptLedger.RecordIntroduction(
                state.ConceptId,
                _matchId,
                eventId,
                gameNumber);
            if (string.Equals(record.IntroducedEventId, eventId, StringComparison.Ordinal))
            {
                RecordCurriculumDelivery();
                AppendLog("Teaching", $"Introduced {state.ConceptId}.");
                GD.Print(
                    $"authored-lesson: introduced concept={state.ConceptId} " +
                    $"game={gameNumber} interaction={result.InteractionId}");
            }
            else
            {
                // The profile already recorded this introduction, so the ledger
                // write was an idempotent no-op. Report a replay, never a new
                // introduction.
                GD.Print(
                    $"authored-lesson: replayed concept={state.ConceptId} " +
                    $"first_game={record.IntroducedGameNumber} " +
                    $"first_event={record.IntroducedEventId} " +
                    $"interaction={result.InteractionId}");
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"concept introduction ledger write failed: {error.Message}");
        }
    }

    /// <summary>
    /// Offer one due concept quiz at a natural session boundary. The question is
    /// authored; it is not a model-generated hint and does not expose a current
    /// move. The controller owns the offered/awaiting transition.
    /// </summary>
    private async Task MaybeStartDueConceptQuizAsync()
    {
        if (_conceptLedger is null ||
            _interactions is null ||
            _session is null ||
            _finished ||
            _introductionPlaying ||
            _lessonRequestInFlight ||
            _lessonStage is not null ||
            LessonIsActive ||
            _interactions.HasActive ||
            _interactions.QueueDepth > 0)
        {
            return;
        }

        var due = _conceptLedger.DueConcepts(1).FirstOrDefault();
        if (due is null)
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(due.ConceptId);
        var quiz = concept?.Beats.FirstOrDefault(beat =>
            beat.Kind == ZeroConceptBeatKind.Quiz);
        if (concept is null || !concept.IsActive || quiz is null)
        {
            return;
        }

        var reviewOpportunity = new ZeroEducationalOpportunity(
            $"opportunity:review:{concept.ConceptId}:{_matchId}:{_session.Ply}:" +
                $"{due.AttemptIds?.Count ?? 0}",
            _conceptLedger.PlayerProfileId,
            concept.ConceptId,
            $"ledger:due:{concept.ConceptId}",
            _matchId,
            _matchId,
            _session.Ply,
            _session.Ply,
            _session.Fen,
            due.RecallStatus == ZeroConceptRecallStatus.NeedsReinforcement
                ? ZeroOpportunityCategory.Reinforcement
                : ZeroOpportunityCategory.DueRetentionReview,
            due.AttemptIds is { Count: > 0 } ? due.AttemptIds : new[] { due.ConceptId },
            ZeroAssistanceLevel.None,
            PositionDependent: false,
            Retrospective: true,
            Severity: due.RecallStatus == ZeroConceptRecallStatus.NeedsReinforcement ? 3 : 1);
        var selectedReview = SelectCurriculumOpportunity(reviewOpportunity);
        if (selectedReview is null)
        {
            return;
        }

        var state = EnsureLessonState(concept);
        if (state is null)
        {
            return;
        }

        var questionId = $"quiz:{_matchId}:{_session.Ply}:{++_lessonSequence}";
        state = ZeroLessonController.BeginQuiz(state, questionId);
        _lessonState = state;
        _lessonInstanceId = $"lesson-quiz-{Guid.NewGuid():N}";
        _lessonQuizBeatId = quiz.BeatId;
        _lessonQuestionAssisted = false;
        _lessonAssistanceEventIds = Array.Empty<string>();
        _lessonDeliveredBeats.Clear();
        _lessonRequestInFlight = true;
        _lessonStage = "quiz";
        _lessonInteractionId = _lessonInstanceId;
        SaveLessonCheckpoint();
        try
        {
            var result = await _interactions.RequestAsync(BuildLessonRequest(
                concept,
                quiz,
                "quiz",
                _lessonInteractionId,
                requireRevision: false));
            if (result.Completed)
            {
                _lessonState = ZeroLessonController.QuizExposed(state);
                SetZeroBusy(false);
                _activeCurriculumOpportunity = selectedReview;
                _unsolicitedLessonOpportunity = selectedReview;
                RecordCurriculumDelivery();
                AppendZeroNotice(
                    "Answer in the chat box when you are ready. This one is practice, not a hint.");
                SaveLessonCheckpoint();
                if (EducationDebugAvailable &&
                    System.Environment.GetEnvironmentVariable("CAISSA_ZERO_ACCEPTANCE_HOLD") == "question")
                {
                    GD.Print(
                        $"acceptance-hold: question id={_lessonState.PendingQuestionId} " +
                        $"checkpoint={_lessonCheckpointStore?.FilePath}");
                }
            }
            else
            {
                _lessonState = state with
                {
                    Node = ZeroLessonNode.Complete,
                    PendingQuestionId = null,
                };
                _activeCurriculumOpportunity = null;
                _unsolicitedLessonOpportunity = null;
                ClearLessonCheckpoint();
            }
        }
        catch (Exception error)
        {
            _lessonState = state with
            {
                Node = ZeroLessonNode.Complete,
                PendingQuestionId = null,
            };
            _activeCurriculumOpportunity = null;
            _unsolicitedLessonOpportunity = null;
            ClearLessonCheckpoint();
            GD.PushWarning($"concept quiz failed: {error.Message}");
        }
        finally
        {
            _lessonRequestInFlight = false;
            _lessonStage = null;
        }
    }

    /// <summary>
    /// Grade a free-text quiz answer without asking the model to decide. The
    /// deterministic rubric owns the result, the shared lesson flow owns the
    /// transition, and the authored catalog owns the feedback words.
    /// </summary>
    private async Task SubmitLessonAnswerAsync(
        string answer,
        ZeroAnswerOrigin origin = ZeroAnswerOrigin.ProductionPlayer)
    {
        var text = (answer ?? string.Empty).Trim();
        if (_lessonAnswerInFlight ||
            !LessonAwaitingAnswer ||
            _lessonState is not { } state ||
            _conceptLedger is null ||
            text.Length == 0)
        {
            if (text.Length > 0)
            {
                GD.Print("authored-lesson: answer-rejected reason=not-awaiting");
            }

            return;
        }

        if (state.PendingQuestionId is null || _lessonQuizBeatId is null)
        {
            GD.Print("authored-lesson: answer-rejected reason=no-authored-question");
            return;
        }

        var concept = ZeroConceptCatalog.Get(state.ConceptId);
        if (concept is null ||
            state.ConceptRevision != concept.Revision ||
            !string.Equals(state.RubricVersion, concept.RubricVersion, StringComparison.Ordinal))
        {
            GD.Print("authored-lesson: answer-rejected reason=stale-catalog-revision");
            return;
        }

        _lessonAnswerInFlight = true;
        try
        {
            _zeroInput.Text = string.Empty;
            AppendZeroLine("You", text);
            if (origin == ZeroAnswerOrigin.ProductionPlayer) RememberPlayerText(_matchId, text);
            var grade = ZeroConceptGrader.Grade(concept, text);
            _lastEducationGrade = grade;
            var assistedLevel = _assistanceJournal?.AssistanceFor(
                _matchId, _session?.Ply ?? 0) ?? ZeroAssistanceLevel.None;
            var assisted = assistedLevel != ZeroAssistanceLevel.None ||
                _activeAssistanceLevel != ZeroAssistanceLevel.None;
            var assistanceIds = assistedLevel == ZeroAssistanceLevel.None
                ? Array.Empty<string>()
                : new[] { $"assistance:{assistedLevel}" };
            var reviewRecord = _conceptLedger.Get(concept.ConceptId);
            var reviewEligible = reviewRecord?.IntroducedAtUtc is not null &&
                _conceptLedger.CompletedGames >= reviewRecord.NextEligibleCompletedGames;
            var attemptId = $"lesson-attempt-{_matchId}-{++_lessonSequence}";
            var decision = ZeroLessonFlow.ApplyAnswer(
                state,
                concept,
                grade,
                assisted,
                reviewEligible: reviewEligible,
                attemptId);
            var attempt = new ZeroConceptAttempt(
                attemptId,
                concept.ConceptId,
                concept.Revision,
                concept.RubricVersion,
                _matchId,
                _conceptLedger.CompletedGames + 1,
                state.PendingQuestionId,
                ZeroLessonFlow.ToAttemptResult(grade.Result, assisted),
                ZeroConceptEvidenceMode.Deterministic,
                assisted,
                assistanceIds,
                PlayerProfileId: _conceptLedger.PlayerProfileId,
                SessionId: state.SessionId,
                LessonId: _lessonInstanceId ?? state.SessionId,
                InputOrigin: origin,
                EvidenceKind: ZeroConceptEvidenceKind.VerbalRecall,
                SubmittedAnswer: text,
                LessonTransition: decision.State.Node.ToString(),
                SatisfiedCriteria: grade.SatisfiedCriteria,
                MissingCriteria: grade.MissingCriteria,
                Contradictions: grade.Contradictions,
                IndependentRecallEligible: decision.IndependentAssessmentEligible);

            ZeroConceptRecord? record;
            try
            {
                record = _conceptLedger.RecordAttempt(concept, attempt);
            }
            catch (Exception error)
            {
                // Keep the controller awaiting the answer so a transient ledger
                // failure can be retried instead of silently dropping the attempt.
                GD.PushWarning(
                    $"concept attempt rejected origin={origin}: {error.Message}");
                return;
            }

            _lessonQuestionAssisted = assisted;
            _lessonAssistanceEventIds = assistanceIds;
            _lessonState = decision.State with
            {
                PendingFeedbackBeatId = decision.Beat?.BeatId,
            };
            UpdateEducationControls();
            // Persist the feedback boundary, not the already-applied terminal
            // node, so a crash before delivery replays the authored line instead
            // of awarding anything twice.
            var feedbackNode = grade.Result switch
            {
                ZeroConceptGradeResult.Correct => ZeroLessonNode.Confirmation,
                ZeroConceptGradeResult.Incorrect => ZeroLessonNode.Correction,
                _ => ZeroLessonNode.Partial,
            };
            SaveLessonCheckpoint(feedbackNode, decision.Beat?.BeatId);
            SetZeroBusy(true);
            if (EducationDebugAvailable &&
                System.Environment.GetEnvironmentVariable("CAISSA_ZERO_ACCEPTANCE_HOLD") == "feedback")
            {
                _autopilotHeld = true;
                GD.Print(
                    $"acceptance-hold: feedback concept={concept.ConceptId} " +
                    $"node={_lessonState.Node} attempt={attemptId} " +
                    $"checkpoint={_lessonCheckpointStore?.FilePath}");
                return;
            }

            try
            {
                if (decision.Beat is { } beat)
                {
                    await PlayAuthoredLessonBeatAsync(concept, beat, "feedback");
                    _lessonDeliveredBeats.Add(beat.BeatId);
                }
            }
            finally
            {
                SetZeroBusy(false);
            }

            _lessonState = _lessonState with { PendingFeedbackBeatId = null };
            SaveLessonCheckpoint();
            if (_lessonState.Node == ZeroLessonNode.Deferred &&
                string.Equals(
                    _lessonState.DeferredReason,
                    "clarification-limit",
                    StringComparison.Ordinal))
            {
                await MaybeOfferStructuredExerciseAsync(concept);
            }

            _ = TryPlayPendingConceptIntroductionAsync();
            AppendLog(
                "Teaching",
                $"{concept.Title}: {grade.Result}" +
                (!decision.IndependentAssessmentEligible ? " (practice)" : string.Empty));
            GD.Print(
                $"authored-lesson: answer concept={concept.ConceptId} result={grade.Result} " +
                $"assisted={assisted} status={record.RecallStatus} node={_lessonState.Node} " +
                $"independent={decision.AwardedIndependentCredit} attempt={attemptId} " +
                $"origin={origin} question={state.PendingQuestionId} profile={_conceptLedger.PlayerProfileId}");
        }
        finally
        {
            _lessonAnswerInFlight = false;
        }
    }

    /// <summary>
    /// Reconstruct a controller state from durable introduction evidence when the
    /// live state was lost or suspended. A suspended state resumes only if the
    /// concept revision and board position still match.
    /// </summary>
    private ZeroLessonState? EnsureLessonState(ZeroConceptDefinition concept)
    {
        var record = _conceptLedger?.Get(concept.ConceptId);
        if (record?.IntroducedAtUtc is null)
        {
            return null;
        }

        if (_lessonState is { } current &&
            string.Equals(current.ConceptId, concept.ConceptId, StringComparison.Ordinal))
        {
            if (current.Node == ZeroLessonNode.Suspended)
            {
                current = ZeroLessonController.Resume(
                    current,
                    RevalidateLesson(current),
                    _session?.Fen);
            }

            if (current.Node is ZeroLessonNode.Complete or
                ZeroLessonNode.ReviewDue or
                ZeroLessonNode.AwaitAnswer or
                ZeroLessonNode.ExerciseOffered or
                ZeroLessonNode.ExerciseAwaiting)
            {
                return current;
            }
        }

        var reconstructed = ZeroLessonController.Start(
            $"lesson-{_matchId}-{++_lessonSequence}",
            concept,
            _session?.Fen,
            record.IntroducedGameNumber);
        reconstructed = ZeroLessonController.IntroExposed(reconstructed);
        return ZeroLessonController.IntroCompleted(reconstructed);
    }

    /// <summary>A suspended lesson may resume only from the same evidence and board.</summary>
    private bool RevalidateLesson(ZeroLessonState state)
    {
        var record = _conceptLedger?.Get(state.ConceptId);
        return record?.IntroducedAtUtc is not null &&
            record.ConceptRevision <= state.ConceptRevision &&
            (_session is null ||
                state.PositionId is null ||
                string.Equals(state.PositionId, _session.Fen, StringComparison.Ordinal));
    }

    /// <summary>Suspend an in-flight lesson when the session that owned it ends.</summary>
    private void SuspendLiveLesson(string reason)
    {
        if (_lessonState is { Node: not (ZeroLessonNode.Complete or ZeroLessonNode.Closed or ZeroLessonNode.Suspended) })
        {
            _lessonState = ZeroLessonController.Suspend(_lessonState, reason);
            _unsolicitedLessonOpportunity = null;
            GD.Print(
                $"authored-lesson: suspended concept={_lessonState.ConceptId} " +
                $"node={_lessonState.Node} reason={reason}");
            SaveLessonCheckpoint();
        }

        _lessonInteractionId = null;
        _lessonStage = null;
        _lessonRequestInFlight = false;
    }

    private async Task<bool> PlayAuthoredLessonBeatAsync(
        ZeroConceptDefinition concept,
        ZeroConceptBeat beat,
        string stage)
    {
        if (_interactions is null)
        {
            return false;
        }

        var previousStage = _lessonStage;
        _lessonStage = stage;
        try
        {
            var result = await _interactions.RequestAsync(BuildLessonRequest(
                concept,
                beat,
                stage,
                $"lesson-{stage}-{Guid.NewGuid():N}",
                requireRevision: false));
            return result.Completed;
        }
        finally
        {
            _lessonStage = previousStage;
        }
    }

    private CharacterDialogueRequest BuildLessonRequest(
        ZeroConceptDefinition concept,
        ZeroConceptBeat beat,
        string stage,
        string interactionId,
        bool requireRevision)
    {
        _stageView?.SetCameraPov(StagePov.SeatedTrainer);
        return BuildInteractionRequest(
            DialogueTrigger.AuthoredReaction,
            CharacterQuestionKind.None,
            $"lesson:{concept.ConceptId}:{stage}",
            beat.Text,
            significant: true,
            requireRevision: requireRevision) with
        {
            InteractionId = interactionId,
            ProviderPreference = DialogueProviderPreference.Authored,
            ProviderContext = new AuthoredLessonContext(
                concept.ConceptId,
                beat,
                LessonClipDirectory),
            // Authored teaching is not a model reply and keeps its full line.
            MaxSpeechWords = 0,
            MaxSpeechCharacters = 600,
        };
    }
}
