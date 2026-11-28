namespace Caissa.Core.Zero;

/// <summary>Bounded educational dialogue nodes. The controller owns transitions.</summary>
public enum ZeroLessonNode
{
    Eligible,
    IntroOffered,
    IntroExposed,
    Complete,
    ReviewDue,
    QuizOffered,
    AwaitAnswer,
    ExerciseOffered,
    ExerciseAwaiting,
    Confirmation,
    Partial,
    Ambiguous,
    Incorrect,
    Correction,
    ReinforcementScheduled,
    Deferred,
    Suspended,
    Closed,
}

/// <summary>
/// Serializable lesson state. It contains no model session, engine pointer or
/// scene node; a resumed lesson revalidates its position and evidence separately.
/// </summary>
public sealed record ZeroLessonState(
    string SessionId,
    string ConceptId,
    int ConceptRevision,
    string RubricVersion,
    ZeroLessonNode Node,
    string? PendingQuestionId = null,
    string? AttemptId = null,
    IReadOnlyList<string>? ReturnStack = null,
    IReadOnlyList<string>? SatisfiedCriteria = null,
    IReadOnlyList<string>? AssistanceEventIds = null,
    string? PositionId = null,
    int? GameNumber = null,
    string? DeferredReason = null,
    int BranchDepth = 0,
    int ClarificationAttempts = 0,
    bool IndependentCredit = false,
    int ExerciseAttempts = 0,
    string? ActiveExerciseId = null,
    string? PendingFeedbackBeatId = null,
    bool RecallContaminated = false);

/// <summary>
/// Deterministic lesson controller. It permits only authored transitions, caps
/// clarification and branch depth, and keeps a return stack for a related
/// question followed by a return to the parent quiz.
/// </summary>
public static class ZeroLessonController
{
    public const int MaxBranchDepth = 3;
    public const int MaxClarifications = 2;

    /// <summary>
    /// A player may dismiss only a lesson that still has an interaction they
    /// could decline. Completed, deferred, suspended and closed lessons have
    /// already settled their evidence and must not be recorded as dismissals.
    /// </summary>
    public static bool AllowsPlayerDismissal(ZeroLessonState? state) =>
        state?.Node is
            ZeroLessonNode.IntroOffered or
            ZeroLessonNode.IntroExposed or
            ZeroLessonNode.QuizOffered or
            ZeroLessonNode.AwaitAnswer or
            ZeroLessonNode.ExerciseOffered or
            ZeroLessonNode.ExerciseAwaiting;

    public static ZeroLessonState Start(
        string sessionId,
        ZeroConceptDefinition concept,
        string? positionId = null,
        int? gameNumber = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(concept);
        if (!concept.IsActive) throw new InvalidOperationException("concept is not active");
        return new ZeroLessonState(
            sessionId,
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            ZeroLessonNode.IntroOffered,
            PositionId: positionId,
            GameNumber: gameNumber,
            ReturnStack: Array.Empty<string>());
    }

    public static ZeroLessonState IntroExposed(ZeroLessonState state) =>
        Transition(state, ZeroLessonNode.IntroOffered, ZeroLessonNode.IntroExposed);

    public static ZeroLessonState IntroCompleted(ZeroLessonState state) =>
        Transition(state, ZeroLessonNode.IntroExposed, ZeroLessonNode.Complete);

    public static ZeroLessonState BeginQuiz(ZeroLessonState state, string questionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(questionId);
        if (state.Node is not (ZeroLessonNode.Complete or ZeroLessonNode.ReviewDue))
        {
            throw new InvalidOperationException($"cannot begin a quiz from {state.Node}");
        }

        return state with
        {
            Node = ZeroLessonNode.QuizOffered,
            PendingQuestionId = questionId,
            AttemptId = null,
            ClarificationAttempts = 0,
            ExerciseAttempts = 0,
            ActiveExerciseId = null,
            PendingFeedbackBeatId = null,
            RecallContaminated = false,
        };
    }

    public static ZeroLessonState QuizExposed(ZeroLessonState state) =>
        Transition(state, ZeroLessonNode.QuizOffered, ZeroLessonNode.AwaitAnswer);

