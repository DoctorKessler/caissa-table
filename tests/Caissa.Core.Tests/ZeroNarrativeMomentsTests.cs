using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroNarrativeMomentsTests
{
    [Fact]
    public void Disclosure_beats_require_the_exact_audible_fact()
    {
        var closed = new ZeroDisclosureState(null, false, 0, 1, 2, 5,
            NarrativePhase.Baseline, Array.Empty<ZeroLoreFact>(), 0, 0, 0, 0, 0, 0, 0, ZeroPlayerResult.Unknown);
        Assert.Null(ZeroNarrativeMoments.AfterDisclosure(closed));
        var open = closed with { AudibleFacts = new[] { new ZeroLoreFact("premise-001", "fact", true, true) } };
        Assert.Null(ZeroNarrativeMoments.AfterDisclosure(open));
        Assert.Null(ZeroNarrativeMoments.AfterDisclosure(open with
        {
            AudibleFacts = new[] { new ZeroLoreFact("premise-001", "fact", true, false) }
        }));
    }

    [Fact]
    public void Milestones_use_recorded_game_count_and_include_available_prompt()
    {
        var task = ZeroDisclosureTrack.Tasks[1];
        var disclosure = new ZeroDisclosureState(task, true, 0, 1, 1, 5,
            NarrativePhase.Contact, Array.Empty<ZeroLoreFact>(), 0, 0, 0, 0, 0, 0, 0, ZeroPlayerResult.Unknown);
        var progress = new ZeroTrainingProgress(2, 30, NarrativePhase.Baseline, 28, false, "baseline");
        var snapshot = new ZeroNarrativeSnapshot(progress, null!, true, Disclosure: disclosure);
        Assert.Contains(task.Instruction, ZeroNarrativeMoments.AfterGame(snapshot));
        Assert.Null(ZeroNarrativeMoments.AfterGame(snapshot with { Recorded = false }));
        Assert.Null(ZeroNarrativeMoments.AfterGame(snapshot with { Progress = progress with { GamesCompleted = 3 } }));
    }

    [Fact]
    public void Offline_lore_answers_require_the_exact_audible_facts()
    {
        var facts = new[] { new ZeroLoreFact("variant-002", "fact", true, false) };
        Assert.Null(ZeroNarrativeMoments.AnswerLoreQuestion("What variants exist?", facts));
        facts[0] = facts[0] with { PlayerMayHear = true };
        Assert.Null(ZeroNarrativeMoments.AnswerLoreQuestion("What variants exist?", facts));
        Assert.Null(ZeroNarrativeMoments.AnswerLoreQuestion("Where is my knight?", facts));
        Assert.Null(ZeroNarrativeMoments.AnswerLoreQuestion("Tell me about the king", facts));
    }

    [Fact]
    public void Personal_musings_follow_the_disclosure_gate()
    {
        var disclosure = new ZeroDisclosureState(null, false, 0, 1, 0, 5,
            null, Array.Empty<ZeroLoreFact>(), 0, 0, 0, 0, 0, 0, 0, ZeroPlayerResult.Unknown);
        var progress = new ZeroTrainingProgress(12, 30, NarrativePhase.Coaching, 18, false, "coaching");
        var snapshot = new ZeroNarrativeSnapshot(progress, null!, true, Disclosure: disclosure);
        Assert.Null(ZeroNarrativeMoments.AfterGame(snapshot));
        var open = disclosure with { AudibleFacts = new[] { new ZeroLoreFact("rad-002", "fact", true, true) } };
        Assert.Contains("punk", ZeroNarrativeMoments.AfterGame(snapshot with { Disclosure = open }));
    }
}
