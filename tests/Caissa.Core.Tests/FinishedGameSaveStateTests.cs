using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class FinishedGameSaveStateTests
{
    [Fact]
    public void Retry_resumes_after_failed_archive_and_training_without_repeating_successes()
    {
        var state = new FinishedGameSaveState();
        var archives = 0;
        var training = 0;
        bool Archive() => ++archives >= 2;
        bool Training() => ++training >= 2;
        Assert.False(state.TrySave(Archive, Training));
        Assert.Equal(0, training);
        Assert.False(state.TrySave(Archive, Training));
        Assert.True(state.Archived);
        Assert.True(state.TrySave(Archive, Training));
        Assert.True(state.TrainingRecorded);
        Assert.True(state.TrySave(Archive, Training));
        Assert.Equal(2, archives);
        Assert.Equal(2, training);
    }
}
