using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Presents a selected silhouette in the existing 3D scene through two
/// <see cref="Sprite3D"/> layers. Place this node at the character's feet and
/// present the package's full-canvas textures; the exported anchor keeps the
/// feet at the local origin without cropping the transparent padding.
/// </summary>
/// <remarks>
/// <para>
/// The front layer is the visible pose; the back layer is used only during a
/// transition. Both layers fade at the same time, and at most one latest
/// request is queued while a fade is running. This mirrors the 2D
/// <see cref="StaticPoseRenderer"/> contract so the host's selection and
/// cycling behavior is unchanged.
/// </para>
/// <para>
/// The sprite is intentionally unlit, transparent and billboarded by default.
/// Disable <see cref="Billboard"/> when the camera and the character's facing
/// direction are fixed. <see cref="PixelsPerMeter"/> and
/// <see cref="AnchorPixelY"/> must match the package manifest's anchor block.
/// </para>
/// </remarks>
[GlobalClass]
public partial class Sprite3DPoseRenderer : Node3D, IPoseRenderer
{
    /// <summary>World units per texture pixel; the zero package uses 280.</summary>
    [Export(PropertyHint.Range, "1,4000,0.1,or_greater")]
    public float PixelsPerMeter { get; set; } = 280f;

    /// <summary>
    /// Texture row of the character's world origin, measured from the top.
    /// The zero package records 616 for its 500x700 canvases.
    /// </summary>
    [Export(PropertyHint.Range, "0,8000,1,or_greater")]
    public float AnchorPixelY { get; set; } = 616f;

    /// <summary>Canvas size enforced for every presented texture.</summary>
    [Export] public Vector2I ExpectedTextureSize { get; set; } = new(500, 700);

    /// <summary>Keep the sprite facing the camera in a freely moving 3D view.</summary>
    [Export] public bool Billboard { get; set; } = true;

    /// <summary>Render priority; higher values draw in front of lower ones.</summary>
    [Export(PropertyHint.Range, "-128,128,1")]
    public int RenderPriority { get; set; }

    private Sprite3D _front = null!;
    private Sprite3D _back = null!;
    private Texture2D? _queued;
    private double _queuedFade;
    private Tween? _tween;
    private bool _busy;

    /// <inheritdoc />
    public bool IsBusy => _busy;

    /// <summary>The texture on the visible sprite, or null before _Ready.</summary>
    public Texture2D? CurrentTexture => _front is null ? null : _front.Texture;

    /// <summary>Texture on the front layer, including during a fade.</summary>
    public Texture2D? FrontTexture => _front is null ? null : _front.Texture;

    /// <summary>Texture on the back layer, or null while settled.</summary>
    public Texture2D? BackTexture => _back is null ? null : _back.Texture;

    /// <summary>Front-layer opacity for preview diagnostics.</summary>
    public float FrontOpacity => _front is null ? 0f : _front.Modulate.A;

    /// <summary>Back-layer opacity for preview diagnostics.</summary>
    public float BackOpacity => _back is null ? 0f : _back.Modulate.A;

    /// <summary>Number of sprite layers currently visible; one when settled.</summary>
    public int VisibleSpriteCount =>
        (_front is not null && _front.Visible ? 1 : 0) +
        (_back is not null && _back.Visible ? 1 : 0);

    public override void _Ready()
    {
        if (!float.IsFinite(PixelsPerMeter) || PixelsPerMeter <= 0f)
        {
            GD.PushError("Sprite3DPoseRenderer requires a positive PixelsPerMeter.");
            SetProcess(false);
            return;
        }

        if (!float.IsFinite(AnchorPixelY))
        {
            GD.PushError("Sprite3DPoseRenderer requires a finite AnchorPixelY.");
            SetProcess(false);
            return;
        }

        _front = CreateLayer("PoseA", true);
        _back = CreateLayer("PoseB", false);
        AddChild(_front);
        AddChild(_back);
    }

    /// <inheritdoc />
    public void Present(Texture2D texture, double fadeSeconds)
    {
        if (_front is null || _back is null)
        {
            GD.PushError(
                "Sprite3DPoseRenderer.Present requires _Ready to run first.");
            return;
        }

        if (!HasExpectedSize(texture))
        {
            GD.PushError(
                "Sprite3DPoseRenderer rejected a texture with the wrong canvas " +
                $"size (expected {ExpectedTextureSize.X}x{ExpectedTextureSize.Y}).");
            return;
        }

        if (_busy)
        {
            _queued = texture;
            _queuedFade = fadeSeconds;
            return;
        }

        if (_front.Texture == texture)
        {
            return;
        }

        if (_front.Texture is null ||
            !double.IsFinite(fadeSeconds) ||
            fadeSeconds <= 0)
        {
            ApplyTexture(_front, texture);
            _front.Modulate = Colors.White;
            _front.RenderPriority = RenderPriority;
            _back.RenderPriority = RenderPriority;
            _front.Show();
            _back.Hide();
            _back.Texture = null;
            return;
        }

        _busy = true;
        ApplyTexture(_back, texture);
        _back.Modulate = new Color(1, 1, 1, 0);
        _front.RenderPriority = RenderPriority;
        _back.RenderPriority = Mathf.Min(RenderPriority + 1, 128);
        _back.Show();
        // The incoming pose must draw over the outgoing pose regardless of
        // which child index the previous fade left behind.
        MoveChild(_back, GetChildCount() - 1);
        _tween = CreateTween().SetParallel(true)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        _tween.TweenProperty(_front, "modulate:a", 0.0f, fadeSeconds);
        _tween.TweenProperty(_back, "modulate:a", 1.0f, fadeSeconds);
        _tween.Finished += FinishFade;
    }

    private Sprite3D CreateLayer(string name, bool visible)
    {
        var layer = new Sprite3D
        {
            Name = name,
            Centered = true,
            Visible = visible,
            Transparent = true,
            Shaded = false,
            DoubleSided = true,
            NoDepthTest = false,
            AlphaCut = SpriteBase3D.AlphaCutMode.Disabled,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
            Billboard = Billboard
                ? BaseMaterial3D.BillboardModeEnum.Enabled
                : BaseMaterial3D.BillboardModeEnum.Disabled,
            RenderPriority = RenderPriority,
        };
        return layer;
    }

    private bool HasExpectedSize(Texture2D texture) =>
        texture.GetWidth() == ExpectedTextureSize.X &&
        texture.GetHeight() == ExpectedTextureSize.Y;

    private void ApplyTexture(Sprite3D layer, Texture2D texture)
    {
        var pixelSize = 1f / PixelsPerMeter;
        layer.Texture = texture;
        layer.PixelSize = pixelSize;
        // Centered sprites put the canvas midpoint at this node. Shift the
        // midpoint above the feet by the manifest's world-origin row so the
        // fixed transparent padding remains part of the sprite.
        layer.Position = new Vector3(
            0f,
            (AnchorPixelY - texture.GetHeight() * 0.5f) * pixelSize,
            0f);
    }

    private void FinishFade()
    {
        _front.Hide();
        _front.Texture = null;
        (_front, _back) = (_back, _front);
        _front.Modulate = Colors.White;
        _front.RenderPriority = RenderPriority;
        _back.RenderPriority = RenderPriority;
        _busy = false;
        _tween = null;

        var next = _queued;
        var fade = _queuedFade;
        _queued = null;
        if (next is not null)
        {
            Present(next, fade);
        }
    }

    public override void _ExitTree()
    {
        _tween?.Kill();
        _tween = null;
        _queued = null;
        _busy = false;
    }
}
