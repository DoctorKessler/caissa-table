using System;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Reusable production Zero character: the approved silhouette package presented
/// by <see cref="Sprite3DPoseRenderer"/>, selected by
/// <see cref="CharacterPresentationController"/> and driven through the existing
/// <see cref="CharacterAnimationHost"/>.
/// </summary>
/// <remarks>
/// <para>
/// Place this scene at an environment-owned marker with its local origin at the
/// character's feet. The manifest texture-foot anchor, 500x700 canvas and 280
/// px/m scale are applied to every pose, so switching poses cannot move or
/// rescale the character. The scene builds one host group per registered pose;
/// the controller never invents or loads a texture.
/// </para>
/// <para>
/// The manifest and registry are loaded in <c>_EnterTree</c> so the host sees
/// its pose groups before its own <c>_Ready</c> runs. A load or validation
/// failure leaves the scene inert with a logged error rather than presenting an
/// invisible or arbitrary character.
/// </para>
/// </remarks>
[GlobalClass]
public partial class ZeroProjection : Node3D
{
    public const string DefaultManifestPath = "res://assets/poses/zero/manifest.json";
    public const string DefaultRegistryPath = "res://assets/poses/zero/registry.json";

    /// <summary>Approved silhouette package manifest.</summary>
    [Export] public string ManifestPath { get; set; } = DefaultManifestPath;

    /// <summary>Semantic registry that joins the manifest to selection data.</summary>
    [Export] public string RegistryPath { get; set; } = DefaultRegistryPath;

    /// <summary>Start with the optional single-plane comparison renderer.</summary>
    [Export] public bool UseSinglePlaneAtStart { get; set; }

    /// <summary>Use the approved three-dimensional morph model in the playable stage.</summary>
    [Export] public bool Use3DPoses { get; set; }

    /// <summary>Validated registry, or null after a load error.</summary>
    public CharacterPoseRegistry? Registry { get; private set; }

    /// <summary>Existing animation host that owns pose presentation.</summary>
    public CharacterAnimationHost? Host { get; private set; }

    /// <summary>Semantic lifecycle controller.</summary>
    public CharacterPresentationController? Presentation { get; private set; }

    /// <summary>Established two-sprite production renderer.</summary>
    public Sprite3DPoseRenderer? CrossfadeRenderer { get; private set; }

    /// <summary>Optional single-plane comparison renderer.</summary>
    public Sprite3DSinglePlanePoseRenderer? SinglePlaneRenderer { get; private set; }
    public Zero3DPoseRenderer? ModelRenderer { get; private set; }

    /// <summary>True when the single-plane prototype is currently bound.</summary>
    public bool UsingSinglePlane { get; private set; }

    /// <summary>Empty when the scene is ready; otherwise the load/validation error.</summary>
    public string Error { get; private set; } = string.Empty;

    /// <summary>True once the controller accepted the host and registry.</summary>
    public bool IsInitialized => Presentation?.IsInitialized == true;

    /// <summary>Currently requested registered pose id.</summary>
    public string CurrentPoseId => Presentation?.ActivePoseId ?? string.Empty;

    public override void _EnterTree()
    {
        Host = GetNodeOrNull<CharacterAnimationHost>("CharacterAnimationHost");
        // The renderer is a sibling of the Node2D host so it inherits this
        // Node3D's placement. A CanvasItem parent would reset its 3D transform
        // to the world origin.
        CrossfadeRenderer = GetNodeOrNull<Sprite3DPoseRenderer>("Sprite3DPoseRenderer");
        Presentation = GetNodeOrNull<CharacterPresentationController>(
            "CharacterPresentationController");

        if (Host is null || CrossfadeRenderer is null || Presentation is null)
        {
            Error = "ZeroProjection.tscn is missing its host, renderer or controller child.";
            GD.PushError(Error);
            return;
        }

        try
        {
            Registry = CharacterPoseRegistry.Load(ManifestPath, RegistryPath);
        }
        catch (Exception error)
        {
            Error = error.Message;
            GD.PushError($"zero-projection: {error.Message}");
            return;
        }

        Host.Renderer = CrossfadeRenderer;
        CrossfadeRenderer.PixelsPerMeter = Registry.PixelsPerMeter;
        CrossfadeRenderer.AnchorPixelY = Registry.AnchorPixelY;
        CrossfadeRenderer.ExpectedTextureSize = Registry.CanvasSize;
        // The production camera and the character's facing direction are fixed;
        // a billboard would tilt the silhouette when the camera breathes.
        CrossfadeRenderer.Billboard = false;
        CrossfadeRenderer.RenderPriority = 1;
        Host.FadeSeconds = Math.Clamp(Presentation.TransitionSeconds, 0.0, 1.0);
        BuildPoseGroups();
    }

