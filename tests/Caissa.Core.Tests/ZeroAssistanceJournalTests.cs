using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Assistance is scoped to the decision position and is recorded only when
/// content actually became available. Repeated callbacks must stay idempotent.
/// </summary>
public sealed class ZeroAssistanceJournalTests
{
    [Fact]
    public void Exposure_is_idempotent_and_does_not_leak_to_another_ply()
    {
        var path = TempPath();
        try
        {
            var journal = new ZeroAssistanceJournal(path, "profile-a", FixedClock);
            journal.Expose(
                "assist-1",
                "game-1",
                4,
                ZeroAssistanceLevel.RecommendedMove,
                ZeroAssistanceChannel.Scripted,
                "xi-1");
            journal.Expose(
                "assist-1",
                "game-1",
                4,
                ZeroAssistanceLevel.RecommendedMove,
                ZeroAssistanceChannel.Scripted,
                "xi-1");

            Assert.Single(journal.Events);
            Assert.Equal(
                ZeroAssistanceLevel.RecommendedMove,
                journal.AssistanceFor("game-1", 4));
            Assert.Equal(
                ZeroAssistanceLevel.None,
                journal.AssistanceFor("game-1", 5));
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void A_greeting_with_no_disclosure_does_not_contaminate_a_decision()
    {
        var path = TempPath();
        try
        {
            var journal = new ZeroAssistanceJournal(path, "profile-a", FixedClock);
            journal.Record(new ZeroAssistanceEvent(
                "greeting",
                "game-1",
                2,
                null,
                null,
                null,
                ZeroAssistanceLevel.None,
                ZeroAssistanceLevel.None,
                null,
                ZeroAssistanceChannel.Authored,
                ZeroAssistanceLifecycle.Delivered,
                "xi-greeting"));
            Assert.False(journal.IsAssisted("game-1", 2));
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Persisted_events_survive_restart()
    {
        var path = TempPath();
        try
        {
            var journal = new ZeroAssistanceJournal(path, "profile-a", FixedClock);
            journal.Expose(
                "assist-2",
                "game-2",
                7,
                ZeroAssistanceLevel.TacticalExplanation,
                ZeroAssistanceChannel.Model,
                "xi-2");
            var reopened = new ZeroAssistanceJournal(path, "profile-a", FixedClock);
            Assert.Single(reopened.Events);
            Assert.Equal(
                ZeroAssistanceLevel.TacticalExplanation,
                reopened.AssistanceFor("game-2", 7));
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void A_different_profile_cannot_read_the_journal()
    {
        var path = TempPath();
        try
        {
            var journal = new ZeroAssistanceJournal(path, "profile-a", FixedClock);
            journal.Expose(
                "assist-3",
                "game-3",
                1,
                ZeroAssistanceLevel.DirectionalHint,
                ZeroAssistanceChannel.UiHint,
                "xi-3");
            Assert.Throws<ZeroContractException>(
                () => new ZeroAssistanceJournal(path, "profile-b", FixedClock));
        }
        finally
        {
            Cleanup(path);
        }
    }

    private static readonly Func<DateTimeOffset> FixedClock =
        () => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "caissa-assistance-tests", $"{Guid.NewGuid():N}.json");

    private static void Cleanup(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
