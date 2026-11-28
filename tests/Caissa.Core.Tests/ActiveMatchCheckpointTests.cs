using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ActiveMatchCheckpointTests
{
    [Fact]
    public void Save_reload_replays_full_history_and_preserves_turn_and_assistance()
    {
        var path = Path.Combine(Path.GetTempPath(), $"caissa-match-{Guid.NewGuid():N}.json");
        try
        {
            var session = new GameSession();
            session.ApplyUci("e2e4");
            session.ApplyUci("e7e5");
            session.ApplyUci("g1f3");
            var state = new ActiveMatchCheckpoint(1, "game-1", "player", "bot", session.InitialFen,
                session.UciMoves.ToArray(), session.Fen, true, true, ZeroAssistanceLevel.DirectionalHint,
                null, DateTimeOffset.UtcNow);
            var store = new ActiveMatchCheckpointStore(path);
            store.Save(state);
            var loaded = store.Load()!;
            var restored = ActiveMatchCheckpointStore.Restore(loaded);
            Assert.Equal(session.Fen, restored.Fen);
            Assert.Equal(session.UciMoves, restored.UciMoves);
            Assert.False(restored.WhiteToMove);
            Assert.True(loaded.AssistanceUsed);
            Assert.Equal(ZeroAssistanceLevel.DirectionalHint, loaded.AssistanceLevel);
            Assert.Throws<InvalidDataException>(() => store.Save(state with { CurrentFen = GameSession.StartFen }));
            Assert.Equal(session.Fen, store.Load()!.CurrentFen);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Resignation_and_phase_aware_return_are_preserved()
    {
        var session = new GameSession();
        var state = new ActiveMatchCheckpoint(1, "game-1", "player", "bot", session.InitialFen,
            Array.Empty<string>(), session.Fen, true, false, ZeroAssistanceLevel.None,
            "resignation", DateTimeOffset.UtcNow);
        Assert.Equal("resignation", ActiveMatchCheckpointStore.Restore(state).Result(true).Termination);
        Assert.NotEqual(ZeroNarrativeMoments.ReturnGreeting(NarrativePhase.Contact, TimeSpan.FromMinutes(1)),
            ZeroNarrativeMoments.ReturnGreeting(NarrativePhase.Pressure, TimeSpan.FromDays(8)));
        Assert.Throws<InvalidDataException>(() => ActiveMatchCheckpointStore.Restore(
            state with { Ending = null, CompletionPgn = "unfinished" }));
    }

    [Fact]
    public void Visit_timestamp_survives_reload_without_an_active_match()
    {
        var path = Path.Combine(Path.GetTempPath(), $"caissa-visit-{Guid.NewGuid():N}.json");
        try
        {
            var expected = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
            var store = new ZeroVisitStore(path);
            Assert.Null(store.Load());
            store.Save(expected);
            Assert.Equal(expected, new ZeroVisitStore(path).Load());
            Assert.NotEqual(ZeroNarrativeMoments.ReturnGreeting(NarrativePhase.Baseline, TimeSpan.FromDays(1), false),
                ZeroNarrativeMoments.ReturnGreeting(NarrativePhase.Pressure, TimeSpan.FromDays(8), false));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
