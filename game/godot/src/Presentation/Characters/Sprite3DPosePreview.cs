using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Development-only 3D stage for visually checking the exported silhouette
/// package and two-layer <see cref="Sprite3DPoseRenderer"/> fade.
/// </summary>
/// <remarks>
/// The scene reads the package manifest for the shared texture anchor, expected
/// canvas size, camera target and orthographic scale. It places the renderer at
/// a clean preview origin in the established blockout room, keeps the approved
/// export camera framing (the sprite is not re-rendered or rescaled), and cycles
/// two manifest poses through <see cref="CharacterAnimationHost"/>.
///
/// Run from the repository root:
/// <code>
/// Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
///   res://scenes/dev/Sprite3DPosePreview.tscn
/// </code>
/// Press Space to pause host cycling while inspecting a pose. Set
/// <c>CAISSA_POSE_PREVIEW_CAPTURE=1</c> to save a frame to
/// <c>artifacts/sprite3d_pose_preview.png</c> and quit; this is for headless
/// smoke or review automation. It does not alter the package or production
/// scene.
/// </remarks>
public partial class Sprite3DPosePreview : Node3D
{
    private const string DefaultManifestPath = "res://assets/poses/zero/manifest.json";
    private const float PreviewCameraZ = 3.2f;
    private const float HoldSeconds = 1.0f;
    private const float FadeSeconds = 1.4f;
    private const float TableTop = 0.753f;

    [Export] public string ManifestPath { get; set; } = DefaultManifestPath;
    [Export] public string PoseAId { get; set; } = "neutral_1";
    [Export] public string PoseBId { get; set; } = "eureka";
    [Export] public Vector3 PreviewOrigin { get; set; } = Vector3.Zero;

    private Sprite3DPoseRenderer _renderer = null!;
    private CharacterAnimationHost _host = null!;
    private Texture2D _textureA = null!;
    private Texture2D _textureB = null!;
    private Label _hud = null!;
    private PreviewManifest _manifest = null!;
    private bool _paused;

    public override void _Ready()
    {
        try
        {
            _manifest = LoadManifest(ManifestPath);
            BuildEnvironment();
            BuildPreviewCharacters();
            BuildPreviewCamera();
            BuildHud();

            if (System.Environment.GetEnvironmentVariable(
                    "CAISSA_POSE_PREVIEW_CAPTURE") == "1")
            {
                _ = CaptureAsync();
            }
        }
        catch (Exception error)
        {
            GD.PushError($"sprite3d pose preview failed: {error}");
            ShowFailure(error.Message);
        }
    }

    public override void _Process(double delta)
    {
        if (_hud is null || _host is null || _renderer is null)
        {
            return;
        }

        var front = _renderer.FrontTexture;
        var back = _renderer.BackTexture;
        var status = _paused ? "PAUSED" : "cycling";
        _hud.Text =
            "ZERO · 3D pose preview\n" +
            $"manifest: {_manifest.Poses.Count} poses · " +
            $"anchor {_manifest.AnchorPixelX},{_manifest.AnchorPixelY} · " +
            $"{_manifest.PixelsPerMeter:0.#} px/m\n" +
            $"camera: ortho {_manifest.OrthographicScale:0.##} · " +
            $"target {_manifest.CameraTargetY:0.##} · framing fixed\n" +
            $"origin {PreviewOrigin.X:0.##},{PreviewOrigin.Y:0.##}," +
            $"{PreviewOrigin.Z:0.##} · frame {_host.ActiveFrame + 1}/2 · " +
            $"fade {(FadeSeconds):0.##}s\n" +
            $"front {LabelFor(front)} {_renderer.FrontOpacity:0.00} · " +
            $"back {LabelFor(back)} {_renderer.BackOpacity:0.00}\n" +
            $"layers {_renderer.VisibleSpriteCount} · busy {_renderer.IsBusy} · " +
            $"{status}\n" +
            "SPACE pause · dev only";
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey
            {
                Pressed: true,
                Echo: false,
                Keycode: Key.Space,
            })
        {
            return;
        }

        if (_host is null || _renderer is null)
        {
            return;
        }

