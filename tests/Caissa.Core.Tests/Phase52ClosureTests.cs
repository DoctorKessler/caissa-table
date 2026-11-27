using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Phase 5.2 closure: production practical-reinforcement evidence and bounded
/// dismissal adaptation. The tests use only durable records, an injected clock
/// and disposable files; no model, scene or live profile participates.
/// </summary>
public sealed class Phase52ClosureTests
{
    private const string Profile = "phase-5-2-closure";
    private static readonly DateTimeOffset Now =
        new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly Func<DateTimeOffset> Clock = () => Now;

    [Fact]
    public void Dismiss_control_is_available_only_for_an_interactive_lesson()
    {
        var concept = ZeroConceptCatalog.Castling;
        var state = ZeroLessonController.Start("dismissal-state", concept);
        var complete = ZeroLessonController.IntroCompleted(
            ZeroLessonController.IntroExposed(state));
        var deferred = ZeroLessonController.Skip(state);

        Assert.True(ZeroLessonController.AllowsPlayerDismissal(state));
        Assert.True(ZeroLessonController.AllowsPlayerDismissal(
            state with { Node = ZeroLessonNode.AwaitAnswer }));
        Assert.True(ZeroLessonController.AllowsPlayerDismissal(
            state with { Node = ZeroLessonNode.ExerciseAwaiting }));
        Assert.Equal(ZeroLessonNode.Complete, complete.Node);
        Assert.Equal(ZeroLessonNode.Deferred, deferred.Node);
        Assert.False(ZeroLessonController.AllowsPlayerDismissal(complete));
        Assert.False(ZeroLessonController.AllowsPlayerDismissal(deferred));
        Assert.False(ZeroLessonController.AllowsPlayerDismissal(
            state with { Node = ZeroLessonNode.ReinforcementScheduled }));
        Assert.False(ZeroLessonController.AllowsPlayerDismissal(
            state with { Node = ZeroLessonNode.Closed }));
        Assert.False(ZeroLessonController.AllowsPlayerDismissal(null));
    }

    [Fact]
    public void Practical_recommendation_requires_introduced_recall_and_two_games()
    {
        var concept = ZeroConceptCatalog.Castling;
        var record = IntroducedRecallRecord(concept);
        var assessment = ZeroPracticalReinforcement.Evaluate(
            concept,
            record,
            new[]
            {
                Failure(concept, "castling.exercise.kingside", "game-1", 1, "failure-1"),
                Failure(concept, "castling.exercise.kingside", "game-2", 2, "failure-2"),
            });

        Assert.True(assessment.Eligible);
        Assert.Equal("qualified-application-difficulty", assessment.Reason);
        Assert.Equal("castling.exercise.kingside", assessment.ExerciseId);
        Assert.Equal(2, assessment.QualifyingFailures.Count);
        Assert.NotNull(assessment.RecommendationId);
        Assert.Equal("game-1", record.IntroducedGameId);
        Assert.Equal("game-1", record.LastQualifiedRecallGameId);
    }

    [Fact]
    public void Practical_recommendation_does_not_count_unqualified_evidence()
    {
        var concept = ZeroConceptCatalog.Castling;
        var record = IntroducedRecallRecord(concept);
        var failures = new[]
        {
            Failure(concept, "castling.exercise.kingside", "game-1", 1, "assisted",
                assisted: true),
            Failure(concept, "castling.exercise.kingside", "game-1", 1, "same-game",
                evidenceKind: ZeroConceptEvidenceKind.Recognition),
            Failure(concept, "castling.exercise.kingside", "game-2", 2, "partial",
                result: ZeroConceptAttemptResult.Partial),
            Failure(concept, "castling.exercise.unknown", "game-3", 3, "unregistered"),
        };
        var assessment = ZeroPracticalReinforcement.Evaluate(concept, record, failures);

        Assert.False(assessment.Eligible);
        Assert.Equal("insufficient-application-failures", assessment.Reason);
        Assert.Null(assessment.ExerciseId);
    }

