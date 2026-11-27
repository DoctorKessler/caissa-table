using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Phase 5.2 verification evidence. These tests use only durable records and
/// deterministic controls; they never require a model, a voice service or a
/// scene tree. They distinguish the six requested evidence histories from the
/// pacing gates that keep teaching conversational rather than intrusive.
/// </summary>
public sealed class Phase52VerificationTests
{
    private const string Profile = "phase-5-2-verification";
    private static readonly DateTimeOffset Now =
        new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Repeated_independent_application_reduces_basic_instruction_priority()
    {
        var record = new ZeroConceptRecord(ZeroConceptCatalog.Castling.ConceptId, 1);
        var attempts = new[]
        {
            Application(ZeroConceptCatalog.Castling, 1, correct: true),
            Application(ZeroConceptCatalog.Castling, 2, correct: true),
        };
        var knowledge = ZeroConceptKnowledge.From(record, attempts);
        Assert.Equal(2, knowledge.IndependentApplicationSuccesses);
        Assert.False(knowledge.Retention);

        var castling = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "repeated-castling");
        var fork = Opportunity(
            ZeroConceptCatalog.Fork.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "new-fork");
        var decision = Select(
            new[] { castling, fork },
            Context(
                knowledge: new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = record,
                },
                evidence: new Dictionary<string, ZeroConceptKnowledge>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = knowledge,
                }));

        Assert.Equal(ZeroConceptCatalog.Fork.ConceptId, decision.Selected!.ConceptId);
        Assert.Equal(
            10,
            decision.Candidates.Single(item =>
                item.Opportunity.ConceptId == ZeroConceptCatalog.Castling.ConceptId).Priority);
        Assert.Null(record.IntroducedAtUtc);
        Assert.Null(record.LastQualifiedRecallAtUtc);
    }

    [Fact]
    public void Successful_application_with_weak_verbal_recall_does_not_invent_recall()
    {
        var record = new ZeroConceptRecord(ZeroConceptCatalog.Fork.ConceptId, 1);
        var attempts = new[]
        {
            Application(ZeroConceptCatalog.Fork, 1, correct: true),
            Verbal(ZeroConceptCatalog.Fork, 1, ZeroConceptAttemptResult.Ambiguous),
        };
        var knowledge = ZeroConceptKnowledge.From(record, attempts);

        Assert.Equal(1, knowledge.ApplicationSuccesses);
        Assert.Equal(1, knowledge.AmbiguousVerbalAnswers);
        Assert.False(knowledge.Retention);
        Assert.False(knowledge.DeclarativeUnderstanding);

        var decision = Select(
            new[]
            {
                Opportunity(
                    ZeroConceptCatalog.Fork.ConceptId,
                    ZeroOpportunityCategory.FirstExposure,
                    "weak-recall-fork"),
            },
            Context(
                knowledge: new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = record,
                },
                evidence: new Dictionary<string, ZeroConceptKnowledge>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = knowledge,
                }));

        Assert.Equal(ZeroConceptCatalog.Fork.ConceptId, decision.Selected!.ConceptId);
        Assert.Null(record.IntroducedAtUtc);
        Assert.Null(record.LastQualifiedRecallAtUtc);
    }

    [Fact]
    public void Correct_verbal_recall_with_application_difficulty_prioritizes_practice()
    {
        var record = new ZeroConceptRecord(ZeroConceptCatalog.Castling.ConceptId, 1)
        {
            IntroducedAtUtc = Now.ToString("O"),
            LastQualifiedRecallAtUtc = Now.ToString("O"),
            RecallStatus = ZeroConceptRecallStatus.RecallDemonstrated,
        };
        var attempts = new[]
        {
            Verbal(ZeroConceptCatalog.Castling, 1, ZeroConceptAttemptResult.Correct),
            Application(ZeroConceptCatalog.Castling, 2, correct: false),
            Application(ZeroConceptCatalog.Castling, 3, correct: false),
        };
        var knowledge = ZeroConceptKnowledge.From(record, attempts);

        Assert.True(knowledge.Retention);
        Assert.Equal(2, knowledge.IndependentApplicationFailures);

        var basic = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "redundant-castling-intro");
        var practice = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.StructuredExerciseRecommendation,
            "castling-practice");
        var decision = Select(
            new[] { basic, practice },
            Context(
                knowledge: new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = record,
                },
                evidence: new Dictionary<string, ZeroConceptKnowledge>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = knowledge,
                }));

        Assert.Equal(ZeroOpportunityCategory.StructuredExerciseRecommendation,
            decision.Selected!.Category);
        Assert.Contains(
            decision.Candidates,
            item => item.Opportunity.OpportunityId == basic.OpportunityId &&
                item.Status == ZeroOpportunityStatus.Rejected &&
                item.Reason == "already-introduced");
        Assert.Equal(Now.ToString("O"), record.LastQualifiedRecallAtUtc);
    }

    [Fact]
    public void Failed_retention_produces_reinforcement_without_erasing_history()
    {
        var qualifiedAt = Now.AddDays(-1).ToString("O");
        var record = new ZeroConceptRecord(ZeroConceptCatalog.Castling.ConceptId, 1)
        {
            IntroducedAtUtc = Now.AddDays(-2).ToString("O"),
            LastQualifiedRecallAtUtc = qualifiedAt,
            RecallStatus = ZeroConceptRecallStatus.NeedsReinforcement,
            ReinforcementCount = 1,
        };
        var attempts = new[]
        {
            Verbal(ZeroConceptCatalog.Castling, 1, ZeroConceptAttemptResult.Correct),
            Verbal(ZeroConceptCatalog.Castling, 2, ZeroConceptAttemptResult.Incorrect),
        };
        var knowledge = ZeroConceptKnowledge.From(record, attempts);
        Assert.True(knowledge.Retention);
        Assert.True(knowledge.ReinforcementNeeded);

        var reinforcement = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.Reinforcement,
            "castling-reinforcement");
        var newConcept = Opportunity(
            ZeroConceptCatalog.Fork.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "new-fork-after-failure");
        var decision = Select(
            new[] { reinforcement, newConcept },
            Context(
                knowledge: new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = record,
                },
                evidence: new Dictionary<string, ZeroConceptKnowledge>(StringComparer.Ordinal)
                {
                    [record.ConceptId] = knowledge,
                }));

        Assert.Equal(ZeroOpportunityCategory.Reinforcement, decision.Selected!.Category);
        Assert.Equal(70, decision.SelectedCandidate!.Priority);
        Assert.Equal(qualifiedAt, record.LastQualifiedRecallAtUtc);
    }

    [Fact]
    public void Dismissal_context_suppresses_unsolicited_teaching()
    {
        var decision = Select(
            new[]
            {
                Opportunity(
                    ZeroConceptCatalog.Fork.ConceptId,
                    ZeroOpportunityCategory.FirstExposure,
                    "dismissed-fork"),
            },
            Context(dismissed: true));

        Assert.Null(decision.Selected);
        Assert.Contains(
            decision.Candidates,
            item => item.Reason == "recently-dismissed");
    }

    [Fact]
    public void Inconclusive_tactical_evidence_produces_no_unsupported_assessment()
    {
        var session = new GameSession("8/3q1k2/5p2/8/2N5/8/8/4K3 w - - 0 1");
        var move = session.ApplyUci("c4e5");
        var observation = ZeroConceptObservationEngine.DetectFork(
            "game-1",
            "session-1",
            move.Ply,
            move.Ply,
            session.Fen,
            move,
            session.LegalUciMoves);
        Assert.Null(observation);

        var assessment = ZeroAssessmentBuilder.Build(
            "session-1",
            move.Ply,
            Array.Empty<ZeroObservation>());
        Assert.Equal(0, assessment.OpportunityCount);
        Assert.False(assessment.SufficientEvidence);
        Assert.Empty(assessment.ObservedStrengths);
        Assert.Empty(assessment.ObservedWeaknesses);
        Assert.Contains("insufficient", assessment.ToSummaryText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Move_cooldown_is_independent_of_real_time_cooldown()
    {
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(MinPlayerMovesBetween: 3, MinSecondsBetween: 45),
            () => Now);
        var first = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "move-first");
        pacing.RecordDelivered(first, 4);

        var next = Opportunity(
            ZeroConceptCatalog.Fork.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "move-next");
        Assert.Equal(
            "move-cooldown",
            pacing.Evaluate(next, Context(playerMove: 5, now: Now.AddSeconds(60))).Reason);
        Assert.Equal(
            "pacing-eligible",
            pacing.Evaluate(next, Context(playerMove: 7, now: Now.AddSeconds(60))).Reason);
    }

    [Fact]
    public void Real_time_cooldown_is_independent_of_move_cooldown()
    {
        var clock = Now;
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(MinPlayerMovesBetween: 3, MinSecondsBetween: 45),
            () => clock);
        var first = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "time-first");
        pacing.RecordDelivered(first, 4);
        var next = Opportunity(
            ZeroConceptCatalog.Fork.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "time-next");

        clock = Now.AddSeconds(1);
        Assert.Equal(
            "time-cooldown",
            pacing.Evaluate(next, Context(playerMove: 8, now: clock)).Reason);
        clock = Now.AddSeconds(45);
        Assert.Equal(
            "pacing-eligible",
            pacing.Evaluate(next, Context(playerMove: 8, now: clock)).Reason);
    }

    [Fact]
    public void Introduction_and_retention_budgets_are_separate()
    {
        var introduction = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "budget-intro");
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(
                IntroductionsPerGame: 1,
                RetentionQuizzesPerGame: 1,
                MinPlayerMovesBetween: 0,
                MinSecondsBetween: 0),
            () => Now);
        pacing.RecordDelivered(introduction, 1);

        Assert.Equal(
            "introduction-budget",
            pacing.Evaluate(
                Opportunity(
                    ZeroConceptCatalog.Fork.ConceptId,
                    ZeroOpportunityCategory.FirstExposure,
                    "budget-intro-second"),
                Context(playerMove: 8)).Reason);

        var retention = Opportunity(
            ZeroConceptCatalog.HangingPiece.ConceptId,
            ZeroOpportunityCategory.Reinforcement,
            "budget-retention");
        pacing.RecordDelivered(retention, 2);
        Assert.Equal(
            "retention-budget",
            pacing.Evaluate(
                Opportunity(
                    ZeroConceptCatalog.HangingPiece.ConceptId,
                    ZeroOpportunityCategory.DueRetentionReview,
                    "budget-retention-second"),
                Context(playerMove: 8)).Reason);
    }

    [Fact]
    public void Queue_capacity_defers_without_consuming_delivery()
    {
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(MaxQueuedUnsolicited: 2, MinPlayerMovesBetween: 0, MinSecondsBetween: 0),
            () => Now);
        Assert.True(pacing.TryEnqueue());
        Assert.True(pacing.TryEnqueue());
        Assert.False(pacing.TryEnqueue());
        Assert.Equal(2, pacing.QueuedUnsolicited);

        var opportunity = Opportunity(
            ZeroConceptCatalog.Fork.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "queue-full");
        var result = pacing.Evaluate(opportunity, Context(queued: 2));
        Assert.False(result.Allowed);
        Assert.Equal("unsolicited-queue-full", result.Reason);
        Assert.Equal(0, pacing.IntroductionsThisGame);
    }

    [Fact]
    public void Same_concept_cooldown_does_not_block_a_different_concept()
    {
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(
                MinPlayerMovesBetween: 0,
                MinSecondsBetween: 0,
                SameConceptCooldownMoves: 4),
            () => Now);
        var castling = Opportunity(
            ZeroConceptCatalog.Castling.ConceptId,
            ZeroOpportunityCategory.FirstExposure,
            "same-castling");
        pacing.RecordDelivered(castling, 4);

        Assert.Equal(
            "pacing-eligible",
            pacing.Evaluate(
                Opportunity(
                    ZeroConceptCatalog.Fork.ConceptId,
                    ZeroOpportunityCategory.FirstExposure,
                    "different-fork"),
                Context(playerMove: 4)).Reason);
        Assert.Equal(
            "same-concept-cooldown",
            pacing.Evaluate(castling, Context(playerMove: 5)).Reason);
        Assert.Equal(
            "pacing-eligible",
            pacing.Evaluate(castling, Context(playerMove: 8)).Reason);
    }

    [Fact]
    public void Reduced_and_requested_only_modes_suppress_only_unsolicited_teaching()
    {
        var reduced = new ZeroEducationalPacing(
            new ZeroCoachingSettings(ZeroCoachingMode.Reduced));
        Assert.Equal(
            "reduced-coaching-mode",
            reduced.Evaluate(
                Opportunity(
                    ZeroConceptCatalog.Fork.ConceptId,
                    ZeroOpportunityCategory.FirstExposure,
                    "reduced-fork"),
                Context()).Reason);
        Assert.Equal(
            "reduced-coaching-mode",
            reduced.Evaluate(
                Opportunity(
                    ZeroConceptCatalog.Castling.ConceptId,
                    ZeroOpportunityCategory.ImmediateSpecialRule,
                    "reduced-castling"),
                Context()).Reason);
        Assert.True(reduced.Evaluate(
            Opportunity(
                ZeroConceptCatalog.Fork.ConceptId,
                ZeroOpportunityCategory.Reinforcement,
                "reduced-reinforcement"),
            Context()).Allowed);

        var requestedOnly = new ZeroEducationalPacing(
            new ZeroCoachingSettings(ZeroCoachingMode.RequestedOnly));
        Assert.Equal(
            "requested-only-mode",
            requestedOnly.Evaluate(
                Opportunity(
                    ZeroConceptCatalog.Fork.ConceptId,
                    ZeroOpportunityCategory.FirstExposure,
                    "requested-only-fork"),
                Context()).Reason);
        Assert.True(requestedOnly.Evaluate(
            Opportunity(
                ZeroConceptCatalog.Fork.ConceptId,
                ZeroOpportunityCategory.ExplicitRequest,
                "requested-only-explicit",
                explicitRequest: true),
            Context()).Allowed);
    }

    [Fact]
    public void Explicit_request_is_allowed_after_all_unsolicited_budgets_are_exhausted()
    {
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(
                IntroductionsPerGame: 0,
                RetentionQuizzesPerGame: 0,
                MinPlayerMovesBetween: 100,
                MinSecondsBetween: 100,
                MaxQueuedUnsolicited: 1),
            () => Now);
        pacing.RecordDelivered(
            Opportunity(
                ZeroConceptCatalog.Castling.ConceptId,
                ZeroOpportunityCategory.FirstExposure,
                "exhausted-intro"),
            1);

        var explicitRequest = Opportunity(
            ZeroConceptCatalog.Fork.ConceptId,
            ZeroOpportunityCategory.ExplicitRequest,
            "explicit-after-budgets",
            explicitRequest: true);
        var result = pacing.Evaluate(explicitRequest, Context(playerMove: 2, queued: 1));
        Assert.True(result.Allowed);
        Assert.Equal("explicit-request", result.Reason);
        pacing.RecordDelivered(explicitRequest, 2);
        Assert.Equal(1, pacing.IntroductionsThisGame);
        Assert.Equal(0, pacing.RetentionThisGame);
    }

    [Fact]
    public void Cancellation_does_not_consume_an_introduction_or_retention_budget()
    {
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(
                IntroductionsPerGame: 1,
                RetentionQuizzesPerGame: 1,
                MinPlayerMovesBetween: 0,
                MinSecondsBetween: 0),
            () => Now);
        Assert.True(pacing.TryEnqueue());
        pacing.RemoveQueued();

        Assert.Equal(0, pacing.QueuedUnsolicited);
        Assert.Equal(0, pacing.IntroductionsThisGame);
        Assert.Equal(0, pacing.RetentionThisGame);
        Assert.Null(pacing.LastDeliveryAt);
        Assert.True(pacing.Evaluate(
            Opportunity(
                ZeroConceptCatalog.Castling.ConceptId,
                ZeroOpportunityCategory.FirstExposure,
                "cancel-safe"),
            Context()).Allowed);
    }

    private static ZeroCurriculumDecision Select(
        IEnumerable<ZeroEducationalOpportunity> opportunities,
        ZeroCurriculumContext context) =>
        ZeroCurriculumSelector.Select(
            opportunities,
            context,
            new ZeroEducationalPacing(
                new ZeroCoachingSettings(MinPlayerMovesBetween: 0, MinSecondsBetween: 0),
                () => context.Now));

    private static ZeroEducationalOpportunity Opportunity(
        string conceptId,
        ZeroOpportunityCategory category,
        string opportunityId,
        bool explicitRequest = false) =>
        new(
            opportunityId,
            Profile,
            conceptId,
            "observation-1",
            "game-1",
            "session-1",
            4,
            4,
            ZeroConceptCatalog.Get(conceptId)?.FixtureFen,
            category,
            new[] { "evidence-1" },
            ExplicitRequest: explicitRequest);

    private static ZeroCurriculumContext Context(
        int playerMove = 4,
        DateTimeOffset? now = null,
        int queued = 0,
        bool dismissed = false,
        IReadOnlyDictionary<string, ZeroConceptRecord>? knowledge = null,
        IReadOnlyDictionary<string, ZeroConceptKnowledge>? evidence = null) =>
        new(
            Profile,
            "8/8/8/8/8/8/8/4K2k w - - 0 1",
            4,
            playerMove,
            now ?? Now,
            ZeroAssistanceLevel.None,
            StrictAssessmentOrCompetitive: false,
            ChannelAvailable: true,
            PromotionOpen: false,
            HigherPriorityInteractionActive: false,
            PlayerRecentlyDismissed: dismissed,
            UnderTimePressure: false,
            SameConceptRecentlyExplained: false,
            QueuedUnsolicited: queued,
            new ZeroCoachingSettings(),
            knowledge ?? new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            evidence);

    private static ZeroConceptAttempt Application(
        ZeroConceptDefinition concept,
        int gameNumber,
        bool correct) =>
        new(
            $"application-{concept.ConceptId}-{gameNumber}-{correct}",
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            $"game-{gameNumber}",
            gameNumber,
            "application-question",
            correct ? ZeroConceptAttemptResult.Correct : ZeroConceptAttemptResult.Incorrect,
            ZeroConceptEvidenceMode.ObservedGameplay,
            false,
            PlayerProfileId: Profile,
            SessionId: "session-1",
            LessonId: "gameplay-observation",
            InputOrigin: ZeroAnswerOrigin.ProductionPlayer,
            EvidenceKind: ZeroConceptEvidenceKind.Application,
            SubmittedAnswer: "verified move",
            LessonTransition: "observed",
            ApplicationContext: ZeroApplicationContext.NaturalGameplay);

    private static ZeroConceptAttempt Verbal(
        ZeroConceptDefinition concept,
        int gameNumber,
        ZeroConceptAttemptResult result) =>
        new(
            $"verbal-{concept.ConceptId}-{gameNumber}-{result}",
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            $"game-{gameNumber}",
            gameNumber,
            "verbal-question",
            result,
            ZeroConceptEvidenceMode.Deterministic,
            false,
            PlayerProfileId: Profile,
            SessionId: "session-1",
            LessonId: "lesson-1",
            InputOrigin: ZeroAnswerOrigin.ProductionPlayer,
            EvidenceKind: ZeroConceptEvidenceKind.VerbalRecall,
            SubmittedAnswer: "answer",
            LessonTransition: "quiz");
}