    public static ZeroLessonState Answer(
        ZeroLessonState state,
        ZeroConceptGradeResult grade,
        bool assisted,
        bool reviewEligible,
        string attemptId,
        IReadOnlyList<string>? satisfiedCriteria = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attemptId);
        if (state.Node != ZeroLessonNode.AwaitAnswer)
        {
            throw new InvalidOperationException($"cannot answer from {state.Node}");
        }

        return grade switch
        {
            ZeroConceptGradeResult.Correct => state with
            {
                Node = ZeroLessonNode.Confirmation,
                AttemptId = attemptId,
                // A correct answer after a clarification, branch or correction
                // is practice, not independent delayed recall.
                IndependentCredit =
                    !assisted && reviewEligible && !state.RecallContaminated,
                SatisfiedCriteria = satisfiedCriteria ?? Array.Empty<string>(),
                ClarificationAttempts = 0,
                PendingFeedbackBeatId = null,
            },
            ZeroConceptGradeResult.Partial => state with
            {
                Node = ZeroLessonNode.Partial,
                AttemptId = attemptId,
                ClarificationAttempts = state.ClarificationAttempts + 1,
                IndependentCredit = false,
            },
            ZeroConceptGradeResult.Incorrect => state with
            {
                Node = ZeroLessonNode.Correction,
                AttemptId = attemptId,
                ClarificationAttempts = state.ClarificationAttempts + 1,
                IndependentCredit = false,
            },
            _ => state with
            {
                Node = ZeroLessonNode.Ambiguous,
                AttemptId = attemptId,
                ClarificationAttempts = state.ClarificationAttempts + 1,
                IndependentCredit = false,
            },
        };
    }

    /// <summary>Continue a partial/ambiguous attempt, or close it after the cap.</summary>
    public static ZeroLessonState ContinueClarification(ZeroLessonState state)
    {
        if (state.Node is not (ZeroLessonNode.Partial or ZeroLessonNode.Ambiguous))
        {
            throw new InvalidOperationException($"cannot clarify from {state.Node}");
        }

        if (state.ClarificationAttempts >= MaxClarifications)
        {
            // Verbal clarification is exhausted. The caller may offer a
            // structured exercise; this node itself never grants credit.
            return state with
            {
                Node = ZeroLessonNode.Deferred,
                DeferredReason = "clarification-limit",
                IndependentCredit = false,
                AttemptId = null,
            };
        }

        return state with { Node = ZeroLessonNode.AwaitAnswer, AttemptId = null };
    }

    /// <summary>Offer the authored structured exercise after verbal clarification ends.</summary>
    public static ZeroLessonState OfferExercise(ZeroLessonState state, string exerciseId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exerciseId);
        if (state.Node is not (ZeroLessonNode.Deferred or ZeroLessonNode.Partial or ZeroLessonNode.Ambiguous))
        {
            throw new InvalidOperationException($"cannot offer an exercise from {state.Node}");
        }

        return state with
        {
            Node = ZeroLessonNode.ExerciseOffered,
            ActiveExerciseId = exerciseId,
            PendingQuestionId = exerciseId,
            PendingFeedbackBeatId = null,
            ExerciseAttempts = 0,
            AttemptId = null,
            IndependentCredit = false,
        };
    }

    public static ZeroLessonState ExerciseExposed(ZeroLessonState state) =>
        Transition(state, ZeroLessonNode.ExerciseOffered, ZeroLessonNode.ExerciseAwaiting);

    /// <summary>
    /// Apply one exercise result. A correct application completes the interaction
    /// but never becomes independent verbal recall; an incorrect application ends
    /// safely without rewriting mastery.
    /// </summary>
    public static ZeroLessonState ExerciseAnswered(
        ZeroLessonState state,
        bool correct,
        string attemptId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attemptId);
        if (state.Node != ZeroLessonNode.ExerciseAwaiting)
        {
            throw new InvalidOperationException($"cannot answer an exercise from {state.Node}");
        }

        return correct
            ? state with
            {
                Node = ZeroLessonNode.Complete,
                AttemptId = attemptId,
                ExerciseAttempts = state.ExerciseAttempts + 1,
                IndependentCredit = false,
                RecallContaminated = true,
                PendingFeedbackBeatId = null,
            }
            : state with
            {
                Node = ZeroLessonNode.Deferred,
                DeferredReason = "exercise-incorrect",
                AttemptId = attemptId,
                ExerciseAttempts = state.ExerciseAttempts + 1,
                IndependentCredit = false,
                RecallContaminated = true,
                PendingFeedbackBeatId = null,
            };
    }

    /// <summary>Cancel an exercise without recording an independent success.</summary>
    public static ZeroLessonState CancelExercise(ZeroLessonState state, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (state.Node is not (ZeroLessonNode.ExerciseOffered or ZeroLessonNode.ExerciseAwaiting))
        {
            throw new InvalidOperationException($"cannot cancel an exercise from {state.Node}");
        }

        return state with
        {
            Node = ZeroLessonNode.Deferred,
            DeferredReason = reason,
            IndependentCredit = false,
        };
    }

    public static ZeroLessonState Corrected(ZeroLessonState state) =>
        Transition(state, ZeroLessonNode.Correction, ZeroLessonNode.ReinforcementScheduled);

    public static ZeroLessonState Confirmed(ZeroLessonState state) =>
        Transition(state, ZeroLessonNode.Confirmation, ZeroLessonNode.Complete);

    public static ZeroLessonState Suspend(ZeroLessonState state, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (state.Node is ZeroLessonNode.Complete or
            ZeroLessonNode.Closed or
            ZeroLessonNode.Suspended)
        {
            return state;
        }

        return state with
        {
            Node = ZeroLessonNode.Suspended,
            DeferredReason = reason,
            ReturnStack = (state.ReturnStack ?? Array.Empty<string>())
                .Append(EncodeReturn(state))
                .ToArray(),
        };
    }

    public static ZeroLessonState Resume(
        ZeroLessonState state,
        bool revalidated,
        string? positionId = null)
    {
        if (state.Node != ZeroLessonNode.Suspended)
        {
            throw new InvalidOperationException($"cannot resume from {state.Node}");
        }

        if (!revalidated)
        {
            return state with
            {
                Node = ZeroLessonNode.Closed,
                DeferredReason = "evidence-or-position-not-revalidated",
            };
        }

        var stack = state.ReturnStack ?? Array.Empty<string>();
        if (stack.Count == 0)
        {
            return state with { Node = ZeroLessonNode.Closed, DeferredReason = "no-return-node" };
        }

        if (!TryDecodeReturn(stack[^1], out var previous, out var question) ||
            previous is ZeroLessonNode.Suspended or ZeroLessonNode.Closed)
        {
            return state with { Node = ZeroLessonNode.Closed, DeferredReason = "invalid-return-node" };
        }

        return state with
        {
            Node = previous,
            PendingQuestionId = question ?? state.PendingQuestionId,
            ReturnStack = stack.Take(stack.Count - 1).ToArray(),
            PositionId = positionId ?? state.PositionId,
            DeferredReason = null,
        };
    }

    /// <summary>Branch to a related question while retaining the parent question.</summary>
    public static ZeroLessonState Branch(
        ZeroLessonState state,
        string relatedQuestionId,
        string? positionId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relatedQuestionId);
        if (state.Node is ZeroLessonNode.Closed or ZeroLessonNode.Complete or
            ZeroLessonNode.Deferred)
        {
            throw new InvalidOperationException($"cannot branch from {state.Node}");
        }

        if (state.BranchDepth >= MaxBranchDepth)
        {
            return state with { Node = ZeroLessonNode.Deferred, DeferredReason = "branch-depth-cap" };
        }

        return state with
        {
            Node = ZeroLessonNode.AwaitAnswer,
            PendingQuestionId = relatedQuestionId,
            ReturnStack = (state.ReturnStack ?? Array.Empty<string>())
                .Append(EncodeReturn(state))
                .ToArray(),
            BranchDepth = state.BranchDepth + 1,
            AttemptId = null,
            PositionId = positionId ?? state.PositionId,
            IndependentCredit = false,
        };
    }

    /// <summary>Record material answer exposure in an active assessment; queued content alone is not exposure.</summary>
    public static ZeroLessonState AnswerExposed(ZeroLessonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state with { RecallContaminated = true, IndependentCredit = false };
    }

    /// <summary>Return to the immediately preceding question after a branch.</summary>
    public static ZeroLessonState Return(ZeroLessonState state)
    {
        var stack = state.ReturnStack ?? Array.Empty<string>();
        if (stack.Count == 0 || state.BranchDepth <= 0)
        {
            throw new InvalidOperationException("no branch to return from");
        }

        if (!TryDecodeReturn(stack[^1], out var previous, out var question))
        {
            throw new InvalidOperationException("return stack contains an unknown node");
        }

        return state with
        {
            Node = previous,
            ReturnStack = stack.Take(stack.Count - 1).ToArray(),
            BranchDepth = state.BranchDepth - 1,
            PendingQuestionId = question,
            AttemptId = null,
        };
    }

    public static ZeroLessonState Skip(ZeroLessonState state)
    {
        if (state.Node is ZeroLessonNode.Complete or ZeroLessonNode.Closed)
        {
            return state;
        }

        return state with
        {
            Node = ZeroLessonNode.Deferred,
            DeferredReason = "player-skipped",
            IndependentCredit = false,
        };
    }

    private static ZeroLessonState Transition(
        ZeroLessonState state,
        ZeroLessonNode expected,
        ZeroLessonNode next)
    {
        if (state.Node != expected)
        {
            throw new InvalidOperationException($"expected {expected}, got {state.Node}");
        }

        return state with { Node = next };
    }

    /// <summary>Persist both the node and its question across a suspend/branch.</summary>
    private static string EncodeReturn(ZeroLessonState state) =>
        $"{state.Node}|{state.PendingQuestionId ?? string.Empty}";

    private static bool TryDecodeReturn(
        string encoded,
        out ZeroLessonNode node,
        out string? question)
    {
        node = default;
        question = null;
        var separator = encoded.IndexOf('|');
        var name = separator < 0 ? encoded : encoded[..separator];
        if (!Enum.TryParse(name, ignoreCase: false, out node))
        {
            return false;
        }

        if (separator >= 0)
        {
            var rest = encoded[(separator + 1)..];
            question = rest.Length == 0 ? null : rest;
        }

        return true;
    }
}

