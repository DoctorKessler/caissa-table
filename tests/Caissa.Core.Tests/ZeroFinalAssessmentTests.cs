using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroFinalAssessmentTests
{
    [Fact]
    public void The_artifact_requires_thirty_games_but_not_optional_conversations()
    {
        var baseline = new ZeroResultTally(1, 0, 4);
        var pressure = new ZeroResultTally(6, 2, 1);
        var pressureProgress = new ZeroTrainingProgress(
            29,
            30,
            NarrativePhase.Pressure,
            1,
            false,
            "Pressure block.",
            12,
            5,
            12);

        Assert.Null(ZeroFinalAssessment.TryBuild(
            pressureProgress,
            ReadyDisclosure(5),
            baseline,
            pressure));
        var partialConversations = ZeroFinalAssessment.TryBuild(
            ReadyProgress(),
            ReadyDisclosure(4),
            baseline,
            pressure);
        Assert.NotNull(partialConversations);
        Assert.Equal(4, partialConversations.CompletedTasks);
        Assert.Contains("4 of 5 tasks completed", partialConversations.ReportToCoty);

        var artifact = ZeroFinalAssessment.TryBuild(
            ReadyProgress(),
            ReadyDisclosure(5),
            baseline,
            pressure);

        Assert.NotNull(artifact);
        Assert.Equal(ZeroSchemas.FinalAssessment, artifact.Schema);
        Assert.Equal(5, artifact.CompletedTasks);
    }

    [Fact]
    public void Grades_measure_overall_score_and_baseline_to_pressure_transfer()
    {
        var artifact = ZeroFinalAssessment.TryBuild(
            ReadyProgress(),
            ReadyDisclosure(5),
            new ZeroResultTally(1, 0, 4),
            new ZeroResultTally(6, 2, 1));

        Assert.NotNull(artifact);
        Assert.Equal(ZeroAssessmentGrade.C, artifact.SkillGrade);
        Assert.Equal(ZeroAssessmentGrade.S, artifact.GrowthGrade);
        Assert.Equal(48, artifact.ScorePercent);
        Assert.Equal(20, artifact.Baseline.ScorePercent);
        Assert.Equal(78, artifact.Pressure.ScorePercent);
        Assert.Contains("Coty, Chich completed the 30-game training iteration.", artifact.ReportToCoty);
        Assert.Contains("Skill grade C", artifact.ReportToCoty);
        Assert.Contains("Growth grade S", artifact.ReportToCoty);

        var roundTripped = ZeroJson.Deserialize<ZeroFinalAssessment>(
            ZeroJson.Serialize(artifact));

        Assert.Equal(artifact.Schema, roundTripped.Schema);
        Assert.Equal(artifact.SkillGrade, roundTripped.SkillGrade);
        Assert.Equal(artifact.GrowthGrade, roundTripped.GrowthGrade);
        Assert.Equal(artifact.Baseline.ScorePercent, roundTripped.Baseline.ScorePercent);
        Assert.Equal(artifact.Pressure.ScorePercent, roundTripped.Pressure.ScorePercent);
        Assert.Equal(artifact.ReportToCoty, roundTripped.ReportToCoty);
    }

    [Fact]
    public void Missing_result_evidence_is_not_fabricated_into_grades()
    {
        var artifact = ZeroFinalAssessment.TryBuild(
            ReadyProgress() with { Wins = 0, Draws = 0, Losses = 0 },
            ReadyDisclosure(5),
            new ZeroResultTally(0, 0, 0),
            new ZeroResultTally(0, 0, 0));

        Assert.NotNull(artifact);
        Assert.Equal(ZeroAssessmentGrade.NotAssessed, artifact.SkillGrade);
        Assert.Equal(ZeroAssessmentGrade.NotAssessed, artifact.GrowthGrade);
        Assert.Contains("Skill grade not assessed", artifact.ReportToCoty);
        Assert.Contains("Growth grade not assessed", artifact.ReportToCoty);
    }

    [Fact]
    public void The_backend_emits_the_artifact_at_game_thirty_before_the_final_task()
    {
        using var temp = new TempDirectory();
        var backend = Create(temp);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        RecordGames(backend, 1, 2);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        RecordGames(backend, 3, 7);
        backend.RecordChatRequest(ZeroChatIntent.Insight);
        RecordGames(backend, 8, 22);
        backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
        RecordGames(backend, 23, 30);

        Assert.True(backend.Progress.IsComplete);
        Assert.NotNull(backend.FinalAssessment);

        var final = backend.RecordChatRequest(ZeroChatIntent.Insight);

        Assert.True(final.TaskAdvanced);
        Assert.NotNull(final.FinalAssessment);
        Assert.NotNull(backend.FinalAssessment);
        Assert.Equal(ZeroAssessmentGrade.C, backend.FinalAssessment.SkillGrade);
        Assert.Equal(ZeroAssessmentGrade.S, backend.FinalAssessment.GrowthGrade);
        Assert.Contains("Coty", backend.FinalAssessment.ReportToCoty);

        var restarted = Create(temp);

        Assert.NotNull(restarted.FinalAssessment);
        Assert.Equal(
            backend.FinalAssessment.SkillGrade,
            restarted.FinalAssessment.SkillGrade);
        Assert.Equal(
            backend.FinalAssessment.GrowthGrade,
            restarted.FinalAssessment.GrowthGrade);
        Assert.Equal(
            backend.FinalAssessment.ReportToCoty,
            restarted.FinalAssessment.ReportToCoty);
    }

    [Fact]
    public void A_save_with_more_block_results_than_recorded_games_is_rejected()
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
                BaselineWins: 1)));

        var error = Assert.Throws<ZeroContractException>(() => Create(temp));

        Assert.Contains(
            error.Errors,
            item => item.Contains("block result counts"));
    }

    private static ZeroTrainingProgress ReadyProgress() =>
        new(
            30,
            30,
            NarrativePhase.FinalAssessment,
            0,
            true,
            "Final assessment.",
            12,
            5,
            13);

    private static ZeroDisclosureState ReadyDisclosure(int completedTasks) =>
        new(
            null,
            false,
            0,
            0,
            completedTasks,
            ZeroDisclosureTrack.TotalTasks,
            NarrativePhase.FinalAssessment,
            Array.Empty<ZeroLoreFact>(),
            10,
            2,
            3,
            2,
            12,
            5,
            13,
            ZeroPlayerResult.Loss);

    private static void RecordGames(
        ZeroNarrativeBackend backend,
        int first,
        int last)
    {
        for (var game = first; game <= last; game++)
        {
            backend.RecordCompletedGame($"game-{game:000}", ResultFor(game));
        }
    }

    private static ZeroPlayerResult ResultFor(int game) => game switch
    {
        1 => ZeroPlayerResult.Win,
        >= 2 and <= 5 => ZeroPlayerResult.Loss,
        >= 6 and <= 10 => ZeroPlayerResult.Win,
        >= 11 and <= 13 => ZeroPlayerResult.Draw,
        >= 14 and <= 20 => ZeroPlayerResult.Loss,
        >= 21 and <= 26 => ZeroPlayerResult.Win,
        >= 27 and <= 28 => ZeroPlayerResult.Draw,
        29 => ZeroPlayerResult.Loss,
        30 => ZeroPlayerResult.Loss,
        _ => ZeroPlayerResult.Unknown,
    };

    private static ZeroNarrativeBackend Create(TempDirectory temp) =>
        new(
            Path.Combine(EngineLocator.RepositoryRoot, "lore", "zero", "facts.json"),
            temp.StatePath,
            () => new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero));

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "caissa-zero-assessment-" + Guid.NewGuid().ToString("N"));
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