    [Fact]
    public void Practical_recommendation_requires_distinct_games_and_the_failed_exercise()
    {
        var concept = ZeroConceptCatalog.Castling;
        var record = IntroducedRecallRecord(concept);
        var sameGame = ZeroPracticalReinforcement.Evaluate(
            concept,
            record,
            new[]
            {
                Failure(concept, "castling.exercise.kingside", "game-1", 1, "one"),
                Failure(concept, "castling.exercise.kingside", "game-1", 1, "two"),
            });
        Assert.False(sameGame.Eligible);
        Assert.Equal("insufficient-distinct-games", sameGame.Reason);

        var unknownExercise = ZeroPracticalReinforcement.Evaluate(
            concept,
            record,
            new[]
            {
                Failure(concept, "castling.exercise.unknown", "game-1", 1, "one"),
                Failure(concept, "castling.exercise.unknown", "game-2", 2, "two"),
            });
        Assert.False(unknownExercise.Eligible);
        Assert.Equal("no-addressing-application-exercise", unknownExercise.Reason);

        var differentExercises = ZeroPracticalReinforcement.Evaluate(
            concept,
            record,
            new[]
            {
                Failure(concept, "castling.exercise.kingside", "game-1", 1, "one"),
                Failure(concept, "castling.exercise.queenside", "game-2", 2, "two"),
            });
        Assert.False(differentExercises.Eligible);
        Assert.Equal("no-addressing-application-exercise", differentExercises.Reason);
    }

    [Fact]
    public void Practical_recommendation_is_stable_and_clears_after_success()
    {
        var concept = ZeroConceptCatalog.Castling;
        var record = IntroducedRecallRecord(concept);
        var failures = new[]
        {
            Failure(concept, "castling.exercise.kingside", "game-1", 1, "failure-1"),
            Failure(concept, "castling.exercise.kingside", "game-2", 2, "failure-2"),
        };
        var first = ZeroPracticalReinforcement.Evaluate(concept, record, failures);
        var second = ZeroPracticalReinforcement.Evaluate(concept, record, failures);
        Assert.Equal(first.RecommendationId, second.RecommendationId);
        Assert.Equal("castling.exercise.kingside", first.ExerciseId);

        var success = Success(concept, "game-3", 3, "success-1");
        var afterSuccess = ZeroPracticalReinforcement.Evaluate(
            concept,
            record,
            failures.Append(success));
        Assert.False(afterSuccess.Eligible);
        Assert.Equal("subsequent-application-success", afterSuccess.Reason);
    }

    [Fact]
    public void Dismissal_threshold_persists_rejects_duplicates_and_recovers()
    {
        var path = TempPath();
        try
        {
            var store = new ZeroReceptivenessStore(
                path,
                Profile,
                new ZeroDismissalPolicy(
                    DismissalsToAdapt: 2,
                    RecentGamesWindow: 3,
                    RecoveryGames: 2),
                Clock);
            var first = store.RecordIntentionalDismissal(
                Dismissal("dismissal-1", "game-1", 1));
            store.RecordIntentionalDismissal(Dismissal("dismissal-2", "game-2", 2));

            Assert.Equal(2, store.Events.Count);
            Assert.True(store.SuppressesUnsolicited(2));
            Assert.Equal(2, store.Events.Count);
            Assert.Equal("recent-repeated-dismissals", store.Assess(2).Reason);

            var duplicate = store.RecordIntentionalDismissal(first);
            Assert.Same(first, duplicate);
            Assert.Equal(2, store.Events.Count);
            var reopened = new ZeroReceptivenessStore(
                path,
                Profile,
                new ZeroDismissalPolicy(
                    DismissalsToAdapt: 2,
                    RecentGamesWindow: 3,
                    RecoveryGames: 2),
                Clock);
            Assert.Equal(2, reopened.Events.Count);
            Assert.True(reopened.SuppressesUnsolicited(2));

            Assert.False(store.SuppressesUnsolicited(4));
            Assert.Equal("dismissal-recovery-complete", store.Assess(4).Reason);
        }
        finally
        {
            DeleteDirectory(path);
        }
    }

