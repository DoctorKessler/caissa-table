using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroTrainingIterationTests
{
    [Fact]
    public void The_iteration_is_exactly_thirty_games()
    {
        Assert.Equal(30, ZeroTrainingIteration.TotalGames);
        Assert.Equal(
            NarrativePhase.FinalAssessment,
            ZeroTrainingIteration.PhaseForGamesCompleted(ZeroTrainingIteration.TotalGames));
        Assert.Equal(
            NarrativePhase.Pressure,
            ZeroTrainingIteration.PhaseForGamesCompleted(
                ZeroTrainingIteration.TotalGames - 1));
    }

    [Fact]
    public void Phases_are_contiguous_and_match_the_compiler_order()
    {
        Assert.Equal(
            ZeroCanonCompiler.CanonicalPhaseOrder,
            ZeroTrainingIteration.Phases.Select(phase => phase.Phase).ToArray());

        Assert.Equal(0, ZeroTrainingIteration.Phases[0].FirstGamesCompleted);
        Assert.Equal(
            ZeroTrainingIteration.TotalGames,
            ZeroTrainingIteration.Phases[^1].LastGamesCompleted);

        for (var index = 1; index < ZeroTrainingIteration.Phases.Count; index++)
        {
            Assert.Equal(
                ZeroTrainingIteration.Phases[index - 1].LastGamesCompleted + 1,
                ZeroTrainingIteration.Phases[index].FirstGamesCompleted);
        }

        Assert.All(
            ZeroTrainingIteration.Phases,
            phase => Assert.False(string.IsNullOrWhiteSpace(phase.Focus)));
    }

    [Theory]
    [InlineData(0, NarrativePhase.Contact)]
    [InlineData(1, NarrativePhase.Baseline)]
    [InlineData(5, NarrativePhase.Baseline)]
    [InlineData(6, NarrativePhase.Coaching)]
    [InlineData(20, NarrativePhase.Coaching)]
    [InlineData(21, NarrativePhase.Pressure)]
    [InlineData(29, NarrativePhase.Pressure)]
    [InlineData(30, NarrativePhase.FinalAssessment)]
    public void Phase_boundaries_are_exact(int gamesCompleted, NarrativePhase expected)
    {
        Assert.Equal(
            expected,
            ZeroTrainingIteration.PhaseForGamesCompleted(gamesCompleted));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(31)]
    public void Counts_outside_the_iteration_are_rejected(int gamesCompleted)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ZeroTrainingIteration.PhaseForGamesCompleted(gamesCompleted));
    }

    [Fact]
    public void Describe_rejects_a_phase_outside_the_training_iteration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ZeroTrainingIteration.Describe((NarrativePhase)99));
    }
}
