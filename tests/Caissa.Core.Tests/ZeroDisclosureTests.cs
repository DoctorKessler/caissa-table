using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroDisclosureTests
{
    [Fact]
    public void The_task_track_is_ordered_and_game_gated()
    {
        Assert.Equal(5, ZeroDisclosureTrack.TotalTasks);
        Assert.Equal(
            Enumerable.Range(0, ZeroDisclosureTrack.TotalTasks),
            ZeroDisclosureTrack.Tasks.Select(task => task.Order).ToArray());
        Assert.Equal(
            ZeroDisclosureTrack.Tasks.Count,
            ZeroDisclosureTrack.Tasks.Select(task => task.TaskId).Distinct().Count());
        Assert.Equal(0, ZeroDisclosureTrack.Tasks[0].RequiredGamesCompleted);
        Assert.Equal(2, ZeroDisclosureTrack.Tasks[1].RequiredGamesCompleted);
        Assert.Equal(7, ZeroDisclosureTrack.Tasks[2].RequiredGamesCompleted);
        Assert.Equal(22, ZeroDisclosureTrack.Tasks[3].RequiredGamesCompleted);
        Assert.Equal(30, ZeroDisclosureTrack.Tasks[4].RequiredGamesCompleted);
        Assert.All(
            ZeroDisclosureTrack.Tasks,
            task => Assert.False(string.IsNullOrWhiteSpace(task.Instruction)));
    }

    [Fact]
    public void The_chat_classifier_separates_lore_insight_and_reflection()
    {
        Assert.Equal(
            ZeroChatIntent.Lore,
            ZeroChatIntentClassifier.Classify("What is the Cosmic Accord?"));
        Assert.Equal(
            ZeroChatIntent.Insight,
            ZeroChatIntentClassifier.Classify("How is my progress?"));
        Assert.Equal(
            ZeroChatIntent.Insight,
            ZeroChatIntentClassifier.Classify("How is my progress, Zero?"));
        Assert.Equal(
            ZeroChatIntent.Other,
            ZeroChatIntentClassifier.Classify("Hello."));
        Assert.True(
            ZeroChatIntentClassifier.LooksLikeReflection(
                "I noticed that I develop my pieces too slowly."));
        Assert.False(
            ZeroChatIntentClassifier.LooksLikeReflection(
                "What is the Cosmic Accord?"));
        Assert.False(
            ZeroChatIntentClassifier.LooksLikeReflection("I noticed."));
        Assert.True(ZeroChatIntentClassifier.LooksLikeReflection("I play too fast."));
        Assert.False(ZeroChatIntentClassifier.LooksLikeReflection("The board is nice."));
    }

    [Fact]
    public void No_lore_is_audible_until_the_contact_task_is_completed()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);

        Assert.Empty(backend.Disclosure.AudibleFacts);
        Assert.Equal(0, backend.Disclosure.CompletedTasks);
        Assert.Equal("contact-confide", backend.Disclosure.Task!.TaskId);
        Assert.True(backend.Disclosure.TaskAvailable);

        var question = backend.RecordChatRequest(ZeroChatIntent.Lore);
        Assert.False(question.TaskAdvanced);
        Assert.Empty(backend.Disclosure.AudibleFacts);
        Assert.Equal(0, backend.Disclosure.CompletedTasks);

        var snapshot = backend.RecordChatRequest(
            ZeroChatIntent.Other,
            reflection: true);

        Assert.True(snapshot.TaskAdvanced);
        Assert.Equal(1, backend.Disclosure.CompletedTasks);
        Assert.Equal(NarrativePhase.Contact, backend.Disclosure.UnlockedPhase);
        Assert.Equal(13, backend.Disclosure.AudibleFacts.Count);
        Assert.Contains(backend.Disclosure.AudibleFacts, fact => fact.FactId == "rad-006");
        Assert.Contains(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "zero-001");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "premise-001");
        Assert.Equal("baseline-notice", backend.Disclosure.Task!.TaskId);
    }

    [Fact]
    public void The_next_task_stays_locked_until_its_game_threshold()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);

        Assert.False(backend.Disclosure.TaskAvailable);

        backend.RecordCompletedGame("game-001");
        Assert.False(backend.Disclosure.TaskAvailable);

        backend.RecordCompletedGame("game-002");
        Assert.True(backend.Disclosure.TaskAvailable);
        Assert.Equal(NarrativePhase.Contact, backend.Disclosure.UnlockedPhase);

        var snapshot = backend.RecordChatRequest(
            ZeroChatIntent.Other,
            reflection: true);

        Assert.True(snapshot.TaskAdvanced);
        Assert.Equal(NarrativePhase.Baseline, backend.Disclosure.UnlockedPhase);
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "premise-001");
        Assert.Equal("coaching-insight", backend.Disclosure.Task!.TaskId);
    }

    [Fact]
    public void An_insight_task_requires_an_insight_request()
    {
        using var temp = new TempDirectory();
        var backend = ReachCoachingGate(temp);

        Assert.Equal("coaching-insight", backend.Disclosure.Task!.TaskId);
        Assert.True(backend.Disclosure.TaskAvailable);
        Assert.Equal(0, backend.Disclosure.TaskProgress);

        var lore = backend.RecordChatRequest(ZeroChatIntent.Lore);
        Assert.False(lore.TaskAdvanced);
        Assert.Equal(0, backend.Disclosure.TaskProgress);

        var insight = backend.RecordChatRequest(ZeroChatIntent.Insight);
        Assert.True(insight.TaskAdvanced);
        Assert.Equal(NarrativePhase.Coaching, backend.Disclosure.UnlockedPhase);
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "variant-001");
        Assert.Equal("pressure-notice", backend.Disclosure.Task!.TaskId);
    }

    [Fact]
    public void The_final_task_opens_the_authored_cosmic_world_layer()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        backend.RecordCompletedGame("game-001");
        backend.RecordCompletedGame("game-002");
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        for (var game = 3; game <= 7; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}");
        }

        backend.RecordChatRequest(ZeroChatIntent.Insight);
        for (var game = 8; game <= 22; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}");
        }

        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        for (var game = 23; game <= 30; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}");
        }

        var final = backend.RecordChatRequest(ZeroChatIntent.Insight);

        Assert.True(final.TaskAdvanced);
        Assert.True(backend.Progress.IsComplete);
        Assert.Null(backend.Disclosure.Task);
        Assert.Equal(5, backend.Disclosure.CompletedTasks);
        Assert.Equal(NarrativePhase.FinalAssessment, backend.Disclosure.UnlockedPhase);
        Assert.Equal(16, backend.Disclosure.AudibleFacts.Count);
        Assert.DoesNotContain(backend.Disclosure.AudibleFacts, fact => fact.FactId == "coty-003");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "premise-001");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "accord-001");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "board-001");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "coty-005");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "stakes-001");
        Assert.DoesNotContain(
            backend.Disclosure.AudibleFacts,
            fact => fact.FactId == "king-002");
    }

    [Fact]
    public void Thirty_game_progress_and_disclosure_survive_reloads_at_each_story_gate()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        for (var game = 1; game <= 30; game++)
        {
            var result = backend.RecordCompletedGame($"game-{game:000}", ZeroPlayerResult.Draw);
            Assert.True(result.Recorded);
            if (game is not (2 or 7 or 22 or 30)) continue;
            backend = Create(temp);
            Assert.Equal(game, backend.Progress.GamesCompleted);
            Assert.True(backend.Disclosure.TaskAvailable);
            Assert.DoesNotContain(backend.Disclosure.AudibleFacts,
                fact => fact.FactId is "stakes-001" or "king-002");
            var taskResult = game is 2 or 22
                ? backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true)
                : backend.RecordChatRequest(ZeroChatIntent.Insight);
            Assert.True(taskResult.TaskAdvanced);
            backend = Create(temp);
            Assert.Equal(game switch { 2 => 2, 7 => 3, 22 => 4, _ => 5 },
                backend.Disclosure.CompletedTasks);
        }
        Assert.NotNull(backend.FinalAssessment);
        Assert.Equal(30, backend.Progress.Draws);
    }

    [Fact]
    public void Game_results_and_request_counts_survive_a_restart()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        backend.RecordChatRequest(ZeroChatIntent.Lore);
        backend.RecordChatRequest(ZeroChatIntent.Insight);
        backend.RecordCompletedGame("game-001", ZeroPlayerResult.Win);
        backend.RecordCompletedGame("game-002", ZeroPlayerResult.Loss);

        var restarted = Create(temp);

        Assert.Equal(2, restarted.Progress.GamesCompleted);
        Assert.Equal(1, restarted.Progress.Wins);
        Assert.Equal(0, restarted.Progress.Draws);
        Assert.Equal(1, restarted.Progress.Losses);
        Assert.Equal(1, restarted.Disclosure.LoreRequests);
        Assert.Equal(1, restarted.Disclosure.InsightRequests);
        Assert.Equal(2, restarted.Disclosure.QuestionsAsked);
        Assert.Equal(ZeroPlayerResult.Loss, restarted.Disclosure.LastResult);
        Assert.Equal(0, restarted.Disclosure.CompletedTasks);
    }

    [Fact]
    public void A_milestone_cannot_be_recorded_before_its_player_gate()
    {
        using var temp = new TempDirectory();
        var backend = new ZeroNarrativeBackend(
            WriteMilestoneLedger(temp, NarrativePhase.Baseline),
            temp.StatePath);

        var error = Assert.Throws<ArgumentException>(
            () => backend.RecordMilestone("first-lesson"));
        Assert.Contains("cannot be satisfied", error.Message);
        Assert.Empty(backend.SatisfiedMilestones);

        backend.RecordCompletedGame("game-001");
        var snapshot = backend.RecordMilestone("first-lesson");

        Assert.True(snapshot.MilestoneRecorded);
        Assert.True(backend.Compilation.Canon.Facts.Single().PlayerMayHear);
        Assert.Empty(backend.AuditMilestones());
    }

    [Fact]
    public void A_task_position_ahead_of_the_recorded_games_is_rejected()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(
            temp.StatePath,
            ZeroJson.Serialize(new ZeroTrainingState(
                ZeroSchemas.TrainingState,
                0,
                null,
                "2026-11-26T12:00:00Z",
                Array.Empty<string>(),
                TaskIndex: 2)));

        var error = Assert.Throws<ZeroContractException>(() => Create(temp));

        Assert.Contains(error.Errors, item => item.Contains("task_index"));
    }

    [Fact]
    public void A_state_with_an_early_milestone_is_rejected()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(
            temp.StatePath,
            ZeroJson.Serialize(new ZeroTrainingState(
                ZeroSchemas.TrainingState,
                0,
                null,
                "2026-11-26T12:00:00Z",
                new[] { "first-lesson" })));

        var error = Assert.Throws<ZeroContractException>(
            () => new ZeroNarrativeBackend(
                WriteMilestoneLedger(temp, NarrativePhase.Baseline),
                temp.StatePath));

        Assert.Contains(
            error.Errors,
            item => item.Contains("belongs to player gate"));
    }

    private static ZeroNarrativeBackend ReachCoachingGate(TempDirectory temp)
    {
        var backend = Create(temp);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        backend.RecordCompletedGame("game-001");
        backend.RecordCompletedGame("game-002");
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        for (var game = 3; game <= 7; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}");
        }

        return backend;
    }

    private static string LedgerPath =>
        Path.Combine(EngineLocator.RepositoryRoot, "lore", "zero", "facts.json");

    private static ZeroNarrativeBackend Create(TempDirectory temp) =>
        new(LedgerPath, temp.StatePath);

    private static string WriteMilestoneLedger(
        TempDirectory temp,
        NarrativePhase playerGate)
    {
        var ledger = new ZeroLoreLedger(
            ZeroSchemas.Lore,
            8,
            "active",
            new ZeroLoreCanonHeader(
                "Zero",
                "Scout and trainer",
                "Prepare Uncle Rad for the tournament.",
                new[] { "lore/zero/story.md" }),
            ZeroCanonCompiler.CanonicalPhaseOrder,
            new[]
            {
                new ZeroLoreLedgerFact(
                    "fact-001",
                    "A synthetic fact used only by this test.",
                    "canon",
                    NarrativePhase.Contact,
                    playerGate,
                    "first-lesson",
                    new[] { "lore/zero/story.md" }),
            });

        var path = Path.Combine(temp.Root, "milestone-facts.json");
        File.WriteAllText(path, ZeroJson.Serialize(ledger));
        return path;
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "caissa-zero-disclosure-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string StatePath => Path.Combine(Root, "training-state.json");

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A failed cleanup must not hide the test result.
            }
            catch (UnauthorizedAccessException)
            {
                // Same: leave the temp directory for the OS to clean.
            }
        }
    }
}
