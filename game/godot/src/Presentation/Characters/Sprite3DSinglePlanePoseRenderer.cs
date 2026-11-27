using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Optional single-plane silhouette renderer used to evaluate whether the
/// two-layer <see cref="Sprite3DPoseRenderer"/> alpha cross-fade is preferable.
/// It draws every approved pose through one quad and one shader, so there is no
/// second sprite to sort and no global mid-fade transparency.
/// </summary>
/// <remarks>
/// <para>
/// The quad uses the same package scale and texture-foot anchor as
/// <see cref="Sprite3DPoseRenderer"/>: <see cref="PixelsPerMeter"/> and
/// <see cref="AnchorPixelY"/> come from the manifest, and the transparent canvas
/// padding is preserved. The quad size is the manifest canvas divided by the
/// package scale, so switching renderers cannot move or resize the character.
/// </para>
/// <para>
/// This renderer is a development comparison path until comparative testing
/// shows a replacement is preferable. It does not support Sprite3D's built-in
/// billboard mode; the production camera is fixed, and
/// <see cref="Billboard"/> rotates the quad toward the viewport camera instead.
/// </para>
/// </remarks>
[GlobalClass]
public partial class Sprite3DSinglePlanePoseRenderer : Node3D, IPoseRenderer
{
    private const string DefaultShaderPath =
        "res://src/Presentation/Characters/PoseSinglePlaneMask.gdshader";

    /// <summary>World units per texture pixel; the zero package uses 280.</summary>
    [Export(PropertyHint.Range, "1,4000,0.1,or_greater")]
    public float PixelsPerMeter { get; set; } = 280f;

    /// <summary>Texture row of the character's world origin, measured from the top.</summary>
    [Export(PropertyHint.Range, "0,8000,1,or_greater")]
    public float AnchorPixelY { get; set; } = 616f;

    /// <summary>Canvas size enforced for every presented texture.</summary>
    [Export] public Vector2I ExpectedTextureSize { get; set; } = new(500, 700);

    /// <summary>Rotate the quad's vertical axis toward the active camera.</summary>
    [Export] public bool Billboard { get; set; } = true;

    /// <summary>Transparent-pass ordering; higher values draw in front.</summary>
    [Export(PropertyHint.Range, "-128,128,1")]
    public int RenderPriority { get; set; }

    /// <summary>Shader used for the one-plane mask transition.</summary>
    [Export] public string ShaderPath { get; set; } = DefaultShaderPath;

    private MeshInstance3D _quad = null!;
    private ShaderMaterial _material = null!;
    private Texture2D? _from;
    private Texture2D? _to;
    private Texture2D? _queued;
    private double _queuedFade;
    private Tween? _tween;
    private bool _busy;
    private float _blend;

    /// <inheritdoc />
    public bool IsBusy => _busy;

    /// <summary>The incoming (or settled) texture.</summary>
    public Texture2D? CurrentTexture => _to;

    /// <summary>Texture selected by the shader's mask comparison.</summary>
    public Texture2D? FrontTexture => _to;

    /// <summary>Texture being dissolved away, or the settled texture when idle.</summary>
    public Texture2D? BackTexture => _from;

    /// <summary>A single plane is always a fully opaque draw.</summary>
    public float FrontOpacity => 1f;

    /// <summary>There is no second layer to accumulate alpha.</summary>
    public float BackOpacity => 0f;

    /// <summary>Number of visible pose planes; one when ready.</summary>
    public int VisibleSpriteCount => _quad is null ? 0 : 1;

    /// <summary>Current ordered-dissolve threshold in the range 0..1.</summary>
    public float Blend => _blend;

