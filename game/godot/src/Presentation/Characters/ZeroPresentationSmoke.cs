using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Headless acceptance harness for the production Zero presentation scene. It
/// uses the real approved package, registry and production host/renderer, and
/// asserts semantic resolution, state transitions, fallback safety, no-repeat
/// selection and renderer switching.
/// </summary>
/// <remarks>
/// Run from the repository root:
/// <code>
/// Godot_v4.7.2-stable_mono_win64_console.exe --headless --path game/godot \
///   res://scenes/dev/ZeroPresentationSmoke.tscn
/// </code>
/// The process exits 0 on success and 1 with a diagnostic on failure. No LLM,
/// TTS or chess service is required.
/// </remarks>
public partial class ZeroPresentationSmoke : Node
{
    public override void _Ready() => _ = RunAsync();

    private async Task RunAsync()
    {
        try
        {
            var packed = GD.Load<PackedScene>("res://scenes/ZeroProjection.tscn");
            if (packed?.Instantiate() is not ZeroProjection projection)
            {
                throw new InvalidOperationException("could not instantiate ZeroProjection.tscn");
            }

            AddChild(projection);
            Check(projection.Error.Length == 0, $"projection ready ({projection.Error})");
            var registry = projection.Registry
                ?? throw new InvalidOperationException("registry is null");
            var presentation = projection.Presentation
                ?? throw new InvalidOperationException("presentation is null");
            var host = projection.Host
                ?? throw new InvalidOperationException("host is null");
            var crossfade = projection.CrossfadeRenderer
                ?? throw new InvalidOperationException("crossfade renderer is null");

            Check(projection.IsInitialized, "controller initialized");
            Check(registry.Poses.Count == 11, "registry exposes the eleven approved poses");
            Check(
                registry.CanvasSize == new Vector2I(500, 700),
                "canvas is the approved 500x700");
            Check(
                Mathf.IsEqualApprox(registry.PixelsPerMeter, 280f),
                "scale is the approved 280 px/m");
            Check(
                Mathf.IsEqualApprox(registry.AnchorPixelY, 616f),
                "texture-foot anchor row is 616");
            Check(
                host.PoseGroups.Count == registry.Poses.Count + 1,
                "host has one group per pose plus the wildcard fallback");

            presentation.SetTransitionSeconds(0.02);
            await Timer(0.1);

            Check(
                presentation.State == PresentationState.Idle,
                "starts in Idle after initialization");
            Check(
                registry.TryGet(presentation.ActivePoseId, out _),
                "initial pose is registered");

            Check(
                registry.ResolveFallback("eureka").PoseId == "neutral_2",
                "authored one-step fallback is honored");
            Check(
                registry.ResolveFallback("missing_pose").PoseId == "neutral_1",
                "missing pose falls back to the package default");

            presentation.BeginListening(PresentationCue.Empty);
            Check(
                presentation.State == PresentationState.Listening &&
                registry.TryGet(presentation.ActivePoseId, out var listeningPose) &&
                listeningPose.IdleCompatible,
                "Listening resolves an idle-compatible pose");

            presentation.BeginProcessing(new PresentationCue("concerned", "reassure"));
            Check(
                presentation.State == PresentationState.Processing &&
                presentation.ActivePoseId == "thinking",
                "Processing forces the approved thinking pose over a cue");

            presentation.BeginSpeaking(new PresentationCue("annoyed", "evaluate"));
            Check(
                presentation.State == PresentationState.Speaking &&
                presentation.ActivePoseId == "arms_folded",
                "Speaking resolves emotion and intent to arms_folded");

            presentation.BeginSpeaking(PresentationCue.Empty, "thinking");
            Check(
                presentation.ActivePoseId != "thinking",
                "an incompatible speaking pose is rejected");
            Check(
                presentation.LastResolution.Contains(
                    "incompatible-pose:thinking", StringComparison.Ordinal),
                "rejected pose is reported in diagnostics");

            presentation.BeginSpeaking(PresentationCue.Empty, "not_a_pose");
            Check(
                registry.TryGet(presentation.ActivePoseId, out _),
                "an unregistered speaking pose falls back to a registered pose");
            Check(
                presentation.LastResolution.Contains(
                    "unregistered-pose:not_a_pose", StringComparison.Ordinal),
                "unregistered pose is reported in diagnostics");

            presentation.RequestCue(new PresentationCue("confident", "explain"));
            Check(
                presentation.ActivePoseId is "talking_1" or "talking_2",
                "confident/explain resolves to an approved explanation pose");

            presentation.RequestCue(new PresentationCue("unknown_emotion", "unknown_intent"));
            Check(
                registry.TryGet(presentation.ActivePoseId, out _),
                "unknown semantic tags stay on a registered pose");

            var previous = presentation.ActivePoseId;
            for (var i = 0; i < 24; i++)
            {
                presentation.ResetToIdle();
                Check(
                    presentation.ActivePoseId != previous,
                    "idle selection never repeats the immediately previous pose");
                previous = presentation.ActivePoseId;
            }

            for (var i = 0; i < 5; i++)
            {
                presentation.BeginSpeaking(new PresentationCue("neutral", "speak"));
                presentation.EndSpeaking(interrupted: i % 2 == 0);
            }

            presentation.ResetToIdle();
            await Timer(0.7);
            Check(
                presentation.State == PresentationState.Idle,
                "rapid state changes settle back to Idle");
            Check(!crossfade.IsBusy, "renderer is not stuck mid-fade");
            Check(
                crossfade.VisibleSpriteCount == 1 && crossfade.FrontOpacity >= 0.999f,
                "settled renderer has one fully opaque layer");

            presentation.BeginSpeaking(new PresentationCue("concerned", "reassure"));
            presentation.EndSpeaking(interrupted: true);
            await Timer(0.7);
            Check(
                presentation.State == PresentationState.Idle,
                "interrupted speech settles to Idle");

            presentation.BeginSpeaking(new PresentationCue("neutral", "speak"));
            presentation.NotifyAudioFinished();
            Check(
                presentation.State == PresentationState.Settling,
                "audio completion enters Settling");
            await Timer(0.7);
            Check(
                presentation.State == PresentationState.Idle,
                "audio completion settles to Idle");

            foreach (var pose in registry.Poses)
            {
                Check(
                    presentation.InspectPose(pose.PoseId),
                    $"inspect {pose.PoseId}");
                Check(
                    presentation.ActivePoseId == pose.PoseId,
                    $"inspect {pose.PoseId} is active");
            }

            Check(
                !presentation.InspectPose("missing_pose"),
                "unknown inspection id reports false");
            Check(
                presentation.ActivePoseId == registry.DefaultPoseId,
                "unknown inspection id shows the authored default");

            presentation.ResetToIdle();
            await Timer(0.1);
            var stablePose = presentation.ActivePoseId;

            Check(projection.UseSinglePlane(true), "single-plane renderer switch succeeds");
            Check(projection.UsingSinglePlane, "projection reports single-plane mode");
            Check(
                presentation.ActivePoseId == stablePose,
                "renderer switch preserves the selected pose");
            Check(
                projection.SinglePlaneRenderer is { CurrentTexture: not null },
                "single-plane renderer received the current texture");

            presentation.BeginSpeaking(new PresentationCue("pleased", "explain"));
            await Timer(0.2);
            Check(
                projection.SinglePlaneRenderer is { IsBusy: false },
                "single-plane transition settles");

            Check(projection.UseSinglePlane(false), "two-sprite renderer switch succeeds");
            Check(
                !projection.UsingSinglePlane && crossfade.Visible,
                "production renderer is restored");

            presentation.ResetToIdle();
            await Timer(0.6);
            Check(
                crossfade.VisibleSpriteCount == 1 && crossfade.FrontOpacity >= 0.999f,
                "restored production renderer is settled and opaque");

            GD.Print(
                "zero-presentation-smoke: PASS registry/selection/states/fallback/" +
                "no-repeat/interrupt/renderers");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"zero-presentation-smoke: FAIL: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task Timer(double seconds) =>
        await ToSignal(
            GetTree().CreateTimer(seconds),
            SceneTreeTimer.SignalName.Timeout);

    private static void Check(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }

        GD.Print($"zero-presentation-smoke: ok: {label}");
    }
}
