using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Headless acceptance harness for <see cref="CharacterAnimationHost"/>.
/// It builds generated 8×8 textures at runtime, so it proves initialization,
/// selector precedence, unknown-cue fallback, frame cycling, non-loop behavior
/// and bounded fade backlog without importing or inventing production art.
/// </summary>
/// <remarks>
/// Run from the repository root:
/// <code>
/// "C:/Users/cvmat/Desktop/Godot Stuff/Godot .Net/Godot_v4.7.2-stable_mono_win64_console.exe" \
///   --headless --path game/godot \
///   res://scenes/dev/CharacterAnimationHostSmoke.tscn
/// </code>
/// The process exits 0 on success and 1 with a diagnostic on failure. This is a
/// development scene; it is not referenced by Main.tscn and must not ship.
/// </remarks>
public partial class CharacterAnimationHostSmoke : Node
{
    public override void _Ready() => _ = RunAsync();

    private async Task RunAsync()
    {
        try
        {
            var root = new Node2D { Name = "SmokeRoot" };
            AddChild(root);

            var fallbackFrame = Solid("#334455");
            var speakingFrame = Solid("#445566");
            var thinkingFrame = Solid("#556677");
            var smugFrame = Solid("#667788");
            var tauntFrame = Solid("#778899");
            var cycleFrames = new[]
            {
                Solid("#aa0000"),
                Solid("#00aa00"),
                Solid("#0000aa"),
            };
            var onceFirst = Solid("#cc8800");
            var onceLast = Solid("#8844cc");
            var fadeA = Solid("#101010");
            var fadeB = Solid("#202020");
            var fadeC = Solid("#303030");
            var fadeD = Solid("#404040");

            var fallback = Group("fallback", "*", fallbackFrame);
            var speaking = Group("speaking", "speaking", speakingFrame);
            var thinking = Group("thinking", "thinking", thinkingFrame);
            var smug = Group("smug", "speaking", smugFrame);
            smug.Cue = "smug";
            var taunting = Group("taunting", "speaking", tauntFrame);
            taunting.Emotion = "amused";
            taunting.DialogueType = "taunting";
            var cycle = Group("cycle", "cycle", 0.05, true, cycleFrames);
            var once = Group("once", "once", 0.05, false, onceFirst, onceLast);
            var a = Group("a", "a", fadeA);
            var b = Group("b", "b", fadeB);
            var c = Group("c", "c", fadeC);
            var d = Group("d", "d", fadeD);

            var renderer = new StaticPoseRenderer { Name = "StaticPoseRenderer" };
            var host = new CharacterAnimationHost
            {
                Name = "CharacterAnimationHost",
                Renderer = renderer,
                FadeSeconds = 0,
            };
            host.AddChild(renderer);
            host.PoseGroups = new Godot.Collections.Array<PoseGroup>
            {
                fallback,
                speaking,
                thinking,
                smug,
                taunting,
                cycle,
                once,
                a,
                b,
                c,
                d,
            };
            root.AddChild(host);

            Check(host.IsInitialized, "host initialized with a wildcard fallback");
            Check(host.ActiveGroupId == "fallback", "initial presentation selects fallback");
            Check(renderer.CurrentTexture == fallbackFrame, "initial frame is visible");
            Check(renderer.VisibleSpriteCount == 1, "initial renderer has exactly one sprite");

            host.SetPresentation("neutral", "none", "thinking");
            Check(host.ActiveGroupId == "thinking", "phase-specific group wins");

            host.SetPresentation("amused", "taunting", "speaking", "smug");
            Check(host.ActiveGroupId == "smug", "cue-specific group outranks phase/emotion");

            host.SetPresentation("neutral", "none", "speaking", "unknown");
            Check(host.ActiveGroupId == "speaking", "unknown cue falls back to generic group");

            var sprite3DRenderer = new Sprite3DPoseRenderer
            {
                Name = "Sprite3DPoseRenderer",
                PixelsPerMeter = 280f,
                AnchorPixelY = 6f,
                ExpectedTextureSize = new Vector2I(8, 8),
                Billboard = false,
            };
            var sprite3DHost = new CharacterAnimationHost
            {
                Name = "Sprite3DCharacterAnimationHost",
                Renderer = sprite3DRenderer,
                FadeSeconds = 0.05,
            };
            sprite3DHost.AddChild(sprite3DRenderer);
            sprite3DHost.PoseGroups = new Godot.Collections.Array<PoseGroup>
            {
                fallback,
                speaking,
            };
            root.AddChild(sprite3DHost);
            Check(sprite3DHost.IsInitialized, "Sprite3D host initializes");
            Check(
                sprite3DRenderer.CurrentTexture == fallbackFrame,
                "Sprite3D renderer presents the initial texture");
            Check(
                sprite3DRenderer.VisibleSpriteCount == 1,
                "Sprite3D renderer starts with one visible layer");
            var sprite3DChildren = sprite3DRenderer.GetChildren();
            Check(
                sprite3DChildren.Count == 2 &&
                sprite3DChildren[0] is Sprite3D &&
                sprite3DChildren[1] is Sprite3D,
                "Sprite3D renderer owns exactly two Sprite3D layers");
            var firstLayer = (Sprite3D)sprite3DChildren[0];
            Check(
                Mathf.IsEqualApprox(firstLayer.Position.Y, (6f - 8f * 0.5f) / 280f),
                "Sprite3D renderer applies the fixed texture anchor");

            sprite3DRenderer.Present(speakingFrame, 0.05);
            Check(sprite3DRenderer.IsBusy, "Sprite3D fade enters busy state");
            Check(
                sprite3DRenderer.VisibleSpriteCount == 2,
                "Sprite3D fade keeps both layers visible");
            for (var i = 0; i < 30; i++)
            {
                await NextFrame();
            }

            Check(!sprite3DRenderer.IsBusy, "Sprite3D fade settles");
            Check(
                sprite3DRenderer.CurrentTexture == speakingFrame,
                "Sprite3D fade leaves the incoming texture visible");
            Check(
                sprite3DRenderer.VisibleSpriteCount == 1,
                "Sprite3D fade settles to one visible layer");

            sprite3DRenderer.Present(fadeA, 0.05);
            sprite3DRenderer.Present(fadeB, 0.05);
            sprite3DRenderer.Present(fadeC, 0.05);
            Check(
                sprite3DRenderer.VisibleSpriteCount <= 2,
                "Sprite3D fade keeps at most two layers active");
            for (var i = 0; i < 30; i++)
            {
                await NextFrame();
            }

            Check(
                !sprite3DRenderer.IsBusy &&
                sprite3DRenderer.CurrentTexture == fadeC,
                "Sprite3D latest queued texture wins after the fade");

            host.SetPresentation("amused", "taunting", "speaking");
            Check(host.ActiveGroupId == "taunting", "emotion and dialogue selectors combine");

            host.SetIdle();
            Check(host.ActiveGroupId == "fallback", "SetIdle returns to fallback when no idle group exists");

            host.SetPresentation("neutral", "none", "cycle");
            Check(host.ActiveFrame == 0, "group change starts at frame zero");
            var seenFrames = new HashSet<int>();
            for (var i = 0; i < 90; i++)
            {
                await NextFrame();
                seenFrames.Add(host.ActiveFrame);
            }

            Check(seenFrames.SetEquals(new[] { 0, 1, 2 }), "three looping frames cycle through every frame");
            var frameBeforeRepeat = host.ActiveFrame;
            host.SetPresentation("neutral", "none", "cycle");
            Check(
                host.ActiveFrame == frameBeforeRepeat,
                "repeating the resolved group does not reset its cycle");

            host.SetPresentation("neutral", "none", "once");
            for (var i = 0; i < 90; i++)
            {
                await NextFrame();
            }

            Check(host.ActiveFrame == 1, "non-looping group stops at its final frame");
            Check(renderer.CurrentTexture == onceLast, "non-looping final texture is visible");

            host.FadeSeconds = 0.05;
            host.SetPresentation("neutral", "none", "a");
            host.SetPresentation("neutral", "none", "b");
            host.SetPresentation("neutral", "none", "c");
            host.SetPresentation("neutral", "none", "d");
            Check(renderer.VisibleSpriteCount <= 2, "a fade keeps at most two sprites active");
            for (var i = 0; i < 30; i++)
            {
                await NextFrame();
            }

            Check(!renderer.IsBusy, "fade backlog settles");
            Check(host.ActiveGroupId == "d", "host retains the latest requested group");
            Check(renderer.CurrentTexture == fadeD, "latest queued texture wins after the fade");
            Check(renderer.VisibleSpriteCount == 1, "settled fade leaves one visible sprite");

            GD.Print(
                "character-animation-host-smoke: PASS initialize/select/cycle/nonloop/fade-backlog/sprite3d");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"character-animation-host-smoke: FAIL: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task NextFrame() =>
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static PoseGroup Group(
        string id,
        string phase,
        params Texture2D[] frames) =>
        Group(id, phase, 2.5, true, frames);

    private static PoseGroup Group(
        string id,
        string phase,
        double holdSeconds,
        bool loop,
        params Texture2D[] frames)
    {
        var group = new PoseGroup
        {
            Id = id,
            Phase = phase,
            HoldSeconds = holdSeconds,
            Loop = loop,
        };
        foreach (var frame in frames)
        {
            group.Frames.Add(frame);
        }

        return group;
    }

    private static Texture2D Solid(string rgb)
    {
        var image = Image.CreateEmpty(8, 8, false, Image.Format.Rgba8);
        image.Fill(new Color(rgb));
        return ImageTexture.CreateFromImage(image);
    }

    private static void Check(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }

        GD.Print($"character-animation-host-smoke: ok: {label}");
    }
}