/// <summary>The one permitted outcome of applying a grade to a live lesson.</summary>
public sealed record ZeroLessonDecision(
    ZeroLessonState State,
    ZeroConceptBeat? Beat,
    bool AwaitingAnswer,
    bool AwardedIndependentCredit,
    bool IndependentAssessmentEligible);

/// <summary>
/// Shared deterministic lesson flow. The live UI and the headless acceptance path
/// both call this, so beat selection and controller transitions cannot diverge.
/// </summary>
public static class ZeroLessonFlow
{
    public static ZeroLessonDecision ApplyAnswer(
        ZeroLessonState state,
        ZeroConceptDefinition concept,
        ZeroConceptGrade grade,
        bool assisted,
        bool reviewEligible,
        string attemptId)
    {
        ArgumentNullException.ThrowIfNull(concept);
        ArgumentNullException.ThrowIfNull(grade);
        var independentAssessment = !assisted && reviewEligible && !state.RecallContaminated;
        var next = ZeroLessonController.Answer(
            state,
            grade.Result,
            assisted,
            reviewEligible,
            attemptId,
            grade.SatisfiedCriteria);
        next = grade.Result switch
        {
            ZeroConceptGradeResult.Correct => ZeroLessonController.Confirmed(next),
            ZeroConceptGradeResult.Incorrect => ZeroLessonController.Corrected(next),
            _ => ZeroLessonController.ContinueClarification(next),
        };
        return new ZeroLessonDecision(
            next,
            ZeroConceptCatalog.SelectBeat(concept, grade.Result,
                grade.Result == ZeroConceptGradeResult.Correct && !next.IndependentCredit),
            next.Node == ZeroLessonNode.AwaitAnswer,
            next.IndependentCredit,
            independentAssessment);
    }

    /// <summary>Map the rubric result to the ledger's attempt vocabulary.</summary>
    public static ZeroConceptAttemptResult ToAttemptResult(
        ZeroConceptGradeResult grade,
        bool assisted) =>
        assisted && grade == ZeroConceptGradeResult.Correct
            ? ZeroConceptAttemptResult.Assisted
            : grade switch
            {
                ZeroConceptGradeResult.Correct => ZeroConceptAttemptResult.Correct,
                ZeroConceptGradeResult.Partial => ZeroConceptAttemptResult.Partial,
                ZeroConceptGradeResult.Incorrect => ZeroConceptAttemptResult.Incorrect,
                _ => ZeroConceptAttemptResult.Ambiguous,
            };
}
