using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroCanonCompilerTests
{
    [Fact]
    public void Contact_compiles_known_canon_with_forbidden_spoilers_and_no_backend_leak()
    {
        var ledger = Ledger();
        var compilation = ZeroCanonCompiler.Compile(ledger, NarrativePhase.Contact);

        Assert.Equal(NarrativePhase.Contact, compilation.Canon.Phase);
        Assert.Equal(ledger.Revision, compilation.LedgerRevision);
        Assert.Equal(ledger.Canon!.Identity, compilation.Canon.Identity);
        Assert.Equal(ledger.Canon.Role, compilation.Canon.Role);
        Assert.Equal(ledger.Canon.Motivation, compilation.Canon.Motivation);
        Assert.Equal(44, compilation.Canon.Facts.Count);
        Assert.Equal(31, compilation.Canon.ForbiddenSpoilerIds.Count);
        Assert.Equal(5, compilation.BackendOnlyFacts.Count);
        Assert.Contains(compilation.BackendOnlyFacts, fact => fact.FactId == "king-003");
        foreach (var secret in new[] { "origin-king-001", "origin-king-002", "origin-champions-001", "accord-filter-001" })
        {
            Assert.Contains(compilation.BackendOnlyFacts, fact => fact.FactId == secret);
            Assert.DoesNotContain(compilation.Canon.Facts, fact => fact.FactId == secret);
        }

        Assert.Contains(
            compilation.Canon.Facts,
            fact => fact.FactId == "zero-001" && fact.ZeroKnows && fact.PlayerMayHear);
        Assert.Contains(
            compilation.Canon.Facts,
            fact => fact.FactId == "zero-007" && fact.ZeroKnows && !fact.PlayerMayHear);
        Assert.Contains("zero-007", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("king-002", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("coty-006", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("zero-009", compilation.Canon.ForbiddenSpoilerIds);

        Assert.DoesNotContain(compilation.Canon.Facts, fact => fact.FactId == "king-003");
        Assert.DoesNotContain(compilation.Canon.Facts, fact => fact.FactId.StartsWith("origin-", StringComparison.Ordinal) || fact.FactId == "accord-filter-001");
        Assert.DoesNotContain("king-003", compilation.Canon.ForbiddenSpoilerIds);

        var again = ZeroCanonCompiler.Compile(ledger, NarrativePhase.Contact);
        Assert.Equal(
            ZeroJson.Serialize(compilation.Canon),
            ZeroJson.Serialize(again.Canon));
    }

    [Fact]
    public void FinalAssessment_releases_training_canon_but_keeps_deferred_lore_locked()
    {
        var compilation = ZeroCanonCompiler.Compile(Ledger(), NarrativePhase.FinalAssessment);

        Assert.Equal(44, compilation.Canon.Facts.Count);
        Assert.Equal(16, compilation.Canon.Facts.Count(fact => fact.PlayerMayHear));
        Assert.Equal(28, compilation.Canon.ForbiddenSpoilerIds.Count);
        Assert.Contains("coty-003", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("variant-001", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("variant-002", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("variant-003", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains(
            compilation.Canon.Facts,
            fact => fact.FactId == "coty-005" && !fact.PlayerMayHear);
        Assert.Contains(
            compilation.Canon.Facts,
            fact => fact.FactId == "board-001" && !fact.PlayerMayHear);
        Assert.Contains("zero-007", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("king-002", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("coty-006", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("chance-004", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains("stakes-001", compilation.Canon.ForbiddenSpoilerIds);
        Assert.Contains(compilation.BackendOnlyFacts, fact => fact.FactId == "king-003");
        Assert.DoesNotContain(compilation.Canon.Facts, fact => fact.FactId == "king-003");
    }

    [Fact]
    public void Draft_and_retired_entries_never_enter_the_packet()
    {
        var ids = ZeroCanonCompiler.Compile(Ledger(), NarrativePhase.Contact)
            .Canon.Facts
            .Select(fact => fact.FactId)
            .ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain("prophylaxis-002", ids);
        Assert.DoesNotContain("zero-011", ids);
        Assert.DoesNotContain("zero-012", ids);
        Assert.DoesNotContain("stakes-002", ids);
        Assert.DoesNotContain("zero-008", ids);
    }

    [Fact]
    public void Milestones_keep_player_disclosure_locked_until_satisfied()
    {
        var ledger = SingleFactLedger(
            NarrativePhase.Contact,
            NarrativePhase.Contact,
            "milestone-1");

        var locked = ZeroCanonCompiler.Compile(ledger, NarrativePhase.Contact);
        var lockedFact = Assert.Single(locked.Canon.Facts);
        Assert.True(lockedFact.ZeroKnows);
        Assert.False(lockedFact.PlayerMayHear);
        Assert.Contains("fact-001", locked.Canon.ForbiddenSpoilerIds);

        var unlocked = ZeroCanonCompiler.Compile(
            ledger,
            NarrativePhase.Contact,
            new HashSet<string>(StringComparer.Ordinal) { "milestone-1" });
        var unlockedFact = Assert.Single(unlocked.Canon.Facts);
        Assert.True(unlockedFact.PlayerMayHear);
        Assert.Empty(unlocked.Canon.ForbiddenSpoilerIds);
    }

    [Fact]
    public void Compile_rejects_a_milestone_without_a_player_gate()
    {
        var ledger = SingleFactLedger(
            NarrativePhase.Contact,
            null,
            "milestone-1");

        var error = Assert.Throws<ZeroContractException>(
            () => ZeroCanonCompiler.Compile(ledger, NarrativePhase.Contact));

        Assert.Contains(
            error.Errors,
            item => item.Contains("reveal_milestone requires"));
    }

    [Fact]
    public void Compile_rejects_a_player_gate_before_zero_knowledge()
    {
        var ledger = SingleFactLedger(
            NarrativePhase.Coaching,
            NarrativePhase.Contact);

        var error = Assert.Throws<ZeroContractException>(
            () => ZeroCanonCompiler.Compile(ledger, NarrativePhase.Contact));

        Assert.Contains(
            error.Errors,
            item => item.Contains("cannot precede zero_knows_from"));
    }

    [Fact]
    public void Compile_rejects_a_ledger_still_awaiting_story()
    {
        var ledger = Ledger() with { Status = "awaiting_story" };

        var error = Assert.Throws<ZeroContractException>(
            () => ZeroCanonCompiler.Compile(ledger, NarrativePhase.Contact));

        Assert.Contains(error.Errors, item => item.Contains("active"));
    }

    private static ZeroLoreLedger Ledger() =>
        ZeroCanonCompiler.LoadFile(
            Path.Combine(EngineLocator.RepositoryRoot, "lore", "zero", "facts.json"));

    private static ZeroLoreLedger SingleFactLedger(
        NarrativePhase? zeroKnowsFrom,
        NarrativePhase? playerMayHearFrom,
        string? revealMilestone = null) =>
        new(
            ZeroSchemas.Lore,
            1,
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
                    zeroKnowsFrom,
                    playerMayHearFrom,
                    revealMilestone,
                    new[] { "lore/zero/story.md" }),
            });
}
