using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>When the pose controller may leave a pose.</summary>
public enum PoseInterruptibility
{
    AnyTime,
    AfterBeat,
    Never,
}

/// <summary>
/// One semantic pose the model may name. This is a data contract only: Godot owns
/// the animation state, transition graph and minimum hold. No text, filename,
/// joint or speed is ever model-authored.
/// </summary>
public sealed record PoseRegistryEntry(
    [property: JsonPropertyName("pose_id")] string PoseId,
    [property: JsonPropertyName("intent")] string Intent,
    [property: JsonPropertyName("animation_state")] string AnimationState,
    [property: JsonPropertyName("fallback_pose")] string? FallbackPose,
    [property: JsonPropertyName("min_hold_seconds")] double MinHoldSeconds,
    [property: JsonPropertyName("supports_talking")] bool SupportsTalking,
    [property: JsonPropertyName("interruptibility")]
    PoseInterruptibility Interruptibility)
{
    /// <summary>Every contract violation, in a stable order.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        ZeroCheck.Pose(errors, "pose_id", PoseId);
        ZeroCheck.NotBlank(errors, "intent", Intent);
        ZeroCheck.NotBlank(errors, "animation_state", AnimationState);

        if (AnimationState is not null &&
            (AnimationState.Contains('/') || AnimationState.Contains('\\') ||
             AnimationState.StartsWith("res://", StringComparison.Ordinal)))
        {
            errors.Add("animation_state must be a state name, not a resource path");
        }

        if (FallbackPose is not null)
        {
            ZeroCheck.Pose(errors, "fallback_pose", FallbackPose);
            if (string.Equals(FallbackPose, PoseId, StringComparison.Ordinal))
            {
                errors.Add("fallback_pose must differ from pose_id");
            }
        }

        if (double.IsNaN(MinHoldSeconds) || double.IsInfinity(MinHoldSeconds) ||
            MinHoldSeconds < 0)
        {
            errors.Add("min_hold_seconds must be a finite value >= 0");
        }

        return errors;
    }

    /// <summary>Throw when the registry entry is not usable.</summary>
    /// <exception cref="ZeroContractException">One or more fields are invalid.</exception>
    public void EnsureValid()
    {
        var errors = Validate();
        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(PoseRegistryEntry), errors);
        }
    }
}