    [Fact]
    public void Repeated_dismissal_suppresses_unsolicited_but_keeps_the_player_settings()
    {
        var path = TempPath();
        try
        {
            var settings = new ZeroCoachingSettings(
                ZeroCoachingMode.Reduced,
                IntroductionsPerGame: 1,
                MinPlayerMovesBetween: 0,
                MinSecondsBetween: 0);
            var store = new ZeroReceptivenessStore(
                path,
                Profile,
                new ZeroDismissalPolicy(
                    DismissalsToAdapt: 2,
                    RecentGamesWindow: 3,
                    RecoveryGames: 2),
                Clock);
            store.RecordIntentionalDismissal(Dismissal("dismissal-a", "game-1", 1));
            store.RecordIntentionalDismissal(Dismissal("dismissal-b", "game-2", 2));
            var record = new ZeroConceptRecord(
                ZeroConceptCatalog.Fork.ConceptId,
                1,
                LastQualifiedRecallAtUtc: Now.ToString("O"));
            var knowledge = new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
            {
                [record.ConceptId] = record,
            };
            var decision = ZeroCurriculumSelector.Select(
                new[] { Opportunity("unsolicited-fork", explicitRequest: false) },
                Context(knowledge, store.SuppressesUnsolicited(2)),
                new ZeroEducationalPacing(settings, Clock));

            Assert.Equal("recently-dismissed", decision.Candidates.Single().Reason);
            Assert.Null(decision.Selected);
            var reducedOnly = ZeroCurriculumSelector.Select(
                new[] { Opportunity("unsolicited-fork", explicitRequest: false) },
                Context(knowledge, false, settings),
                new ZeroEducationalPacing(settings, Clock));
            Assert.Null(reducedOnly.Selected);
            Assert.Equal("reduced-coaching-mode", reducedOnly.Candidates.Single().Reason);
            var reducedWithDismissal = ZeroCurriculumSelector.Select(
                new[] { Opportunity("unsolicited-fork", explicitRequest: false) },
                Context(
                    knowledge,
                    store.SuppressesUnsolicited(2),
                    settings),
                new ZeroEducationalPacing(settings, Clock));
            Assert.Null(reducedWithDismissal.Selected);
            Assert.Equal(ZeroCoachingMode.Reduced, settings.Mode);
            Assert.Equal(1, settings.IntroductionsPerGame);
        }
        finally
        {
            DeleteDirectory(path);
        }
    }

    [Fact]
    public void Dismissal_journal_is_profile_scoped_and_explicit_request_survives()
    {
        var path = TempPath();
        try
        {
            var store = new ZeroReceptivenessStore(
                path,
                Profile,
                new ZeroDismissalPolicy(DismissalsToAdapt: 1),
                Clock);
            store.RecordIntentionalDismissal(Dismissal("dismissal-1", "game-1", 1));
            var record = new ZeroConceptRecord(
                ZeroConceptCatalog.Fork.ConceptId,
                1,
                LastQualifiedRecallAtUtc: Now.ToString("O"));
            var knowledge = new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
            {
                [record.ConceptId] = record,
            };
            var decision = ZeroCurriculumSelector.Select(
                new[]
                {
                    Opportunity("practical-fork", explicitRequest: false),
                    Opportunity("explicit-fork", explicitRequest: true,
                        conceptId: ZeroConceptCatalog.Fork.ConceptId),
                },
                Context(knowledge, dismissed: true),
                new ZeroEducationalPacing(
                    new ZeroCoachingSettings(MinPlayerMovesBetween: 0, MinSecondsBetween: 0),
                    Clock));

            Assert.Equal("explicit-fork", decision.Selected!.OpportunityId);
            Assert.Contains(decision.Candidates, item =>
                item.Opportunity.OpportunityId == "practical-fork" &&
                item.Reason == "recently-dismissed");
            Assert.Throws<ZeroContractException>(() =>
                new ZeroReceptivenessStore(path, "another-profile", clock: Clock));
        }
        finally
        {
            DeleteDirectory(path);
        }
    }