    public override void _Ready()
    {
        if (Error.Length > 0 || Registry is null || Host is null || Presentation is null || CrossfadeRenderer is null)
        {
            return;
        }

        if (!Host.IsInitialized)
        {
            Error = "CharacterAnimationHost did not initialize from the pose groups.";
            GD.PushError($"zero-projection: {Error}");
            return;
        }

        SinglePlaneRenderer = new Sprite3DSinglePlanePoseRenderer
        {
            Name = "Sprite3DSinglePlanePoseRenderer",
            PixelsPerMeter = Registry.PixelsPerMeter,
            AnchorPixelY = Registry.AnchorPixelY,
            ExpectedTextureSize = Registry.CanvasSize,
            Billboard = false,
            RenderPriority = 1,
            Visible = false,
        };
        AddChild(SinglePlaneRenderer);

        if (!Presentation.Initialize(Host, Registry))
        {
            Error = "CharacterPresentationController did not accept the host and registry.";
            GD.PushError($"zero-projection: {Error}");
            return;
        }

        if (Use3DPoses)
        {
            ModelRenderer = new Zero3DPoseRenderer { Name = "Zero3DPoseRenderer" };
            AddChild(ModelRenderer);
            if (!ModelRenderer.Initialize(Registry) || !Host.TryRebindRenderer(ModelRenderer))
            {
                Error = "The 3D pose model could not be loaded or bound.";
                GD.PushError($"zero-projection: {Error}");
                return;
            }
            CrossfadeRenderer.Visible = false;
            Presentation.RefreshPose();
        }

        AddToGroup("zero_projection");
        if (UseSinglePlaneAtStart && !Use3DPoses)
        {
            UseSinglePlane(true);
        }

        GD.Print(
            $"zero-projection: poses={Registry.Poses.Count} " +
            $"default={Registry.DefaultPoseId} " +
            $"canvas={Registry.CanvasSize.X}x{Registry.CanvasSize.Y} " +
            $"anchor_pixel_y={Registry.AnchorPixelY} " +
            $"pixels_per_meter={Registry.PixelsPerMeter} " +
            $"origin={GlobalPosition}");
    }

    /// <summary>
    /// Switch between the established two-sprite fade and the optional
    /// single-plane mask renderer. The active registered pose is re-presented on
    /// the new renderer without changing selection or position.
    /// </summary>
    public bool UseSinglePlane(bool enabled)
    {
        if (!IsInitialized ||
            Host is null ||
            Presentation is null ||
            CrossfadeRenderer is null ||
            SinglePlaneRenderer is null)
        {
            return false;
        }

        if (enabled == UsingSinglePlane)
        {
            return true;
        }

        var target = enabled ? (Node)SinglePlaneRenderer : CrossfadeRenderer;
        if (!Host.TryRebindRenderer(target))
        {
            return false;
        }

        CrossfadeRenderer.Visible = !enabled;
        SinglePlaneRenderer.Visible = enabled;
        UsingSinglePlane = enabled;
        Presentation.RefreshPose();
        return true;
    }

    /// <summary>Present one registered pose for development inspection.</summary>
    public bool InspectPose(string poseId) => Presentation?.InspectPose(poseId) ?? false;

    /// <summary>Change the fade duration on the host and controller.</summary>
    public void SetTransitionSeconds(double seconds) =>
        Presentation?.SetTransitionSeconds(seconds);

    private void BuildPoseGroups()
    {
        if (Registry is null || Host is null)
        {
            return;
        }

        var groups = new Godot.Collections.Array<PoseGroup>();
        var fallback = Registry.ResolveFallback(Registry.DefaultPoseId);
        groups.Add(Group("__fallback", string.Empty, fallback.Texture));
        foreach (var pose in Registry.Poses)
        {
            groups.Add(Group(pose.PoseId, pose.PoseId, pose.Texture));
        }

        Host.PoseGroups = groups;
    }

    private static PoseGroup Group(string id, string cue, Texture2D texture)
    {
        var group = new PoseGroup
        {
            Id = id,
            Emotion = "*",
            DialogueType = "*",
            Phase = "*",
            Cue = cue,
            HoldSeconds = 1.0,
            Loop = false,
        };
        group.Frames.Add(texture);
        return group;
    }
}