        _paused = !_paused;
        _host.SetProcess(!_paused);
        GetViewport().SetInputAsHandled();
        GD.Print($"sprite3d-preview paused={_paused}");
    }

    private void BuildPreviewCharacters()
    {
        var poseA = FindPose(PoseAId);
        var poseB = FindPose(PoseBId);
        if (poseA.Id == poseB.Id)
        {
            throw new InvalidOperationException(
                "PoseAId and PoseBId must be different for a visible fade.");
        }

        _textureA = LoadTexture(poseA);
        _textureB = LoadTexture(poseB);

        _renderer = new Sprite3DPoseRenderer
        {
            Name = "Sprite3DPoseRenderer",
            PixelsPerMeter = _manifest.PixelsPerMeter,
            AnchorPixelY = _manifest.AnchorPixelY,
            ExpectedTextureSize = new Vector2I(
                _manifest.CanvasWidth,
                _manifest.CanvasHeight),
            Billboard = true,
            RenderPriority = 1,
            Position = PreviewOrigin,
        };

        _host = new CharacterAnimationHost
        {
            Name = "PreviewAnimationHost",
            Renderer = _renderer,
            FadeSeconds = FadeSeconds,
        };
        _host.AddChild(_renderer);

        var group = new PoseGroup
        {
            Id = "sprite3d-preview",
            Emotion = "*",
            DialogueType = "*",
            Phase = "*",
            Cue = "",
            HoldSeconds = HoldSeconds,
            Loop = true,
        };
        group.Frames.Add(_textureA);
        group.Frames.Add(_textureB);
        _host.PoseGroups = new Godot.Collections.Array<PoseGroup> { group };
        AddChild(_host);
        _host.SetPresentation("neutral", "none", "preview");
        GD.Print(
            $"sprite3d-preview: poses={poseA.Id},{poseB.Id} " +
            $"anchor=({_manifest.AnchorPixelX},{_manifest.AnchorPixelY}) " +
            $"pixels_per_meter={_manifest.PixelsPerMeter} " +
            $"origin={PreviewOrigin}");
    }

    private void BuildPreviewCamera()
    {
        var camera = new Camera3D
        {
            Name = "PreviewCamera",
            Projection = Camera3D.ProjectionType.Orthogonal,
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Size = _manifest.OrthographicScale,
            Near = 0.05f,
            Far = 100f,
            Position = new Vector3(0f, _manifest.CameraHeightY, PreviewCameraZ),
        };
        AddChild(camera);
        camera.LookAt(
            new Vector3(0f, _manifest.CameraTargetY, PreviewOrigin.Z),
            Vector3.Up);
        camera.Current = true;
    }

    private void BuildEnvironment()
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("#050403"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("#6d6459"),
            AmbientLightEnergy = 0.45f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        AddChild(new WorldEnvironment { Environment = environment });

        var light = new DirectionalLight3D
        {
            Name = "PreviewKey",
            RotationDegrees = new Vector3(-45f, -30f, 0f),
            LightColor = new Color("#ffe0ba"),
            LightEnergy = 1.6f,
            ShadowEnabled = false,
        };
        AddChild(light);

        var room = new Node3D { Name = "RoomBlockout" };
        AddChild(room);
        var wall = Matte("#3d3935", 0.85f);
        var floor = Matte("#2a2724", 0.80f);
        Box(room, "Floor", new Vector3(3.30f, 0.10f, 4.0f),
            new Vector3(0f, -0.05f, -0.70f), floor);
        Box(room, "WallLeft", new Vector3(0.10f, 2.48f, 4.0f),
            new Vector3(-1.65f, 1.24f, -0.70f), wall);
        Box(room, "WallRight", new Vector3(0.10f, 2.48f, 4.0f),
            new Vector3(1.65f, 1.24f, -0.70f), wall);
        Box(room, "BackWall", new Vector3(3.30f, 2.48f, 0.10f),
            new Vector3(0f, 1.24f, -2.70f), wall);

        var table = new Node3D { Name = "TableBlockout" };
        AddChild(table);
        var wood = Matte("#4a3524", 0.55f);
        Box(table, "Top", new Vector3(1.46f, 0.06f, 0.62f),
            new Vector3(0f, TableTop - 0.03f, -1.0f), wood);
        foreach (var x in new[] { -0.65f, 0.65f })
        {
            foreach (var z in new[] { -0.24f, 0.24f })
            {
                Box(table, $"Leg{x}{z}", new Vector3(0.08f, 0.72f, 0.08f),
                    new Vector3(x, 0.36f, -1.0f + z),
                    Matte("#3b2a1c", 0.6f));
            }
        }

        var board = new Node3D
        {
            Name = "BoardBlockout",
            Position = new Vector3(0f, TableTop, -1.0f),
        };
        AddChild(board);
        var frame = Matte("#2a1d14", 0.6f);
        const float lip = 0.025f;
        Box(board, "FrameFront", new Vector3(0.44f, lip, lip),
            new Vector3(0f, lip / 2f, 0.2325f), frame);
        Box(board, "FrameBack", new Vector3(0.44f, lip, lip),
            new Vector3(0f, lip / 2f, -0.2325f), frame);
        Box(board, "FrameLeft", new Vector3(lip, lip, 0.49f),
            new Vector3(-0.2325f, lip / 2f, 0f), frame);
        Box(board, "FrameRight", new Vector3(lip, lip, 0.49f),
            new Vector3(0.2325f, lip / 2f, 0f), frame);
        var surface = new MeshInstance3D
        {
            Name = "PlayingSurface",
            Mesh = new PlaneMesh { Size = new Vector2(0.44f, 0.44f) },
            Position = new Vector3(0f, 0.0156f, 0f),
            MaterialOverride = Checker(),
        };
        board.AddChild(surface);

        // A neutral contrast card keeps the pure-black silhouette readable in
        // the dark room; it is dev-only and sits behind the table.
        var card = new MeshInstance3D
        {
            Name = "PreviewBackdrop",
            Mesh = new BoxMesh { Size = new Vector3(2.2f, 2.7f, 0.02f) },
            Position = new Vector3(0f, 1.0f, -1.85f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color("#4d535b"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        AddChild(card);

        var anchor = new Node3D
        {
            Name = "PreviewAnchor",
            Position = PreviewOrigin + new Vector3(0f, 0f, -0.02f),
        };
        AddChild(anchor);
        var gold = Gold();
        Box(anchor, "AnchorFloor", new Vector3(0.70f, 0.004f, 0.006f),
            new Vector3(0f, 0.004f, 0f), gold);
        Box(anchor, "AnchorTickLeft", new Vector3(0.006f, 0.24f, 0.006f),
            new Vector3(-0.35f, 0.12f, 0f), gold);
        Box(anchor, "AnchorTickRight", new Vector3(0.006f, 0.24f, 0.006f),
            new Vector3(0.35f, 0.12f, 0f), gold);
        Box(anchor, "AnchorTickCenter", new Vector3(0.006f, 0.42f, 0.006f),
            new Vector3(0f, 0.21f, 0f), gold);
    }

    private void BuildHud()
    {
        var layer = new CanvasLayer { Name = "PreviewHud", Layer = 10 };
        AddChild(layer);

        var panel = new PanelContainer
        {
            Name = "InfoPanel",
            Position = new Vector2(18f, 18f),
            CustomMinimumSize = new Vector2(350f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.02f, 0.025f, 0.88f),
            BorderColor = new Color("#5e5140"),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        });
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 12);
        margin.AddThemeConstantOverride("margin_right", 12);
        margin.AddThemeConstantOverride("margin_top", 10);
        margin.AddThemeConstantOverride("margin_bottom", 10);
        panel.AddChild(margin);

        _hud = new Label
        {
            Name = "PreviewStatus",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hud.AddThemeFontSizeOverride("font_size", 12);
        _hud.AddThemeColorOverride("font_color", new Color("#e8dcc8"));
        margin.AddChild(_hud);
        layer.AddChild(panel);
    }

    private void ShowFailure(string message)
    {
        var layer = new CanvasLayer { Layer = 10 };
        AddChild(layer);
        var label = new Label
        {
            Text = $"Sprite3D pose preview failed:\n{message}",
            Position = new Vector2(24f, 24f),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(700f, 0f),
        };
        label.AddThemeColorOverride("font_color", new Color("#ff9a8a"));
        layer.AddChild(label);
    }

    private Texture2D LoadTexture(ManifestPose pose)
    {
        var path = ManifestDirectory() + pose.Texture;
        var texture = GD.Load<Texture2D>(path);
        if (texture is null)
        {
            throw new InvalidOperationException($"Could not load pose texture {path}");
        }

        return texture;
    }

    private ManifestPose FindPose(string id)
    {
        foreach (var pose in _manifest.Poses)
        {
            if (pose.Id == id)
            {
                return pose;
            }
        }

        throw new InvalidOperationException(
            $"Pose '{id}' is not present in {ManifestPath}");
    }

    private string LabelFor(Texture2D? texture)
    {
        if (texture is null)
        {
            return "—";
        }

        if (ReferenceEquals(texture, _textureA))
        {
            return PoseAId;
        }

        if (ReferenceEquals(texture, _textureB))
        {
            return PoseBId;
        }

        return texture.ResourcePath;
    }

    private string ManifestDirectory()
    {
        var separator = ManifestPath.LastIndexOf('/');
        return separator >= 0 ? ManifestPath[..(separator + 1)] : "res://";
    }

    private static PreviewManifest LoadManifest(string path)
    {
        var text = Godot.FileAccess.GetFileAsString(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException($"Could not read manifest {path}");
        }

        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        var anchor = root.GetProperty("anchor");
        var pixel = anchor.GetProperty("pixel");
        var canvas = root.GetProperty("canvas");
        var camera = root.GetProperty("camera");
        var location = camera.GetProperty("location");
        var target = camera.GetProperty("target");
        var poses = new List<ManifestPose>();
        foreach (var element in root.GetProperty("poses").EnumerateArray())
        {
            poses.Add(new ManifestPose(
                element.GetProperty("id").GetString() ?? "",
                element.GetProperty("texture").GetString() ?? ""));
        }

        return new PreviewManifest(
            anchor.GetProperty("pixels_per_meter").GetSingle(),
            pixel[0].GetInt32(),
            pixel[1].GetInt32(),
            canvas.GetProperty("width").GetInt32(),
            canvas.GetProperty("height").GetInt32(),
            camera.GetProperty("ortho_scale").GetSingle(),
            location[2].GetSingle(),
            target[2].GetSingle(),
            poses);
    }

    private async Task CaptureAsync()
    {
        await ToSignal(
            GetTree().CreateTimer(2.0),
            SceneTreeTimer.SignalName.Timeout);
        await ToSignal(
            RenderingServer.Singleton,
            RenderingServer.SignalName.FramePostDraw);

        var projectRoot = ProjectSettings.GlobalizePath("res://");
        var repoRoot = Path.GetFullPath(Path.Combine(projectRoot, "..", ".."));
        var path = Path.Combine(repoRoot, "artifacts", "sprite3d_pose_preview.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var image = GetViewport().GetTexture().GetImage();
        var result = image.SavePng(path);
        GD.Print($"sprite3d-preview capture path={path} result={result}");
        GetTree().Quit(result == Error.Ok ? 0 : 1);
    }

    private static StandardMaterial3D Matte(string color, float roughness)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = new Color(color),
            Roughness = roughness,
            Metallic = 0f,
        };
    }

    private static StandardMaterial3D Gold()
    {
        return new StandardMaterial3D
        {
            AlbedoColor = new Color("#d8b36a"),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            EmissionEnabled = true,
            Emission = new Color("#d8b36a"),
            EmissionEnergyMultiplier = 1.5f,
        };
    }

    private static StandardMaterial3D Checker()
    {
        var image = Image.CreateEmpty(8, 8, false, Image.Format.Rgba8);
        var light = new Color("#d9cbb0");
        var dark = new Color("#2b2118");
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                image.SetPixel(x, y, (x + y) % 2 == 0 ? light : dark);
            }
        }

        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(image),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            Roughness = 0.8f,
            Metallic = 0f,
        };
    }

    private static MeshInstance3D Box(
        Node parent,
        string name,
        Vector3 size,
        Vector3 position,
        Material material)
    {
        var node = new MeshInstance3D
        {
            Name = name,
            Mesh = new BoxMesh { Size = size },
            Position = position,
            MaterialOverride = material,
        };
        parent.AddChild(node);
        return node;
    }

    private sealed record ManifestPose(string Id, string Texture);

    private sealed record PreviewManifest(
        float PixelsPerMeter,
        int AnchorPixelX,
        int AnchorPixelY,
        int CanvasWidth,
        int CanvasHeight,
        float OrthographicScale,
        float CameraHeightY,
        float CameraTargetY,
        List<ManifestPose> Poses);
}
