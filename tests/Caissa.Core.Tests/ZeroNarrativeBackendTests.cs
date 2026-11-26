using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroNarrativeBackendTests
{
    [Fact]
    public void Starts_at_contact_with_the_ledger_packet_and_no_state_file()
    {
        using var temp = new TempDirectory();
        var ledger = ZeroCanonCompiler.LoadFile(LedgerPath);
        var backend = Create(temp);

        Assert.Equal(0, backend.Progress.GamesCompleted);
        Assert.Equal(ZeroTrainingIteration.TotalGames, backend.Progress.TotalGames);
        Assert.Equal(ZeroTrainingIteration.TotalGames, backend.Progress.GamesRemaining);
        Assert.Equal(NarrativePhase.Contact, backend.Progress.Phase);
        Assert.False(backend.Progress.IsComplete);
        Assert.Empty(backend.SatisfiedMilestones);
        Assert.Equal(NarrativePhase.Contact, backend.Compilation.Canon.Phase);
        Assert.Equal(ledger.Revision, backend.Compilation.LedgerRevision);
        Assert.Equal(ledger.Canon!.Identity, backend.Compilation.Canon.Identity);
        Assert.Equal(ledger.Canon.Role, backend.Compilation.Canon.Role);
        Assert.Equal(ledger.Canon.Motivation, backend.Compilation.Canon.Motivation);
        Assert.False(File.Exists(temp.StatePath));
    }

    [Fact]
    public void Recording_games_advances_through_every_phase()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);

        for (var game = 1; game <= ZeroTrainingIteration.TotalGames; game++)
        {
            var snapshot = backend.RecordCompletedGame($"game-{game:000}");
            var expectedPhase = ZeroTrainingIteration.PhaseForGamesCompleted(game);
            var expectedFocus = ZeroTrainingIteration.Describe(expectedPhase).Focus;
            var expectedAdvance = game is 1 or 6 or 21 or 30;

            Assert.True(snapshot.Recorded);
            Assert.Equal(expectedAdvance, snapshot.PhaseAdvanced);
            Assert.False(snapshot.MilestoneRecorded);
            Assert.Equal(game, snapshot.Progress.GamesCompleted);
            Assert.Equal(
                ZeroTrainingIteration.TotalGames - game,
                snapshot.Progress.GamesRemaining);
            Assert.Equal(
                game == ZeroTrainingIteration.TotalGames,
                snapshot.Progress.IsComplete);
            Assert.Equal(expectedPhase, snapshot.Progress.Phase);
            Assert.Equal(expectedPhase, snapshot.Compilation.Canon.Phase);
            Assert.Equal(expectedFocus, snapshot.Progress.Focus);
        }
    }

    [Fact]
    public void The_same_completed_game_is_counted_once()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);

        var first = backend.RecordCompletedGame("game-001");
        var duplicate = backend.RecordCompletedGame("game-001");
        var next = backend.RecordCompletedGame("game-002");

        Assert.True(first.Recorded);
        Assert.True(first.PhaseAdvanced);
        Assert.False(duplicate.Recorded);
        Assert.False(duplicate.PhaseAdvanced);
        Assert.Equal(1, duplicate.Progress.GamesCompleted);
        Assert.Equal(NarrativePhase.Baseline, duplicate.Progress.Phase);
        Assert.True(next.Recorded);
        Assert.False(next.PhaseAdvanced);
        Assert.Equal(2, next.Progress.GamesCompleted);
    }

    [Fact]
    public void Progress_and_last_match_survive_a_restart()
    {
        using var temp = new TempDirectory();
        var first = Create(temp);
        for (var game = 1; game <= 6; game++)
        {
            first.RecordCompletedGame($"game-{game:000}");
        }

        var restarted = Create(temp);

        Assert.Equal(6, restarted.Progress.GamesCompleted);
        Assert.Equal(NarrativePhase.Coaching, restarted.Progress.Phase);
        Assert.Equal(NarrativePhase.Coaching, restarted.Compilation.Canon.Phase);
        Assert.Empty(restarted.SatisfiedMilestones);

        var duplicate = restarted.RecordCompletedGame("game-006");
        Assert.False(duplicate.Recorded);
        Assert.Equal(6, duplicate.Progress.GamesCompleted);
    }

    [Fact]
    public void Games_after_thirty_do_not_advance_or_rewrite_the_last_match()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        for (var game = 1; game <= ZeroTrainingIteration.TotalGames; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}");
        }

        var extra = backend.RecordCompletedGame("game-031");
        var state = ZeroJson.Deserialize<ZeroTrainingState>(
            File.ReadAllText(temp.StatePath));

        Assert.False(extra.Recorded);
        Assert.False(extra.PhaseAdvanced);
        Assert.False(extra.MilestoneRecorded);
        Assert.Equal(ZeroTrainingIteration.TotalGames, extra.Progress.GamesCompleted);
        Assert.Equal(NarrativePhase.FinalAssessment, extra.Progress.Phase);
        Assert.True(extra.Progress.IsComplete);
        Assert.Equal("game-030", state.LastMatchId);
        Assert.Equal(ZeroSchemas.TrainingState, state.Schema);
    }

    [Fact]
    public void State_records_progress_last_match_and_provenance()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        backend.RecordCompletedGame("game-001");

        var state = ZeroJson.Deserialize<ZeroTrainingState>(
            File.ReadAllText(temp.StatePath));

        Assert.Equal(ZeroSchemas.TrainingState, state.Schema);
        Assert.Equal(1, state.GamesCompleted);
        Assert.Equal("game-001", state.LastMatchId);
        Assert.False(string.IsNullOrWhiteSpace(state.UpdatedAtUtc));
        Assert.Empty(state.SatisfiedMilestones ?? Array.Empty<string>());
    }

    [Fact]
    public void The_packet_is_compiled_from_the_ledger_for_the_current_phase()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        for (var game = 1; game <= 6; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}");
        }

        var ledger = ZeroCanonCompiler.LoadFile(LedgerPath);
        var expected = ZeroCanonCompiler.Compile(ledger, NarrativePhase.Coaching);

        Assert.Equal(
            ZeroJson.Serialize(expected.Canon),
            ZeroJson.Serialize(backend.Compilation.Canon));
    }

    [Fact]
    public void Milestones_gate_player_disclosure_until_recorded()
    {
        using var temp = new TempDirectory();
        var ledgerPath = WriteMilestoneLedger(temp);
        var backend = new ZeroNarrativeBackend(ledgerPath, temp.StatePath);

        Assert.False(backend.Compilation.Canon.Facts.Single().PlayerMayHear);
        Assert.Equal(
            new[] { "fact-001" },
            backend.Compilation.Canon.ForbiddenSpoilerIds.ToArray());

        var snapshot = backend.RecordMilestone("first-lesson");

        Assert.False(snapshot.Recorded);
        Assert.False(snapshot.PhaseAdvanced);
        Assert.True(snapshot.MilestoneRecorded);
        Assert.True(backend.Compilation.Canon.Facts.Single().PlayerMayHear);
        Assert.Empty(backend.Compilation.Canon.ForbiddenSpoilerIds);
        Assert.Equal(new[] { "first-lesson" }, backend.SatisfiedMilestones.ToArray());

        backend.RecordCompletedGame("game-001");
        var restarted = new ZeroNarrativeBackend(ledgerPath, temp.StatePath);

        Assert.Equal(new[] { "first-lesson" }, restarted.SatisfiedMilestones.ToArray());
        Assert.True(restarted.Compilation.Canon.Facts.Single().PlayerMayHear);
        Assert.Equal(NarrativePhase.Baseline, restarted.Compilation.Canon.Phase);
    }

    [Fact]
    public void The_same_milestone_is_recorded_once()
    {
        using var temp = new TempDirectory();
        var backend = new ZeroNarrativeBackend(WriteMilestoneLedger(temp), temp.StatePath);

        var first = backend.RecordMilestone("first-lesson");
        var duplicate = backend.RecordMilestone("first-lesson");

        Assert.True(first.MilestoneRecorded);
        Assert.False(duplicate.MilestoneRecorded);
        Assert.Single(backend.SatisfiedMilestones);
        Assert.True(backend.Compilation.Canon.Facts.Single().PlayerMayHear);
    }

    [Fact]
    public void An_undeclared_milestone_is_rejected_without_writing_state()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);

        var error = Assert.Throws<ArgumentException>(
            () => backend.RecordMilestone("first-lesson"));

        Assert.Contains("not declared", error.Message);
        Assert.False(File.Exists(temp.StatePath));
    }

    [Fact]
    public void A_malformed_milestone_is_rejected()
    {
        using var temp = new TempDirectory();
        var backend = new ZeroNarrativeBackend(
            WriteMilestoneLedger(temp),
            temp.StatePath);

        var error = Assert.Throws<ArgumentException>(
            () => backend.RecordMilestone("First Lesson"));

        Assert.Contains("must match", error.Message);
        Assert.Equal(0, backend.Progress.GamesCompleted);
        Assert.Empty(backend.SatisfiedMilestones);
    }

    [Fact]
    public void A_state_milestone_no_longer_declared_is_pruned()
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

        var backend = Create(temp);

        Assert.Empty(backend.SatisfiedMilestones);
        Assert.Equal(0, backend.Progress.GamesCompleted);
    }

    [Fact]
    public void A_v1_state_is_migrated_when_progress_is_written()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(
            temp.StatePath,
            ZeroJson.Serialize(new ZeroTrainingState(
                ZeroSchemas.TrainingStateV1,
                1,
                "game-001",
                "2026-11-26T12:00:00Z")));

        var backend = Create(temp);

        Assert.Equal(1, backend.Progress.GamesCompleted);
        Assert.Empty(backend.SatisfiedMilestones);

        backend.RecordCompletedGame("game-002");

        var state = ZeroJson.Deserialize<ZeroTrainingState>(
            File.ReadAllText(temp.StatePath));
        Assert.Equal(ZeroSchemas.TrainingState, state.Schema);
        Assert.Equal(2, state.GamesCompleted);
        Assert.Empty(state.SatisfiedMilestones ?? Array.Empty<string>());
    }

    [Fact]
    public void Recording_creates_the_state_directory()
    {
        using var temp = new TempDirectory();
        var statePath = Path.Combine(temp.Root, "nested", "training-state.json");
        var backend = new ZeroNarrativeBackend(LedgerPath, statePath);

        backend.RecordCompletedGame("game-001");

        Assert.True(File.Exists(statePath));
    }

    [Fact]
    public void A_blank_match_id_is_rejected_without_advancing()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);

        Assert.Throws<ArgumentException>(() => backend.RecordCompletedGame(" "));
        Assert.Equal(0, backend.Progress.GamesCompleted);
        Assert.False(File.Exists(temp.StatePath));
    }

    [Fact]
    public void An_invalid_state_file_is_rejected()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(
            temp.StatePath,
            ZeroJson.Serialize(new ZeroTrainingState(
                ZeroSchemas.TrainingState,
                ZeroTrainingIteration.TotalGames + 1,
                "game-031",
                "2026-11-26T12:00:00Z")));

        var error = Assert.Throws<ZeroContractException>(() => Create(temp));

        Assert.Contains(error.Errors, item => item.Contains("games_completed"));
    }

    private static string LedgerPath =>
        Path.Combine(EngineLocator.RepositoryRoot, "lore", "zero", "facts.json");

    private static ZeroNarrativeBackend Create(TempDirectory temp) =>
        new(LedgerPath, temp.StatePath);

    private static string WriteMilestoneLedger(TempDirectory temp)
    {
        var ledger = new ZeroLoreLedger(
            ZeroSchemas.Lore,
            7,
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
                    NarrativePhase.Contact,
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
                "caissa-zero-" + Guid.NewGuid().ToString("N"));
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
                // Same: the temp directory can be left for the OS to clean.
            }
        }
    }
}
