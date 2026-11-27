using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public class ZeroPoseRegistryTests
{
    [Fact]
    public void Repository_registry_loads_and_validates()
    {
        var entries = ZeroPoseRegistry.Load(EngineLocator.ZeroPoseConfig);

        Assert.NotEmpty(entries);
        Assert.Contains(entries, entry => entry.PoseId == "neutral_1");
    }

    [Fact]
    public void Duplicate_pose_ids_are_rejected()
    {
        var entries = new[]
        {
            Entry("neutral_1"),
            Entry("neutral_1"),
        };

        var error = Assert.Throws<ArgumentException>(() => ZeroPoseRegistry.Validate(entries));

        Assert.Contains("duplicate pose_id", error.Message);
    }

    [Fact]
    public void Missing_fallback_reference_is_rejected()
    {
        var entries = new[]
        {
            Entry("thinking", fallbackPose: "missing_pose"),
        };

        var error = Assert.Throws<ArgumentException>(() => ZeroPoseRegistry.Validate(entries));

        Assert.Contains("fallback_pose", error.Message);
        Assert.Contains("not registered", error.Message);
    }

    [Fact]
    public void Registry_options_expose_only_semantic_pose_data()
    {
        var entries = new[]
        {
            Entry("neutral_1"),
            Entry("thinking", intent: "Consider the question."),
        };

        var options = ZeroPoseRegistry.Options(entries);

        Assert.Equal(2, options.Count);
        Assert.Equal("neutral_1", options[0].PoseId);
        Assert.Equal("Consider the question.", options[1].Intent);
    }

    private static PoseRegistryEntry Entry(
        string poseId,
        string intent = "A semantic intent.",
        string? fallbackPose = null) =>
        new(
            poseId,
            intent,
            "Idle",
            fallbackPose,
            0.5,
            true,
            PoseInterruptibility.AfterBeat);
}