using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public class ZeroJournalTests
{
    [Fact]
    public void Only_explicit_reviewed_delivery_events_unlock_reviewed_sections()
    {
        var journal = new ZeroJournal();
        Assert.Empty(journal.Entries);
        Assert.Empty(journal.ObserveDelivery("unknown:castling"));
        Assert.Empty(journal.Entries);
        var entries = journal.ObserveDelivery("lesson:rule.castling:castling.intro");
        var entry = Assert.Single(entries, item => item.Id == "castling");
        Assert.Contains("king", string.Join(" ", entry.Lines), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Zero:", string.Join(" ", entry.Lines));
        Assert.Empty(journal.ObserveDelivery("lesson:rule.castling:castling.intro"));
        Assert.DoesNotContain(journal.Entries, item => item.Id == "accord");
    }

    [Fact]
    public void Sections_unlock_independently_as_their_beats_are_delivered()
    {
        var journal = new ZeroJournal();
        journal.ObserveDelivery("sequence:zero-introduction:intro-04");
        var initial = Assert.Single(journal.Entries, item => item.Id == "assessment");
        Assert.DoesNotContain("chess", string.Join(" ", initial.Lines), StringComparison.OrdinalIgnoreCase);
        journal.ObserveDelivery("sequence:zero-introduction:intro-05");
        Assert.Contains("chess", string.Join(" ", Assert.Single(journal.Entries, item => item.Id == "assessment").Lines), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Prologue_sections_only_appear_for_their_completed_source()
    {
        var journal = new ZeroJournal();
        Assert.Empty(journal.Entries);
        Assert.Empty(journal.ObserveDelivery("sequence:prologue-story:unknown"));
        journal.ObserveDelivery("sequence:prologue-story:EP-HIST-09");
        var zero = Assert.Single(journal.Entries);
        Assert.Equal("zero", zero.Id);
        Assert.Contains("disagrees", Assert.Single(zero.Lines));
        Assert.DoesNotContain(journal.Entries, entry => entry.Id == "understanding");
        journal.ObserveDelivery("sequence:prologue-story:LP-PHIL-06");
        Assert.Contains(journal.Entries, entry => entry.Id == "understanding");
    }

    [Fact]
    public void Receipts_are_profile_scoped_durable_idempotent_and_reject_conflicts()
    {
        var directory = Path.Combine(Path.GetTempPath(), "caissa-journal-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "journal.json");
        try
        {
            var store = new ZeroJournalStore(path, "player");
            var receipt = new ZeroJournalReceipt("event-1", "lesson:rule.castling:castling.intro", "game-1", "2026-01-01T00:00:00Z");
            Assert.True(store.Record(receipt));
            Assert.False(store.Record(receipt));
            Assert.Throws<InvalidDataException>(() => store.Record(receipt with { GameId = "other" }));
            var reopened = new ZeroJournalStore(path, "player");
            Assert.Equal(receipt, Assert.Single(reopened.Receipts));
            Assert.Throws<InvalidDataException>(() => new ZeroJournalStore(path, "different-player"));
            Assert.Throws<ArgumentException>(() => store.Record(receipt with { EventId = "event-2", SourceId = "unknown" }));
        }
        finally { if (File.Exists(path)) File.Delete(path); Directory.Delete(directory); }
    }

    [Fact]
    public void Malformed_receipt_file_is_not_overwritten()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not valid json");
            Assert.Throws<InvalidDataException>(() => new ZeroJournalStore(path, "player"));
            Assert.Equal("not valid json", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Legacy_migration_uses_completed_lesson_receipts_not_legacy_quotes()
    {
        var valid = new ZeroConceptRecord(ZeroConceptCatalog.CastlingId, 1,
            IntroducedAtUtc: "2026-01-01T00:00:00Z", IntroducedGameId: "game-1",
            IntroducedEventId: "lesson.intro:interaction-1", IntroducedGameNumber: 1);
        var invalid = valid with { ConceptId = ZeroConceptCatalog.EnPassantId, IntroducedEventId = null };
        Assert.Empty(ZeroJournal.LegacyLessonReceipts(new[] { valid }, new HashSet<string>()));
        var receipts = ZeroJournal.LegacyLessonReceipts(new[] { valid, invalid }, new HashSet<string> { "game-1" });
        var receipt = Assert.Single(receipts);
        Assert.Equal("lesson:rule.castling:castling.intro", receipt.SourceId);
        Assert.Equal("game-1", receipt.GameId);
    }
}