    public override void _Ready()
    {
        if (!float.IsFinite(PixelsPerMeter) || PixelsPerMeter <= 0f)
        {
            GD.PushError("Sprite3DSinglePlanePoseRenderer requires a positive PixelsPerMeter.");
            SetProcess(false);
            return;
        }

        if (!float.IsFinite(AnchorPixelY))
        {
            GD.PushError("Sprite3DSinglePlanePoseRenderer requires a finite AnchorPixelY.");
            SetProcess(false);
            return;
        }

        var shader = GD.Load<Shader>(ShaderPath);
        if (shader is null)
        {
            GD.PushError($"Could not load single-plane pose shader {ShaderPath}");
            SetProcess(false);
            return;
        }

        _material = new ShaderMaterial
        {
            Shader = shader,
            RenderPriority = RenderPriority,
        };

        var blank = BlankTexture();
        _from = blank;
        _to = blank;
        _material.SetShaderParameter("texture_a", blank);
        _material.SetShaderParameter("texture_b", blank);
        _material.SetShaderParameter("blend", 0f);

        var width = ExpectedTextureSize.X / PixelsPerMeter;
        var height = ExpectedTextureSize.Y / PixelsPerMeter;
        _quad = new MeshInstance3D
        {
            Name = "PosePlane",
            Mesh = new QuadMesh { Size = new Vector2(width, height) },
            MaterialOverride = _material,
            Position = new Vector3(
                0f,
                (AnchorPixelY - ExpectedTextureSize.Y * 0.5f) / PixelsPerMeter,
                0f),
        };
        AddChild(_quad);
        SetProcess(Billboard);
    }

    /// <inheritdoc />
    public void Present(Texture2D texture, double fadeSeconds)
    {
        if (_quad is null || _material is null)
        {
            GD.PushError(
                "Sprite3DSinglePlanePoseRenderer.Present requires _Ready to run first.");
            return;
        }

        if (texture.GetWidth() != ExpectedTextureSize.X ||
            texture.GetHeight() != ExpectedTextureSize.Y)
        {
            GD.PushError(
                "Sprite3DSinglePlanePoseRenderer rejected a texture with the wrong canvas " +
                $"size (expected {ExpectedTextureSize.X}x{ExpectedTextureSize.Y}).");
            return;
        }

        if (_busy)
        {
            _queued = texture;
            _queuedFade = fadeSeconds;
            return;
        }

        if (_to == texture)
        {
            return;
        }

        if (_to is null ||
            !double.IsFinite(fadeSeconds) ||
            fadeSeconds <= 0)
        {
            ApplyPair(texture, texture);
            return;
        }

        _busy = true;
        _from = _to;
        _to = texture;
        _material.SetShaderParameter("texture_a", _from);
        _material.SetShaderParameter("texture_b", _to);
        SetBlend(0f);
        _tween = CreateTween();
        _tween
            .TweenMethod(Callable.From<float>(SetBlend), 0f, 1f, fadeSeconds)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        _tween.Finished += FinishFade;
    }

    public override void _Process(double delta)
    {
        if (!Billboard || _quad is null)
        {
            return;
        }

        var camera = GetViewport()?.GetCamera3D();
        if (camera is null)
        {
            return;
        }

        var direction = camera.GlobalPosition - GlobalPosition;
        direction.Y = 0f;
        if (direction.LengthSquared() > 0.0001f)
        {
            Rotation = new Vector3(0f, Mathf.Atan2(direction.X, direction.Z), 0f);
        }
    }

    public override void _ExitTree()
    {
        _tween?.Kill();
        _tween = null;
        _queued = null;
        _busy = false;
    }

    private void FinishFade()
    {
        _from = _to;
        ApplyPair(_to!, _to!);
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

    private void ApplyPair(Texture2D from, Texture2D to)
    {
        _from = from;
        _to = to;
        _material.SetShaderParameter("texture_a", from);
        _material.SetShaderParameter("texture_b", to);
        SetBlend(0f);
    }

    private void SetBlend(float value)
    {
        _blend = Mathf.Clamp(value, 0f, 1f);
        if (_material is not null)
        {
            _material.SetShaderParameter("blend", _blend);
        }
    }

    private static Texture2D BlankTexture()
    {
        var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.SetPixel(0, 0, Colors.Transparent);
        return ImageTexture.CreateFromImage(image);
    }
}
