using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroStoryBeatsTests
{
    private static ZeroTrainingProgress Progress(int games) => new(games, 30, NarrativePhase.Baseline, 30 - games, false, "training");
    private static ZeroDisclosureState Disclosure(int losses = 0, params ZeroLoreFact[] facts) =>
        new(null, false, 0, 1, 0, 5, null, facts, 0, 0, 0, 0, 0, 0, losses, ZeroPlayerResult.Unknown);
    private static ZeroLoreFact Fact(string id, bool audible = true) => new(id, "fact", true, audible);

    [Fact]
    public void Prologue_ends_at_game_thirty_without_optional_tasks_and_is_not_repeated()
    {
        var almost = Progress(29);
        var completed = Progress(30) with { IsComplete = true, Phase = NarrativePhase.FinalAssessment };
        Assert.NotEqual(ZeroStoryBeats.PrologueEndId, ZeroStoryBeats.Next(almost, Disclosure(), new HashSet<string>())?.Id);
        var beat = ZeroStoryBeats.Next(completed, Disclosure(), new HashSet<string>());
        Assert.Equal(ZeroStoryBeats.PrologueEndId, beat?.Id);
        Assert.Contains("entire file back to Coty", beat!.Text);
        Assert.Contains("speak again soon", beat.Text);
        Assert.Null(ZeroStoryBeats.Next(completed, Disclosure(), new HashSet<string> { ZeroStoryBeats.PrologueEndId }));
    }

    [Fact]
    public void Assessment_requires_a_recorded_game_and_first_loss_requires_a_real_loss()
    {
        var delivered = new HashSet<string>(StringComparer.Ordinal) { "EP-INTRO-02" };
        Assert.Null(ZeroStoryBeats.Next(Progress(0), Disclosure(), delivered));
        Assert.Equal("p05_training_purpose", ZeroStoryBeats.Next(Progress(1), Disclosure(), delivered)?.Id);
        delivered.Add("p05_training_purpose");
        Assert.Equal("EP-ASSESS-05", ZeroStoryBeats.Next(Progress(8), Disclosure(), delivered)?.Id);
        Assert.Equal("a1_03_first_practice_loss", ZeroStoryBeats.Next(Progress(8), Disclosure(1), delivered)?.Id);
        delivered.Add("a1_03_first_practice_loss");
        Assert.Equal("EP-ASSESS-05", ZeroStoryBeats.Next(Progress(9), Disclosure(2), delivered)?.Id);
    }

    [Fact]
    public void Later_campaign_beats_are_not_selected_in_the_prologue()
    {
        var delivered = new HashSet<string> { "p05_training_purpose", "EP-INTRO-02" };
        var facts = new[] { Fact("premise-002"), Fact("accord-001", false), Fact("zero-004"), Fact("zero-005") };
        Assert.Equal("EP-ASSESS-05", ZeroStoryBeats.Next(Progress(5), Disclosure(0, facts), delivered)?.Id);
        facts[1] = Fact("accord-001");
        delivered.Add("EP-ASSESS-05");
        Assert.Equal("EP-HIST-09", ZeroStoryBeats.Next(Progress(5), Disclosure(0, facts), delivered)?.Id);
        delivered.Add("EP-HIST-09");
        Assert.Null(ZeroStoryBeats.Next(Progress(5), Disclosure(0, facts), delivered));
    }

    [Fact]
    public void Receipt_survives_reload_and_rejects_another_profile_or_bad_data()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-beats-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ZeroStoryBeatStore(path, "player-a");
            store.RecordDelivered("p05_training_purpose");
            store.RecordDelivered("p05_training_purpose");
            var restored = new ZeroStoryBeatStore(path, "player-a");
            Assert.Single(restored.Delivered);
            Assert.Equal("EP-INTRO-02", ZeroStoryBeats.Next(Progress(1), Disclosure(), restored.Delivered)?.Id);
            Assert.Throws<InvalidDataException>(() => new ZeroStoryBeatStore(path, "player-b"));
            File.WriteAllText(path, "{broken");
            Assert.Throws<System.Text.Json.JsonException>(() => new ZeroStoryBeatStore(path, "player-a"));
            Assert.Equal("{broken", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Nickname_answer_needs_the_specific_audible_fact_and_does_not_invent_the_research_topic()
    {
        const string question = "Why do you call me Uncle Rad?";
        Assert.Null(ZeroNarrativeMoments.NicknameOriginAnswer(question, new[] { Fact("rad-007", false) }));
        var answer = ZeroNarrativeMoments.NicknameOriginAnswer(question, new[] { Fact("rad-007") });
        Assert.Contains("research question", answer);
        Assert.Contains("proud", answer);
        Assert.Null(ZeroNarrativeMoments.NicknameOriginAnswer("How are you, Uncle Rad?", new[] { Fact("rad-007") }));
        Assert.Null(ZeroNarrativeMoments.NicknameOriginAnswer("I dislike my nickname", new[] { Fact("rad-007") }));
    }

    [Fact]
    public void Recorded_games_and_real_disclosure_tasks_drive_ordered_beats_across_reload()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        Assert.NotNull(directory);
        var ledger = Path.Combine(directory.FullName, "lore", "zero", "facts.json");
        var statePath = Path.Combine(Path.GetTempPath(), $"zero-training-beats-{Guid.NewGuid():N}.json");
        var receiptPath = Path.Combine(Path.GetTempPath(), $"zero-receipts-{Guid.NewGuid():N}.json");
        try
        {
            var backend = new ZeroNarrativeBackend(ledger, statePath);
            var receipts = new ZeroStoryBeatStore(receiptPath, "local-player");
            receipts.RecordDelivered("EP-INTRO-02");
            backend.RecordCompletedGame("game-1", ZeroPlayerResult.Loss);
            var first = ZeroStoryBeats.Next(backend.Progress, backend.Disclosure, receipts.Delivered);
            Assert.Equal("p05_training_purpose", first?.Id);
            receipts.RecordDelivered(first!.Id);
            backend = new ZeroNarrativeBackend(ledger, statePath);
            receipts = new ZeroStoryBeatStore(receiptPath, "local-player");
            Assert.Equal("a1_03_first_practice_loss", ZeroStoryBeats.Next(backend.Progress, backend.Disclosure, receipts.Delivered)?.Id);
            receipts.RecordDelivered("a1_03_first_practice_loss");
            backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
            backend.RecordCompletedGame("game-2", ZeroPlayerResult.Win);
            Assert.Equal("EP-ASSESS-05", ZeroStoryBeats.Next(backend.Progress, backend.Disclosure, receipts.Delivered)?.Id);
            receipts.RecordDelivered("EP-ASSESS-05");
            backend.RecordChatRequest(ZeroChatIntent.Other, reflection: true);
            Assert.Null(ZeroStoryBeats.Next(backend.Progress, backend.Disclosure, receipts.Delivered));
            backend.RecordCompletedGame("game-3", ZeroPlayerResult.Draw);
            Assert.Equal("EP-HIST-09", ZeroStoryBeats.Next(backend.Progress, backend.Disclosure, receipts.Delivered)?.Id);
        }
        finally { File.Delete(statePath); File.Delete(receiptPath); }
    }
}