    private static ZeroConceptRecord IntroducedRecallRecord(ZeroConceptDefinition concept) =>
        new(
            concept.ConceptId,
            concept.Revision,
            IntroducedAtUtc: Now.AddDays(-3).ToString("O"),
            IntroducedGameId: "game-1",
            IntroducedEventId: "intro-1",
            IntroducedGameNumber: 1,
            LastQualifiedRecallAtUtc: Now.AddDays(-1).ToString("O"),
            LastQualifiedRecallGameId: "game-1",
            LastQualifiedRecallGameNumber: 1,
            NextEligibleCompletedGames: 3,
            RecallStatus: ZeroConceptRecallStatus.RecallDemonstrated);

    private static ZeroConceptAttempt Failure(
        ZeroConceptDefinition concept,
        string exerciseId,
        string gameId,
        int gameNumber,
        string attemptId,
        bool assisted = false,
        ZeroConceptAttemptResult result = ZeroConceptAttemptResult.Incorrect,
        ZeroConceptEvidenceKind evidenceKind = ZeroConceptEvidenceKind.Application) =>
        new(
            attemptId,
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            gameId,
            gameNumber,
            exerciseId,
            result,
            ZeroConceptEvidenceMode.StructuredExercise,
            assisted,
            assisted ? new[] { "assistance:guiding" } : null,
            PlayerProfileId: Profile,
            SessionId: $"session-{gameNumber}",
            LessonId: "lesson-exercise",
            InputOrigin: ZeroAnswerOrigin.AutomatedAcceptance,
            EvidenceKind: evidenceKind,
            SubmittedAnswer: "wrong",
            LessonTransition: "Deferred");

    private static ZeroConceptAttempt Success(
        ZeroConceptDefinition concept,
        string gameId,
        int gameNumber,
        string attemptId) =>
        new(
            attemptId,
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            gameId,
            gameNumber,
            "castling.exercise.kingside",
            ZeroConceptAttemptResult.Correct,
            ZeroConceptEvidenceMode.StructuredExercise,
            false,
            PlayerProfileId: Profile,
            SessionId: $"session-{gameNumber}",
            LessonId: "lesson-exercise",
            InputOrigin: ZeroAnswerOrigin.AutomatedAcceptance,
            EvidenceKind: ZeroConceptEvidenceKind.Application,
            SubmittedAnswer: "e1g1",
            LessonTransition: "Complete");

    private static ZeroDismissalEvent Dismissal(
        string eventId,
        string gameId,
        int gameNumber) =>
        new(
            eventId,
            Profile,
            gameId,
            gameNumber,
            ZeroConceptCatalog.Fork.ConceptId,
            $"interaction-{gameId}",
            Now.ToString("O"));

    private static ZeroEducationalOpportunity Opportunity(
        string id,
        bool explicitRequest,
        string? conceptId = null) =>
        new(
            id,
            Profile,
            conceptId ?? ZeroConceptCatalog.Fork.ConceptId,
            "observation-1",
            "game-1",
            "session-1",
            4,
            4,
            null,
            explicitRequest
                ? ZeroOpportunityCategory.ExplicitRequest
                : ZeroOpportunityCategory.StructuredExerciseRecommendation,
            new[] { "evidence-1" },
            ExplicitRequest: explicitRequest);

    private static ZeroCurriculumContext Context(
        IReadOnlyDictionary<string, ZeroConceptRecord> knowledge,
        bool dismissed,
        ZeroCoachingSettings? settings = null) =>
        new(
            Profile,
            "8/8/8/8/8/8/8/4K2k w - - 0 1",
            4,
            4,
            Now,
            ZeroAssistanceLevel.None,
            StrictAssessmentOrCompetitive: false,
            ChannelAvailable: true,
            PromotionOpen: false,
            HigherPriorityInteractionActive: false,
            PlayerRecentlyDismissed: dismissed,
            UnderTimePressure: false,
            SameConceptRecentlyExplained: false,
            QueuedUnsolicited: 0,
            settings ?? new ZeroCoachingSettings(),
            knowledge,
            new HashSet<string>(StringComparer.Ordinal));

    private static string TempPath() =>
        Path.Combine(
            Path.GetTempPath(),
            "caissa-phase52-closure",
            Guid.NewGuid().ToString("N"),
            "dismissal-events.json");

    private static void DeleteDirectory(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
