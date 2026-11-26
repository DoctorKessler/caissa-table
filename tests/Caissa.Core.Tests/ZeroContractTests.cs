using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroContractTests
{
    [Fact]
    public void Observation_sample_parses_validates_and_round_trips()
    {
        var observation = SampleObservation();

        Assert.Empty(observation.Validate());
        Assert.True(observation.HasFreshAnalysis);
        Assert.Equal(GamePhase.Opening, observation.GamePhase);
        Assert.Equal(3, observation.Board.Ply);
        Assert.Equal(24, observation.Analysis!.Score!.PlayerCentipawns!.Value);
        Assert.True(observation.HasEvidence("ui-004"));
        Assert.False(observation.HasEvidence("ui-999"));

        var roundTrip = ZeroJson.Deserialize<ObservationSnapshot>(
            ZeroJson.Serialize(observation));

        Assert.Empty(roundTrip.Validate());
        Assert.Equal(observation.ObservationId, roundTrip.ObservationId);
        Assert.Equal(observation.ZeroCanon.Facts.Count, roundTrip.ZeroCanon.Facts.Count);
        Assert.True(roundTrip.HasFreshAnalysis);
    }

    [Fact]
    public void Observation_rejects_an_empty_observation_id()
    {
        var invalid = SampleObservation() with { ObservationId = string.Empty };

        Assert.Contains(invalid.Validate(), error => error.Contains("observation_id"));
        Assert.Throws<ZeroContractException>(() => invalid.EnsureValid());
    }

    [Fact]
    public void Observation_rejects_evidence_that_is_not_in_the_snapshot()
    {
        var observation = SampleObservation();
        Assert.False(observation.HasEvidence("ui-missing"));
    }

    [Fact]
    public void Speech_plan_accepts_registered_poses_and_observable_evidence()
    {
        var observation = SampleObservation();
        var registry = SampleRegistry();
        var plan = ZeroJson.Deserialize<SpeechBeatPlan>(Read("speech_plan_sample.json"));

        Assert.Empty(plan.Validate(PoseIds(registry)));
        Assert.All(registry, entry => Assert.Empty(entry.Validate()));
        Assert.All(plan.EvidenceIds, id => Assert.True(observation.HasEvidence(id)));
    }

    [Fact]
    public void Speech_plan_rejects_an_unregistered_pose()
    {
        var plan = ZeroJson.Deserialize<SpeechBeatPlan>(Read("speech_plan_sample.json"));
        var unknown = plan with
        {
            Beats = new[] { plan.Beats[0] with { PoseId = "unregistered" } },
        };

        Assert.Contains(
            unknown.Validate(PoseIds(SampleRegistry())),
            error => error.Contains("not registered"));
    }

    [Fact]
    public void Speech_plan_rejects_more_than_two_beats()
    {
        var plan = ZeroJson.Deserialize<SpeechBeatPlan>(Read("speech_plan_sample.json"));
        var tooMany = plan with
        {
            Beats = new[] { plan.Beats[0], plan.Beats[1], plan.Beats[0] },
        };

        Assert.Contains(tooMany.Validate(PoseIds(SampleRegistry())), error => error.Contains("1-2"));
    }

    [Fact]
    public void Speech_plan_rejects_a_beat_over_the_word_limit()
    {
        var plan = ZeroJson.Deserialize<SpeechBeatPlan>(Read("speech_plan_sample.json"));
        var overlong = plan with
        {
            Beats = new[]
            {
                plan.Beats[0] with
                {
                    Say = string.Join(' ', Enumerable.Repeat("word", 36)),
                },
            },
        };

        Assert.Contains(
            overlong.Validate(PoseIds(SampleRegistry())),
            error => error.Contains("35 words"));
    }

    [Fact]
    public void Pose_registry_rejects_a_self_fallback()
    {
        var entry = SampleRegistry()[0] with { FallbackPose = "neutral" };

        Assert.Contains(entry.Validate(), error => error.Contains("differ"));
        Assert.Throws<ZeroContractException>(() => entry.EnsureValid());
    }

    [Fact]
    public void Player_stats_require_wins_draws_losses_to_equal_games_played()
    {
        var observation = SampleObservation();
        var stats = observation.PlayerStats!;
        var broken = observation with
        {
            PlayerStats = stats with { Draws = stats.Draws + 1 },
        };

        Assert.Contains(
            broken.Validate(),
            error => error.Contains("wins + draws + losses"));
    }

    [Fact]
    public void Opportunity_sample_parses_and_points_at_observable_evidence()
    {
        var observation = SampleObservation();
        var opportunity = ZeroJson.Deserialize<CommentaryOpportunity>(
            Read("commentary_opportunity_sample.json"));

        Assert.Empty(opportunity.Validate());
        Assert.Equal(CommentaryPriority.Medium, opportunity.Priority);
        Assert.All(
            opportunity.EvidenceIds,
            id => Assert.True(observation.HasEvidence(id)));
    }

    private static ObservationSnapshot SampleObservation() =>
        ZeroJson.Deserialize<ObservationSnapshot>(Read("observation_sample.json"));

    private static List<PoseRegistryEntry> SampleRegistry() =>
        ZeroJson.Deserialize<List<PoseRegistryEntry>>(Read("pose_registry_sample.json"));

    private static HashSet<string> PoseIds(IEnumerable<PoseRegistryEntry> registry) =>
        registry.Select(entry => entry.PoseId).ToHashSet(StringComparer.Ordinal);

    private static string Read(string name) =>
        File.ReadAllText(
            Path.Combine(EngineLocator.RepositoryRoot, "tests", "fixtures", "zero", name));
}
