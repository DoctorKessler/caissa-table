using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroPrologueBankTests
{
    private static ZeroTrainingProgress Progress(int games) => new(games, 30, NarrativePhase.Baseline, 30 - games, false, "training");
    private static ZeroDisclosureState Disclosure() => new(null, false, 0, 1, 0, 5, null, Array.Empty<ZeroLoreFact>(), 0, 0, 0, 0, 0, 0, 0, ZeroPlayerResult.Unknown);

    [Fact]
    public void Bank_lines_are_separate_stable_and_gated_by_recorded_games()
    {
        var delivered = new HashSet<string> { "p05_training_purpose", "a1_03_first_practice_loss", "EP-INTRO-02" };
        Assert.Null(ZeroStoryBeats.Next(Progress(0), Disclosure(), delivered));
        var first = ZeroStoryBeats.Next(Progress(1), Disclosure(), delivered);
        Assert.Equal("EP-ASSESS-05", first?.Id);
        delivered.Add(first!.Id);
        Assert.Null(ZeroStoryBeats.Next(Progress(2), Disclosure(), delivered));
        Assert.Equal("EP-HIST-09", ZeroStoryBeats.Next(Progress(3), Disclosure(), delivered)?.Id);
    }

    [Fact]
    public void Bank_does_not_reveal_later_campaign_even_when_old_facts_are_audible()
    {
        var facts = new[] { new ZeroLoreFact("premise-002", "fact", true, true), new ZeroLoreFact("accord-001", "fact", true, true) };
        Assert.Null(ZeroNarrativeMoments.AnswerLoreQuestion("What is the Accord?", facts));
    }

    [Fact]
    public void En_passant_feedback_distinguishes_landing_square_from_removed_pawn()
    {
        var beat = ZeroConceptCatalog.EnPassant.Beats.Single(item => item.BeatId == "en-passant.exercise.confirm");
        Assert.Contains("Your pawn lands on the square", beat.Text);
        Assert.Contains("other pawn is removed from the square where it landed", beat.Text);
    }
}
