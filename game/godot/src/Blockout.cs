using CaissaGame.Presentation.Characters;
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CaissaGame;

/// <summary>Fixed camera presets used by the stage and the development review panel.</summary>
public enum StagePov
{
    SeatedBoard,
    SeatedTrainer,
    LeanedGameplay,
    CharacterInspection,
}

/// <summary>
/// Reusable 3D room for the Godot POV captures and the playable board stage.
/// The playable host enables <see cref="MirrorBoard"/> to load the project chess
/// set and <see cref="MountZero"/> to show Zero's production projection. Legacy
/// capture mode retains the static trainer and procedural board proxies.
/// </summary>
/// <remarks>
/// <c>Blockout.tscn</c> is mounted by <c>Main.tscn</c> inside a dedicated
/// <see cref="SubViewport"/>. The playable host disables capture-on-ready; the
/// legacy camera-review mode can still render frames to <c>blender/renders/</c>.
/// The static trainer is retained for that review path. Run it with:
/// <code>
/// Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
///   --resolution 400x300 res://scenes/Blockout.tscn
/// </code>
/// </remarks>
public partial class Blockout : Node3D
{
    private const int ShotWidth = 780;
    private const int ShotHeight = 650;
    private const string ChessSetPath = "res://assets/models/phase6_chess_set.glb";
    private const float BoardSquarePitch = 0.055f;
    private const float BoardHalfWidth = 0.22f;
    private const float BoardFirstFileCenterX = -0.1925f;
    private const float BoardFirstRankCenterZ = 0.1925f;

    // The chess set's playing surface sits 0.0156 m above the table top:
    // (0.704 - 0.006) source units * 0.022357. BoardRoot is at the surface.
    private const float TableTop = 0.753f;

    private const string TrainerPath = "res://assets/models/char_trainer.glb";
    private const string ZeroProjectionPath = "res://scenes/ZeroProjection.tscn";
    // The volumetric body has depth, unlike the old flat pose card. Keep the
    // front of the torso and hands behind the table's back edge.
    private const float ZeroStageZ = -1.58f;
    private const float ZeroStageScale = 0.90f;
    private const float PendantSwayRadians = 0.10f;
    private const float PendantSwayRadiansPerSecond = 0.21f;
    private Node3D? _pendantPivot;
    private SpotLight3D? _pendantSpot;
    private Node3D? _contactShadowRoot;
    private readonly Dictionary<MeshInstance3D, MeshInstance3D> _contactShadows = new();
    private Material? _contactShadowMaterial;
    private PlaneMesh? _contactShadowMesh;
    private double _pendantElapsedSeconds;
    private ShaderMaterial? _ribbonMaterial;
    private float _ambientIntensity = 1f;
    private float _targetAmbientIntensity = 1f;

    public override void _Process(double delta)
    {
        UpdateHoveredPiece(delta);
        if (_ribbonMaterial is not null)
        {
            _ambientIntensity = Mathf.Lerp(_ambientIntensity, _targetAmbientIntensity,
                1f - MathF.Exp((float)-delta * 3f));
            _ribbonMaterial.SetShaderParameter("intensity", _ambientIntensity);
        }
        if (_pendantPivot is null) return;
        _pendantElapsedSeconds += delta;
        _pendantPivot.Rotation = new Vector3(0f, 0f,
            PendantSwayRadians * (float)Math.Sin(_pendantElapsedSeconds * PendantSwayRadiansPerSecond));
        UpdateContactShadows();
    }

    /// <summary>Gently brighten visual-only data ribbons while Zero processes a response.</summary>
    public void SetProcessingVisual(bool processing) => _targetAmbientIntensity = processing ? 1.18f : 1f;

    /// <summary>Run the legacy three-POV capture and quit.</summary>
    [Export] public bool CaptureOnReady { get; set; } = true;

    /// <summary>Show the 3D shot in the development viewport.</summary>
    [Export] public bool DisplayStage { get; set; }

    /// <summary>Replace the static placeholder trainer with the production Zero projection.</summary>
    [Export] public bool MountZero { get; set; }

    /// <summary>
    /// Leave the board empty at startup and let the game mirror its authoritative
    /// referee state into the 3D pieces. The legacy blockout keeps its static
    /// initial position; the playable stage enables this.
    /// </summary>
    [Export] public bool MirrorBoard { get; set; }

    /// <summary>Initial camera preset; playable stages should frame the board.</summary>
    [Export] public StagePov InitialPov { get; set; } = StagePov.SeatedBoard;

    private SubViewport _shot = null!;
    private Camera3D _povCamera = null!;
    private Marker3D _zeroAnchor = null!;
    private ZeroProjection? _zeroProjection;
    private Node3D? _boardRoot;
    private Node3D? _boardPiecesRoot;
    private readonly List<StagePieceModel> _pieceModels = new();
    private readonly Dictionary<int, StagePieceModel> _pieceBySquare = new();
    private readonly Dictionary<int, StageBoardPiece> _pieceStateBySquare = new();
    private readonly MeshInstance3D[] _boardSquares = new MeshInstance3D[64];
    private StandardMaterial3D? _squareLight;
    private readonly Dictionary<Mesh, ArrayMesh> _mirroredKnightMeshes = new();
    private StandardMaterial3D? _squareDark;
    private StandardMaterial3D? _squareSelected;
    private StandardMaterial3D? _squareTarget;
    private StandardMaterial3D? _stageIvory;
    private StandardMaterial3D? _stageEbony;
    private float _boardSurfaceY = 0.0156f;
    private int? _hoveredSquare;
    private double _hoverSeconds;
    private ShaderMaterial? _whiteHoverAura;
    private ShaderMaterial? _blackHoverAura;
    private int? _selectedSquare;
    private IReadOnlyCollection<int> _selectedTargets = Array.Empty<int>();
    private IReadOnlyCollection<int> _hoverTargets = Array.Empty<int>();

    private sealed class StagePieceModel(
        MeshInstance3D view,
        char symbol,
        bool isWhite,
        Vector3 boundsCenterOffset,
        float boundsBottomOffsetY)
    {
        public MeshInstance3D View { get; } = view;
        public char Symbol { get; } = symbol;
        public bool IsWhite { get; } = isWhite;
        public Vector3 BoundsCenterOffset { get; } = boundsCenterOffset;
        public float BoundsBottomOffsetY { get; } = boundsBottomOffsetY;
    }

    /// <summary>Environment-owned marker that defines Zero's feet placement.</summary>
    public Marker3D ZeroAnchor => _zeroAnchor;

    /// <summary>The stage's own 3D viewport, for a playable host to display.</summary>
    public SubViewport ShotViewport => _shot;

    /// <summary>
    /// Match the render texture to the visible stage control while preserving
    /// its aspect ratio. Large windows are capped at 1920x1200 render pixels.
    /// </summary>
    public void ResizeShotViewport(Vector2 controlSize)
    {
        if (controlSize.X <= 0f || controlSize.Y <= 0f)
        {
            return;
        }

        var scale = (float)Math.Min(
            1.0,
            Math.Min(1920.0 / controlSize.X, 1200.0 / controlSize.Y));
        var size = new Vector2I(
            Math.Max(1, Mathf.RoundToInt(controlSize.X * scale)),
            Math.Max(1, Mathf.RoundToInt(controlSize.Y * scale)));
        if (_shot.Size != size)
        {
            _shot.Size = size;
        }
    }

    /// <summary>One occupied square as the referee reports it. Rendering data only.</summary>
    public readonly record struct StageBoardPiece(int Square, char Symbol, bool IsWhite);

    /// <summary>The mounted production character, or null on the legacy blockout.</summary>
    public ZeroProjection? Projection => _zeroProjection;

    /// <summary>Empty when the calibrated chess-set asset loaded; otherwise a diagnostic.</summary>
    public string BoardAssetError { get; private set; } = string.Empty;

    /// <summary>Camera preset currently applied.</summary>
    public StagePov CurrentPov { get; private set; } = StagePov.SeatedBoard;

    public override void _Ready()
    {
        _shot = new SubViewport
        {
            Name = "Shot",
            Size = new Vector2I(ShotWidth, ShotHeight),
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Msaa3D = Viewport.Msaa.Msaa4X,
            UseTaa = false,
            PositionalShadowAtlasSize = 4096,
            PositionalShadowAtlasQuad0 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv1,
            PositionalShadowAtlasQuad1 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            PositionalShadowAtlasQuad2 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            PositionalShadowAtlasQuad3 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
        };

        if (DisplayStage)
        {
            BuildStageFrame();
        }
        else
        {
            AddChild(_shot);
        }

        BuildEnvironment();
        BuildPocketDimension();
        BuildSettledFog();
        BuildTable();
        BuildBoard();
        BuildZeroAnchor();
        if (MountZero)
        {
            BuildZeroReviewBackdrop();
            BuildZero();
        }
        else
        {
            BuildTrainer();
        }

        BuildLights();
        BuildCamera();
        SetPov(MountZero ? InitialPov : StagePov.SeatedBoard);

        if (CaptureOnReady)
        {
            _ = CaptureAsync();
        }
        else if (MountZero &&
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_STAGE_UI_CAPTURE") == "1")
        {
            _ = CaptureStageUiAsync();
        }
        else if (MountZero &&
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_POSE_MATRIX") == "1")
        {
            _ = CapturePoseMatrixAsync();
        }
        else if (MountZero &&
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_STAGE_CAPTURE") == "1")
        {
            _ = CaptureZeroStageAsync();
        }
    }

    private void BuildStageFrame()
    {
        var frame = new Control
        {
            Name = "StageView",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        frame.OffsetLeft = 16f;
        frame.OffsetTop = 12f;
        frame.OffsetRight = -420f;
        frame.OffsetBottom = -12f;
        AddChild(frame);

        var container = new SubViewportContainer
        {
            Name = "StageContainer",
            Stretch = false,
            CustomMinimumSize = new Vector2(ShotWidth, ShotHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        frame.AddChild(container);
        container.AddChild(_shot);
    }

    private void BuildZeroAnchor()
    {
        _zeroAnchor = new Marker3D
        {
            Name = "ZeroAnchor",
            Position = new Vector3(0f, 0f, ZeroStageZ),
        };
        _shot.AddChild(_zeroAnchor);
    }

    private void BuildZero()
    {
        var packed = GD.Load<PackedScene>(ZeroProjectionPath);
        if (packed?.Instantiate() is not ZeroProjection projection)
        {
            GD.PushError($"Could not load {ZeroProjectionPath}");
            return;
        }

        projection.Name = "ZeroProjection";
        projection.Use3DPoses = true;
        // Compose Zero as a tabletop trainer beside the player's own-height
        // view. The projection stays anchored at the floor and keeps its art.
        projection.Scale = Vector3.One * ZeroStageScale;
        _zeroAnchor.AddChild(projection);
        _zeroProjection = projection;

        if (DisplayStage && OS.IsDebugBuild())
        {
            var panel = new ZeroPresentationDevPanel { Name = "ZeroPresentationDevPanel" };
            AddChild(panel);
            panel.Bind(projection, this);
        }

        GD.Print(
            $"zero-stage: anchor={_zeroAnchor.Position} " +
            $"projection={projection.GetPath()} error={projection.Error}");
        var renderer = projection.CrossfadeRenderer;
        if (renderer is not null)
        {
            GD.Print(
                $"zero-stage: renderer visible={renderer.Visible} " +
                $"global={renderer.GlobalPosition} children={renderer.GetChildCount()}");
            foreach (var child in renderer.GetChildren())
            {
                if (child is not Sprite3D sprite)
                {
                    continue;
                }

                GD.Print(
                    $"zero-stage: layer name={sprite.Name} visible={sprite.Visible} " +
                    $"texture={sprite.Texture?.GetWidth()}x{sprite.Texture?.GetHeight()} " +
                    $"modulate={sprite.Modulate} position={sprite.Position} " +
                    $"global={sprite.GlobalPosition} billboard={sprite.Billboard} " +
                    $"double_sided={sprite.DoubleSided} pixel={sprite.PixelSize} " +
                    $"priority={sprite.RenderPriority}");
            }
        }
    }

    private void BuildZeroReviewBackdrop()
    {
        // Development review aid only: the approved silhouette is pure black and
        // the blockout wall is nearly black. This card makes the pose and foot
        // anchor legible without changing the room, camera or artwork.
        if (!DisplayStage ||
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_REVIEW_BACKDROP") != "1")
        {
            return;
        }

        var card = new MeshInstance3D
        {
            Name = "ZeroReviewBackdrop",
            Mesh = new BoxMesh { Size = new Vector3(1.6f, 2.6f, 0.02f) },
            Position = new Vector3(0f, 1.30f, -2.30f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color("#4d535b"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        _shot.AddChild(card);
    }

    private Tween? _povTween;
    private bool _povInitialized;

    /// <summary>Pan to a fixed camera preset; the initial view is applied immediately.</summary>
    public void SetPov(StagePov pov)
    {
        if (_povInitialized && CurrentPov == pov) return;
        _povTween?.Kill();
        var previous = _povCamera.Transform;
        var previousFov = _povCamera.Fov;
        CurrentPov = pov;
        switch (pov)
        {
            case StagePov.SeatedBoard:
                // A narrow perspective lens keeps the isometric feel while
                // allowing the lens and pose to transition continuously.
                _povCamera.Projection = Camera3D.ProjectionType.Perspective;
                _povCamera.Fov = 14.8f;
                _povCamera.Position = new Vector3(1.35f, 2.55f, 0.35f);
                _povCamera.LookAt(new Vector3(0f, TableTop + 0.03f, -1.0f), Vector3.Up);
                break;
            case StagePov.SeatedTrainer:
                _povCamera.Projection = Camera3D.ProjectionType.Perspective;
                SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: -11f, fov: 55f);
                break;
            case StagePov.LeanedGameplay:
                _povCamera.Projection = Camera3D.ProjectionType.Perspective;
                SetPov(new Vector3(0f, 1.66f, -0.20f), pitchDegrees: -48f, fov: 34f);
                break;
            case StagePov.CharacterInspection:
                // Same production eye position with a wider review lens. This is
                // development-only; it does not replace the production POVs.
                _povCamera.Projection = Camera3D.ProjectionType.Perspective;
                SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: -14f, fov: 62f);
                break;
        }
        var target = _povCamera.Transform;
        var targetFov = _povCamera.Fov;
        if (_povInitialized && IsInsideTree())
        {
            _povCamera.Transform = previous;
            _povCamera.Fov = previousFov;
            _povTween = CreateTween();
            _povTween.SetParallel(true);
            _povTween.TweenProperty(_povCamera, "transform", target, 0.6)
                .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
            _povTween.TweenProperty(_povCamera, "fov", targetFov, 0.6)
                .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        }
        _povInitialized = true;
    }

    private void BuildEnvironment()
    {
        var panorama = GD.Load<Texture2D>("res://assets/pocket_dimension/pd_cosmos_4k.png");
        if (panorama is null) GD.PushError("pocket-dimension: procedural panorama is missing");
        var environment = new Godot.Environment
        {
            BackgroundMode = panorama is null ? Godot.Environment.BGMode.Color : Godot.Environment.BGMode.Sky,
            BackgroundColor = new Color("#050403"),
            Sky = panorama is null ? null : new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = panorama, EnergyMultiplier = 0.55f } },
            // No ambient fill: the pendant is the room's only illumination.
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("#6d6459"),
            AmbientLightEnergy = 0f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            SsrEnabled = true,
            FogEnabled = false,
            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0f,
            VolumetricFogLength = 6f,
            VolumetricFogTemporalReprojectionEnabled = true,
        };
        _shot.AddChild(new WorldEnvironment { Environment = environment });
    }

    private void BuildSettledFog()
    {
        // Local volumes leave the tabletop and chess pieces outside the fog.
        // They scatter the existing pendant light; they do not add another lamp.
        var fog = new FogMaterial
        {
            Density = 0.08f,
            Albedo = new Color(0.62f, 0.67f, 0.72f),
            HeightFalloff = 0.4f,
            EdgeFade = 0.35f,
        };
        var groundFog = (FogMaterial)fog.Duplicate();
        groundFog.Density = 0.24f;
        _shot.AddChild(new FogVolume
        {
            Name = "BackRoomMist",
            Shape = RenderingServer.FogVolumeShape.Box,
            Position = new Vector3(0f, 0.54f, -2.0f),
            Size = new Vector3(3.2f, 1.08f, 1.3f),
            Material = fog,
        });
        _shot.AddChild(new FogVolume
        {
            Name = "LowMistAroundTable",
            Shape = RenderingServer.FogVolumeShape.Box,
            Position = new Vector3(0f, 0.31f, -0.6f),
            Size = new Vector3(3.1f, 0.62f, 1.65f),
            Material = groundFog,
        });
        _shot.AddChild(new FogVolume
        {
            Name = "TrainerMist",
            Shape = RenderingServer.FogVolumeShape.Box,
            Position = new Vector3(0f, 0.50f, -1.40f),
            Size = new Vector3(3.0f, 1.0f, 0.30f),
            Material = fog,
        });
    }

    private void BuildPocketDimension()
    {
        // The static panorama belongs to the existing WorldEnvironment. These
        // independent translucent ribbons animate without rebaking the sky.
        var shader = new Shader { Code = @"shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
uniform float intensity = 1.0;
void fragment() {
    float s = fract(UV.x * 48.0 - TIME * 0.13);
    float packet = smoothstep(0.05, 0.12, s) * (1.0 - smoothstep(0.5, 0.62, s));
    float edge = 1.0 - smoothstep(0.02, 0.10, min(UV.y, 1.0 - UV.y));
    float color_mix = 0.5 + 0.5 * sin(6.2831853 * (UV.x * 3.0 - TIME * 0.015));
    ALBEDO = mix(vec3(0.08, 0.42, 0.7), vec3(0.33, 0.08, 0.65), color_mix);
    ALPHA = (0.10 * packet + 0.07 * edge) * intensity;
}" };
        var material = new ShaderMaterial { Shader = shader };
        _ribbonMaterial = material;
        var root = new Node3D { Name = "PocketDimensionRibbons", Position = new Vector3(0, 0, -0.95f) };
        _shot.AddChild(root);
        const int segments = 192;
        for (var ring = 0; ring < 3; ring++)
        {
            var radius = 4.6f + ring * 0.9f;
            var centerY = -0.6f + ring * 1.15f;
            var phase = ring * 1.7f;
            var surface = new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            void Vertex(float u, float v)
            {
                var theta = Mathf.Tau * u;
                var y = centerY + 0.35f * Mathf.Sin(theta * 2f + phase) + (v - 0.5f) * 0.055f;
                surface.SetUV(new Vector2(u, v));
                surface.AddVertex(new Vector3(radius * Mathf.Sin(theta), y, radius * Mathf.Cos(theta)));
            }
            for (var i = 0; i < segments; i++)
            {
                var a = (float)i / segments;
                var b = (float)(i + 1) / segments;
                Vertex(a, 0); Vertex(a, 1); Vertex(b, 1);
                Vertex(a, 0); Vertex(b, 1); Vertex(b, 0);
            }
            root.AddChild(new MeshInstance3D { Name = $"DataRibbon_{ring + 1}", Mesh = surface.Commit(),
                MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        BuildPocketDimensionStarsAndStreams(root);
        GD.Print("pocket-dimension: static 360-degree panorama and three animated ribbons");
    }

    private static void BuildPocketDimensionStarsAndStreams(Node3D root)
    {
        var random = new Random(16032026);
        var stars = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true };
        stars.Mesh = new SphereMesh { Radius = 0.009f, Height = 0.018f, RadialSegments = 6, Rings = 3 };
        stars.InstanceCount = 550;
        for (var i = 0; i < stars.InstanceCount; i++)
        {
            var y = (float)(random.NextDouble() * 2 - 1);
            var angle = (float)(random.NextDouble() * Mathf.Tau);
            var horizontal = MathF.Sqrt(1 - y * y);
            var position = new Vector3(horizontal * MathF.Sin(angle), y, horizontal * MathF.Cos(angle)) * 11f;
            stars.SetInstanceTransform(i, new Transform3D(Basis.Identity, position));
            var brightness = (float)(0.18 + random.NextDouble() * 0.44);
            stars.SetInstanceColor(i, new Color(brightness * 0.7f, brightness * 0.8f, brightness, 1f));
        }
        root.AddChild(new MultiMeshInstance3D
        {
            Name = "DistantStars", Multimesh = stars,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                VertexColorUseAsAlbedo = true },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var streams = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true };
        streams.Mesh = new QuadMesh { Size = new Vector2(0.012f, 0.08f) };
        streams.InstanceCount = 180;
        for (var i = 0; i < streams.InstanceCount; i++)
        {
            var angle = (float)(random.NextDouble() * Mathf.Tau);
            var radius = (float)(5.5 + random.NextDouble() * 2.0);
            var position = new Vector3(radius * MathF.Sin(angle), 2.7f, radius * MathF.Cos(angle));
            streams.SetInstanceTransform(i, new Transform3D(Basis.FromEuler(new Vector3(0, angle, 0)), position));
            streams.SetInstanceCustomData(i, new Color((float)random.NextDouble(), (float)random.NextDouble(), 0, 1));
        }
        var streamShader = new Shader { Code = @"shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
varying float visibility;
varying float color_mix;
void vertex() {
    float p = fract(TIME * 0.035 + INSTANCE_CUSTOM.r);
    VERTEX.y -= p * 3.4;
    visibility = smoothstep(0.0, 0.12, p) * (1.0 - smoothstep(0.85, 1.0, p));
    color_mix = INSTANCE_CUSTOM.g;
}
void fragment() {
    ALBEDO = mix(vec3(0.09, 0.44, 0.68), vec3(0.4, 0.12, 0.65), color_mix);
    ALPHA = visibility * 0.2;
}" };
        root.AddChild(new MultiMeshInstance3D
        {
            Name = "FallingData", Multimesh = streams,
            MaterialOverride = new ShaderMaterial { Shader = streamShader },
            CustomAabb = new Aabb(new Vector3(-9, -3, -9), new Vector3(18, 8, 18)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var panelShader = new Shader { Code = @"shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
void fragment() {
    vec2 p = UV;
    float border = 1.0 - smoothstep(0.008, 0.025, min(min(p.x, 1.0-p.x), min(p.y, 1.0-p.y)));
    float line = step(0.80, fract(p.y * 12.0)) * step(0.12, p.x) * step(p.x, 0.58 + 0.2 * sin(floor(p.y * 12.0) * 4.0));
    ALBEDO = vec3(0.12, 0.38, 0.62);
    ALPHA = border * 0.18 + line * 0.035;
}" };
        var panelMaterial = new ShaderMaterial { Shader = panelShader };
        for (var i = 0; i < 6; i++)
        {
            var angle = (i + 0.35f) * Mathf.Tau / 6f;
            var radius = 6.2f + 0.4f * (i % 2);
            root.AddChild(new MeshInstance3D
            {
                Name = $"Hologram_{i + 1}", Mesh = new QuadMesh { Size = new Vector2(0.75f, 0.38f) },
                Position = new Vector3(radius * MathF.Sin(angle), 1.0f + 0.4f * (i % 3), radius * MathF.Cos(angle)),
                Rotation = new Vector3(0, angle, 0), MaterialOverride = panelMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    private void BuildTable()
    {
        var root = new Node3D { Name = "TableBlockout" };
        _shot.AddChild(root);

        var wood = TableWood();
        const float tableZ = -1.0f;

        Box(root, "Top", new Vector3(1.46f, 0.06f, 0.62f), new Vector3(0f, TableTop - 0.03f, tableZ), wood).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (var x in new[] { -0.65f, 0.65f })
        {
            foreach (var z in new[] { -0.24f, 0.24f })
            {
                Box(root, $"Leg{x}{z}", new Vector3(0.08f, 0.72f, 0.08f),
                    new Vector3(x, 0.36f, tableZ + z), Matte("#3b2a1c", 0.6f));
            }
        }
    }

    private void BuildBoard()
    {
        var root = new Node3D { Name = "BoardRoot", Position = new Vector3(0f, TableTop, -1.0f) };
        _shot.AddChild(root);
        _boardRoot = root;

        if (MirrorBoard)
        {
            BuildMirroredChessSet(root);
            return;
        }

        var frame = Matte("#2a1d14", 0.6f);
        const float lip = 0.025f;
        Box(root, "FrameFront", new Vector3(0.44f, lip, lip), new Vector3(0f, lip / 2f, 0.2325f), frame);
        Box(root, "FrameBack", new Vector3(0.44f, lip, lip), new Vector3(0f, lip / 2f, -0.2325f), frame);
        Box(root, "FrameLeft", new Vector3(lip, lip, 0.49f), new Vector3(-0.2325f, lip / 2f, 0f), frame);
        Box(root, "FrameRight", new Vector3(lip, lip, 0.49f), new Vector3(0.2325f, lip / 2f, 0f), frame);

        var surfaceY = 0.0156f;
        var plane = new MeshInstance3D
        {
            Name = "PlayingSurface",
            Mesh = new PlaneMesh { Size = new Vector2(0.44f, 0.44f) },
            Position = new Vector3(0f, surfaceY, 0f),
            MaterialOverride = Checker(),
        };
        root.AddChild(plane);

        _boardSurfaceY = surfaceY;
        _boardPiecesRoot = new Node3D { Name = "Pieces" };
        root.AddChild(_boardPiecesRoot);
        _stageIvory = Matte("#e6d8bf", 0.45f);
        _stageEbony = Matte("#161616", 0.35f);

        string[] backRank = { "rook", "knight", "bishop", "queen", "king", "bishop", "knight", "rook" };
        float[] backHeight = { 0.0595f, 0.0728f, 0.0805f, 0.0893f, 0.0978f, 0.0805f, 0.0728f, 0.0595f };

        for (var file = 0; file < 8; file++)
        {
            AddPiece(_boardPiecesRoot, file, 0, backRank[file], backHeight[file], surfaceY, _stageIvory);
            AddPiece(_boardPiecesRoot, file, 1, "pawn", 0.0592f, surfaceY, _stageIvory);
            AddPiece(_boardPiecesRoot, file, 6, "pawn", 0.0592f, surfaceY, _stageEbony);
            AddPiece(_boardPiecesRoot, file, 7, backRank[file], backHeight[file], surfaceY, _stageEbony);
        }
    }

    /// <summary>
    /// Number of visible chess-set meshes. It is a read-only view of the last
    /// <see cref="SyncBoard"/> call, not an independent board state.
    /// </summary>
    public int StagePieceCount
    {
        get
        {
            var count = 0;
            foreach (var piece in _pieceModels)
            {
                if (piece.View.Visible)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Copy referee occupancy into the imported chess-set meshes. Called on the
    /// main thread; no legality, turn or result logic lives here.
    /// </summary>
    public void SyncBoard(IReadOnlyList<StageBoardPiece> pieces)
    {
        if (!MirrorBoard || _boardPiecesRoot is null || BoardAssetError.Length > 0)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(pieces);
        SetHoveredPiece(null, Array.Empty<int>());
        var occupied = new Dictionary<int, StageBoardPiece>();
        foreach (var piece in pieces)
        {
            if (piece.Square is >= 0 and < 64)
            {
                occupied[piece.Square] = piece;
            }
        }

        var assignments = new Dictionary<int, StagePieceModel>();
        var used = new HashSet<StagePieceModel>();

        // Keep models at their current squares when the referee piece is unchanged.
        for (var square = 0; square < 64; square++)
        {
            if (!occupied.TryGetValue(square, out var piece) ||
                !_pieceBySquare.TryGetValue(square, out var model) ||
                !_pieceStateBySquare.TryGetValue(square, out var previous) ||
                previous.Symbol != piece.Symbol || previous.IsWhite != piece.IsWhite)
            {
                continue;
            }

            assignments[square] = model;
            used.Add(model);
        }

        // Reuse the prior model for a matching piece that changed squares.
        for (var square = 0; square < 64; square++)
        {
            if (!occupied.TryGetValue(square, out var piece) || assignments.ContainsKey(square))
            {
                continue;
            }

            StagePieceModel? model = null;
            for (var previousSquare = 0; previousSquare < 64; previousSquare++)
            {
                if (_pieceBySquare.TryGetValue(previousSquare, out var previousModel) &&
                    _pieceStateBySquare.TryGetValue(previousSquare, out var previousPiece) &&
                    previousPiece.Symbol == piece.Symbol &&
                    previousPiece.IsWhite == piece.IsWhite &&
                    !used.Contains(previousModel))
                {
                    model = previousModel;
                    break;
                }
            }

            model ??= _pieceModels.Find(candidate =>
                candidate.Symbol == piece.Symbol &&
                candidate.IsWhite == piece.IsWhite &&
                !used.Contains(candidate));
            model ??= CreatePieceModel(piece.Symbol, piece.IsWhite);
            assignments[square] = model;
            used.Add(model);
        }

        foreach (var model in _pieceModels)
        {
            model.View.Visible = false;
        }

        foreach (var (square, model) in assignments)
        {
            PositionPiece(model, square);
            model.View.Visible = true;
        }

        _pieceBySquare.Clear();
        foreach (var (square, model) in assignments)
        {
            _pieceBySquare[square] = model;
        }

        _pieceStateBySquare.Clear();
        foreach (var (square, piece) in occupied)
        {
            _pieceStateBySquare[square] = piece;
        }
    }

    /// <summary>
    /// Resolve a viewport pixel to the board square under its camera ray.
    /// Returns false when the ray misses the calibrated playing surface.
    /// </summary>
    public bool TryPickSquare(Vector2 viewportPosition, out int square)
    {
        square = -1;
        if (_boardRoot is null ||
            viewportPosition.X < 0 || viewportPosition.Y < 0 ||
            viewportPosition.X >= _shot.Size.X || viewportPosition.Y >= _shot.Size.Y)
        {
            return false;
        }

        var origin = _povCamera.ProjectRayOrigin(viewportPosition);
        var direction = _povCamera.ProjectRayNormal(viewportPosition);
        if (TryPickPiece(origin, direction, out square)) return true;
        if (MathF.Abs(direction.Y) < 0.00001f)
        {
            return false;
        }

        var surfacePoint = _boardRoot.ToGlobal(new Vector3(0f, _boardSurfaceY, 0f));
        var distance = (surfacePoint.Y - origin.Y) / direction.Y;
        if (distance < 0f)
        {
            return false;
        }

        var localPoint = _boardRoot.ToLocal(origin + direction * distance);
        if (localPoint.X < -BoardHalfWidth || localPoint.X > BoardHalfWidth ||
            localPoint.Z < -BoardHalfWidth || localPoint.Z > BoardHalfWidth)
        {
            return false;
        }

        var file = Math.Clamp((int)MathF.Floor((localPoint.X + BoardHalfWidth) / BoardSquarePitch), 0, 7);
        var rank = Math.Clamp((int)MathF.Floor((BoardHalfWidth - localPoint.Z) / BoardSquarePitch), 0, 7);
        square = rank * 8 + file;
        return true;
    }

    /// <summary>Pick the closest visible piece using its transformed mesh bounds.</summary>
    public bool TryPickPiece(Vector2 viewportPosition, out int square)
    {
        square = -1;
        if (viewportPosition.X < 0 || viewportPosition.Y < 0 ||
            viewportPosition.X >= _shot.Size.X || viewportPosition.Y >= _shot.Size.Y) return false;
        return TryPickPiece(_povCamera.ProjectRayOrigin(viewportPosition),
            _povCamera.ProjectRayNormal(viewportPosition), out square);
    }

    /// <summary>Pick the visible 3D Zero model using its transformed mesh bounds.</summary>
    public bool TryPickZero(Vector2 viewportPosition)
    {
        if (_zeroProjection?.ModelRenderer is not { Visible: true } model ||
            viewportPosition.X < 0 || viewportPosition.Y < 0 ||
            viewportPosition.X >= _shot.Size.X || viewportPosition.Y >= _shot.Size.Y) return false;
        var origin = _povCamera.ProjectRayOrigin(viewportPosition);
        var direction = _povCamera.ProjectRayNormal(viewportPosition);
        foreach (var node in model.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D mesh || !mesh.Visible || mesh.Mesh is null) continue;
            var inverse = mesh.GlobalTransform.AffineInverse();
            if (RayBoundsDistance(inverse * origin, inverse.Basis * direction, mesh.Mesh.GetAabb(), out _)) return true;
        }
        return false;
    }

    private bool TryPickPiece(Vector3 origin, Vector3 direction, out int square)
    {
        square = -1;
        var closest = float.PositiveInfinity;
        foreach (var (candidateSquare, model) in _pieceBySquare)
        {
            if (!model.View.Visible || model.View.Mesh is null) continue;
            var inverse = model.View.GlobalTransform.AffineInverse();
            var localOrigin = inverse * origin;
            var localDirection = inverse.Basis * direction;
            var bounds = model.View.Mesh.GetAabb();
            if (model.View.HasNode("KnightMirroredHalf"))
                bounds = bounds.Merge(new Aabb(new Vector3(-bounds.End.X, bounds.Position.Y, bounds.Position.Z), bounds.Size));
            if (!RayBoundsDistance(localOrigin, localDirection, bounds, out var distance) || distance >= closest) continue;
            closest = distance;
            square = candidateSquare;
        }
        return square >= 0;
    }

    private static bool RayBoundsDistance(Vector3 origin, Vector3 direction, Aabb bounds, out float distance)
    {
        var near = 0f;
        var far = float.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(direction[axis]) < 0.000001f)
            {
                if (origin[axis] < bounds.Position[axis] || origin[axis] > bounds.End[axis]) { distance = 0; return false; }
                continue;
            }
            var a = (bounds.Position[axis] - origin[axis]) / direction[axis];
            var b = (bounds.End[axis] - origin[axis]) / direction[axis];
            near = MathF.Max(near, MathF.Min(a, b));
            far = MathF.Min(far, MathF.Max(a, b));
            if (near > far) { distance = 0; return false; }
        }
        distance = near;
        return true;
    }

    /// <summary>
    /// Project a square center into the stage viewport for input diagnostics and
    /// acceptance checks. Throws for a square outside 0..63 or an unloaded board.
    /// </summary>
    public Vector2 ProjectSquareCenter(int square)
    {
        if (square is < 0 or >= 64)
        {
            throw new ArgumentOutOfRangeException(nameof(square));
        }

        if (_boardRoot is null)
        {
            throw new InvalidOperationException("The chess-set board is not loaded.");
        }

        var local = new Vector3(
            BoardFirstFileCenterX + (square % 8) * BoardSquarePitch,
            _boardSurfaceY,
            BoardFirstRankCenterZ - (square / 8) * BoardSquarePitch);
        return _povCamera.UnprojectPosition(_boardRoot.ToGlobal(local));
    }

    /// <summary>Project the center of a visible piece for picking diagnostics.</summary>
    public Vector2 ProjectPieceCenter(int square)
    {
        if (!_pieceBySquare.TryGetValue(square, out var piece) || piece.View.Mesh is null)
            throw new ArgumentOutOfRangeException(nameof(square), "No visible piece occupies this square.");
        return _povCamera.UnprojectPosition(piece.View.ToGlobal(piece.View.Mesh.GetAabb().GetCenter()));
    }

    private void BuildMirroredChessSet(Node3D boardRoot)
    {
        _boardSurfaceY = 0f;
        var packed = GD.Load<PackedScene>(ChessSetPath);
        if (packed?.Instantiate() is not Node3D chessSet)
        {
            BoardAssetError = $"Could not load required chess-set asset at {ChessSetPath}.";
            GD.PushError(BoardAssetError);
            return;
        }

        chessSet.Name = "ChessSetAsset";
        boardRoot.AddChild(chessSet);
        _boardPiecesRoot = new Node3D { Name = "RefereePieces" };
        boardRoot.AddChild(_boardPiecesRoot);

        var meshInstances = new List<MeshInstance3D>();
        CollectMeshInstances(chessSet, meshInstances);
        var ivory = PolishedPiece("#d8c7a5");
        var ebony = PolishedPiece("#211c19");
        var completeKnightScene = GD.Load<PackedScene>("res://assets/models/white_knight_complete.glb")?.Instantiate();
        var completeKnightNodes = new List<MeshInstance3D>();
        if (completeKnightScene is not null) CollectMeshInstances(completeKnightScene, completeKnightNodes);
        var completeWhiteKnight = completeKnightNodes.Count == 1 ? completeKnightNodes[0].Mesh : null;
        completeKnightScene?.QueueFree();
        if (completeWhiteKnight is null)
        {
            BoardAssetError = "Could not load the complete white knight from the original chess set.";
            GD.PushError(BoardAssetError);
            return;
        }
        // Black knights still use the half-mesh in the board GLB. White knights
        // use the fully evaluated source model, including its mirror modifier.
        var frameFinish = Matte("#513725", 0.36f);
        // The thin imported frame self-shadows at grazing angles; keep its
        // cast shadow on the table, but avoid unstable self-shadow stripes.
        frameFinish.DisableReceiveShadows = true;
        var surfaceFound = false;
        foreach (var mesh in meshInstances)
        {
            if (mesh.Name.ToString().StartsWith("ChessboardSurface", StringComparison.Ordinal))
            {
                mesh.Visible = false;
                surfaceFound = true;
                continue;
            }
            if (mesh.Name.ToString().StartsWith("ChessboardFrame", StringComparison.Ordinal))
            {
                mesh.MaterialOverride = frameFinish;
            }
            if (!TryParsePieceModel(mesh.Name.ToString(), out var symbol, out var isWhite))
            {
                continue;
            }

            if (mesh.Mesh is null)
            {
                BoardAssetError = $"Chess-set piece {mesh.Name} has no mesh resource.";
                GD.PushError(BoardAssetError);
                continue;
            }

            mesh.Reparent(_boardPiecesRoot, true);
            if (symbol == 'N' && isWhite)
            {
                mesh.Mesh = completeWhiteKnight;
                // With the source node's rotation, this quarter turn faces
                // the evaluated knight toward rank 8.
                mesh.RotateY(Mathf.Pi / 2f);
            }
            mesh.MaterialOverride = isWhite ? ivory : ebony;
            if (symbol == 'N' && !isWhite)
            {
                mesh.AddChild(new MeshInstance3D
                {
                    Name = "KnightMirroredHalf",
                    Mesh = MirroredKnightMesh(mesh.Mesh),
                    MaterialOverride = mesh.MaterialOverride,
                });
            }
            var (boundsCenterOffset, boundsBottomOffsetY) = MeasurePlacementOffsets(mesh);
            mesh.Visible = false;
            _pieceModels.Add(new StagePieceModel(
                mesh,
                symbol,
                isWhite,
                boundsCenterOffset,
                boundsBottomOffsetY));
        }

        if (!surfaceFound)
        {
            BoardAssetError = "The chess-set asset has no ChessboardSurface mesh.";
            GD.PushError(BoardAssetError);
            return;
        }
        BuildCalibratedSquares(boardRoot);
        BuildContactShadows(boardRoot);

        if (BoardAssetError.Length == 0 && _pieceModels.Count != 32)
        {
            BoardAssetError =
                $"Expected 32 named chess-set piece meshes in {ChessSetPath}; found {_pieceModels.Count}.";
            GD.PushError(BoardAssetError);
            return;
        }

        var expectedInventory = new (char Symbol, int Count)[]
        {
            ('P', 8), ('R', 2), ('N', 2), ('B', 2), ('Q', 1), ('K', 1)
        };
        foreach (var isWhite in new[] { true, false })
        {
            foreach (var (symbol, expectedCount) in expectedInventory)
            {
                var actualCount = _pieceModels.Count(model =>
                    model.IsWhite == isWhite && model.Symbol == symbol);
                if (actualCount == expectedCount)
                {
                    continue;
                }

                var side = isWhite ? "White" : "Black";
                BoardAssetError =
                    $"Chess-set inventory for {side} {symbol} pieces is {actualCount}; expected {expectedCount}.";
                GD.PushError(BoardAssetError);
                return;
            }
        }
    }

    private void BuildContactShadows(Node3D boardRoot)
    {
        _contactShadowRoot = new Node3D { Name = "PieceContactShadows" };
        boardRoot.AddChild(_contactShadowRoot);
        var gradient = new Gradient
        {
            Colors = new[] { new Color(0, 0, 0, 0.46f), new Color(0, 0, 0, 0.24f), new Color(0, 0, 0, 0f) },
            Offsets = new[] { 0f, 0.65f, 1f },
        };
        var texture = new GradientTexture2D
        {
            Gradient = gradient, Width = 128, Height = 128,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
        };
        _contactShadowMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoTexture = texture,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        _contactShadowMesh = new PlaneMesh { Size = new Vector2(0.055f, 0.070f) };
    }

    private void UpdateContactShadows()
    {
        if (_boardRoot is null || _contactShadowRoot is null || _pendantSpot is null ||
            _contactShadowMaterial is null || _contactShadowMesh is null) return;
        foreach (var shadow in _contactShadows.Values) shadow.Visible = false;
        var light = _boardRoot.ToLocal(_pendantSpot.GlobalPosition);
        foreach (var (square, model) in _pieceBySquare)
        {
            if (!_contactShadows.TryGetValue(model.View, out var shadow))
            {
                shadow = new MeshInstance3D
                {
                    Name = $"ContactShadow_{_contactShadows.Count}",
                    Mesh = _contactShadowMesh, MaterialOverride = _contactShadowMaterial,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                _contactShadowRoot.AddChild(shadow);
                _contactShadows.Add(model.View, shadow);
            }
            var x = BoardFirstFileCenterX + (square % 8) * BoardSquarePitch;
            var z = BoardFirstRankCenterZ - (square / 8) * BoardSquarePitch;
            var height = model.Symbol == 'P' ? 0.05f : 0.075f;
            var projection = 1.45f * height / MathF.Max(0.1f, light.Y - _boardSurfaceY);
            var dx = x - light.X;
            var dz = z - light.Z;
            shadow.Position = new Vector3(x + dx * projection, _boardSurfaceY + 0.0004f, z + dz * projection);
            shadow.Rotation = new Vector3(0f, MathF.Atan2(dx, dz), 0f);
            shadow.Visible = true;
        }
    }

    private ArrayMesh MirroredKnightMesh(Mesh source)
    {
        if (_mirroredKnightMeshes.TryGetValue(source, out var cached)) return cached;
        var mirrored = new ArrayMesh();
        for (var surface = 0; surface < source.GetSurfaceCount(); surface++)
        {
            var arrays = source.SurfaceGetArrays(surface);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (indices.Length == 0 || indices.Length % 3 != 0)
                throw new InvalidOperationException("Knight mesh must contain indexed triangles.");
            for (var i = 0; i < vertices.Length; i++) vertices[i].X = -vertices[i].X;
            for (var i = 0; i < normals.Length; i++) normals[i].X = -normals[i].X;
            for (var i = 0; i < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            var tangents = arrays[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
            for (var i = 0; i + 3 < tangents.Length; i += 4) { tangents[i] = -tangents[i]; tangents[i + 3] = -tangents[i + 3]; }
            if (tangents.Length > 0) arrays[(int)Mesh.ArrayType.Tangent] = tangents;
            mirrored.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        _mirroredKnightMeshes.Add(source, mirrored);
        return mirrored;
    }

    private void BuildCalibratedSquares(Node3D boardRoot)
    {
        _boardSurfaceY = 0.0004f;
        Box(boardRoot, "PlayingSurfaceBase", new Vector3(0.44f, 0.014f, 0.44f),
            new Vector3(0f, -0.007f, 0f), Matte("#493020", 0.42f)).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        _squareLight = Matte("#d9c5a0", 0.32f);
        _squareDark = Matte("#4c3023", 0.32f);
        _squareSelected = Matte("#cfaa50", 0.38f);
        _squareTarget = Matte("#8a9c67", 0.38f);
        var tileMesh = new PlaneMesh { Size = new Vector2(BoardSquarePitch, BoardSquarePitch) };
        for (var square = 0; square < 64; square++)
        {
            var file = square % 8;
            var rank = square / 8;
            var tile = new MeshInstance3D
            {
                Name = $"Square_{square}",
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Mesh = tileMesh,
                Position = new Vector3(BoardFirstFileCenterX + file * BoardSquarePitch,
                    _boardSurfaceY, BoardFirstRankCenterZ - rank * BoardSquarePitch),
                MaterialOverride = (file + rank) % 2 == 0 ? _squareDark : _squareLight,
            };
            boardRoot.AddChild(tile);
            _boardSquares[square] = tile;
        }
    }

    /// <summary>Show the host's selected square and legal targets; no chess rules are computed here.</summary>
    public void ShowSelection(int? selected, IReadOnlyCollection<int> targets)
    {
        _selectedSquare = selected;
        _selectedTargets = targets;
        RefreshSquareHighlights();
    }

    private void RefreshSquareHighlights()
    {
        for (var square = 0; square < _boardSquares.Length; square++)
        {
            var tile = _boardSquares[square];
            if (tile is null) continue;
            tile.MaterialOverride = square == _selectedSquare ? _squareSelected :
                (_hoveredSquare is not null ? _hoverTargets.Contains(square) : _selectedTargets.Contains(square)) ? _squareTarget :
                ((square % 8 + square / 8) % 2 == 0 ? _squareDark : _squareLight);
        }
    }

    /// <summary>Highlight and lift the hovered piece and show host-supplied preview targets.</summary>
    public void SetHoveredPiece(int? square, IReadOnlyCollection<int> targets)
    {
        if (_hoveredSquare is int old && _pieceBySquare.TryGetValue(old, out var previous))
        {
            SetPieceAura(previous, null);
            PositionPiece(previous, old);
        }
        _hoveredSquare = square;
        _hoverSeconds = 0;
        _hoverTargets = targets;
        if (square is int current && _pieceBySquare.TryGetValue(current, out var model))
            SetPieceAura(model, HoverAura(model.IsWhite));
        RefreshSquareHighlights();
    }

    private void UpdateHoveredPiece(double delta)
    {
        if (_hoveredSquare is not int square || !_pieceBySquare.TryGetValue(square, out var model)) return;
        _hoverSeconds += delta;
        var rise = Mathf.Min(1f, (float)(_hoverSeconds / 0.12));
        var bob = _hoverSeconds > 0.12 ? 0.0008f * MathF.Sin((float)(_hoverSeconds * 3.0)) : 0f;
        var position = model.View.Position;
        position.Y = _boardSurfaceY - model.BoundsBottomOffsetY + rise * (0.006f + bob);
        model.View.Position = position;
    }

    private static void SetPieceAura(StagePieceModel model, Material? material)
    {
        model.View.MaterialOverlay = material;
        if (model.View.GetNodeOrNull<MeshInstance3D>("KnightMirroredHalf") is { } half)
            half.MaterialOverlay = material;
    }

    private ShaderMaterial HoverAura(bool white)
    {
        var existing = white ? _whiteHoverAura : _blackHoverAura;
        if (existing is not null) return existing;
        var shader = new Shader { Code = @"shader_type spatial;
render_mode unshaded, cull_front, depth_draw_never, blend_mix;
uniform vec4 aura_color : source_color;
void vertex() { VERTEX += NORMAL * 0.055; }
void fragment() { ALBEDO = aura_color.rgb; ALPHA = aura_color.a; }" };
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("aura_color", white ? new Color(0.25f, 0.65f, 1f, 0.5f) : new Color(1f, 0.22f, 0.18f, 0.5f));
        if (white) _whiteHoverAura = material; else _blackHoverAura = material;
        return material;
    }

    private StagePieceModel CreatePieceModel(char symbol, bool isWhite)
    {
        if (_boardPiecesRoot is null)
        {
            throw new InvalidOperationException("The chess-set pieces are not loaded.");
        }

        var template = _pieceModels.Find(candidate =>
            candidate.Symbol == symbol && candidate.IsWhite == isWhite);
        if (template is null)
        {
            throw new InvalidOperationException(
                $"The chess-set asset has no {symbol} model for {(isWhite ? "White" : "Black")}.");
        }

        if (template.View.Duplicate() is not MeshInstance3D duplicate)
        {
            throw new InvalidOperationException($"Could not duplicate the {symbol} mesh model.");
        }

        duplicate.Name = $"Promoted_{(isWhite ? "w" : "b")}_{symbol}_{_pieceModels.Count}";
        _boardPiecesRoot.AddChild(duplicate);
        duplicate.Visible = false;
        var (boundsCenterOffset, boundsBottomOffsetY) = MeasurePlacementOffsets(duplicate);
        var model = new StagePieceModel(
            duplicate,
            symbol,
            isWhite,
            boundsCenterOffset,
            boundsBottomOffsetY);
        _pieceModels.Add(model);
        return model;
    }

    private void PositionPiece(StagePieceModel model, int square)
    {
        var squareCenter = new Vector3(
            BoardFirstFileCenterX + (square % 8) * BoardSquarePitch,
            _boardSurfaceY,
            BoardFirstRankCenterZ - (square / 8) * BoardSquarePitch);
        var position = squareCenter - model.BoundsCenterOffset;
        position.Y = _boardSurfaceY - model.BoundsBottomOffsetY;
        model.View.Position = position;
    }

    private static (Vector3 BoundsCenterOffset, float BoundsBottomOffsetY) MeasurePlacementOffsets(
        MeshInstance3D view)
    {
        var bounds = view.Mesh?.GetAabb()
            ?? throw new InvalidOperationException($"Chess-set piece {view.Name} has no mesh resource.");
        var center = bounds.GetCenter();
        if (view.HasNode("KnightMirroredHalf")) center.X = 0f;
        var basis = view.Transform.Basis;
        var centerOffset = basis * center;
        var bottomCenterOffset = basis * new Vector3(center.X, bounds.Position.Y, center.Z);
        return (centerOffset, bottomCenterOffset.Y);
    }

    private static bool TryParsePieceModel(string name, out char symbol, out bool isWhite)
    {
        symbol = '\0';
        isWhite = false;
        var marker = name.IndexOf("Piece_", StringComparison.Ordinal);
        if (marker < 0)
        {
            return false;
        }

        var fields = name[marker..].Split('_');
        if (fields.Length < 3 || fields[0] != "Piece" || fields[1] is not ("w" or "b") || fields[2].Length != 1)
        {
            return false;
        }

        symbol = char.ToUpperInvariant(fields[2][0]);
        isWhite = fields[1] == "w";
        return symbol is 'P' or 'N' or 'B' or 'R' or 'Q' or 'K';
    }

    private static void CollectMeshInstances(Node root, List<MeshInstance3D> result)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is MeshInstance3D mesh)
            {
                result.Add(mesh);
            }

            CollectMeshInstances(child, result);
        }
    }

    private void AddPiece(Node parent, int file, int rank, string type, float height, float surfY, Material material)
    {
        var x = -0.1925f + file * 0.055f;
        var z = 0.1925f - rank * 0.055f;
        Box(parent, $"Piece_{type}_{file}_{rank}", new Vector3(0.036f, height, 0.036f),
            new Vector3(x, surfY + height / 2f, z), material);
    }

    private void BuildTrainer()
    {
        // Static, unanimated QBX meshes. The camera is the player's head, so the
        // trainer is positioned across the table on the far side.
        var root = new Node3D { Name = "Trainer", Position = new Vector3(0f, 0f, ZeroStageZ) };
        _shot.AddChild(root);

        // The trainer alone is an unlit black silhouette. Its meshes are
        // overridden so the GLB cannot contribute highlights, reflections or
        // shadows to the lit room.
        var silhouette = new StandardMaterial3D
        {
            AlbedoColor = Colors.Black,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        if (!TryAttachTrainer(root, silhouette))
        {
            GD.PushError($"Could not load {TrainerPath}");
        }
        else
        {
            GD.Print("trainer: placeholder=char_trainer.glb");
        }
    }

    private bool TryAttachTrainer(Node3D root, Material material)
    {
        var packed = GD.Load<PackedScene>(TrainerPath);
        if (packed is null)
        {
            return false;
        }

        if (packed.Instantiate() is not Node3D model)
        {
            return false;
        }

        model.Name = "TrainerPlaceholder";
        ApplyTrainerSilhouette(model, material);
        root.AddChild(model);
        return true;
    }

    private static void ApplyTrainerSilhouette(Node node, Material material)
    {
        if (node is MeshInstance3D mesh)
        {
            mesh.MaterialOverride = material;
        }

        foreach (var child in node.GetChildren())
        {
            ApplyTrainerSilhouette(child, material);
        }
    }

    private void BuildLights()
    {
        RenderingServer.PositionalSoftShadowFilterSetQuality(RenderingServer.ShadowQuality.SoftHigh);
        // One pendant lamp between the seat and the trainer. Its visible cone
        // shade hangs over the table; the spot is the only light in the room.
        const float lampZ = -0.95f;
        var root = new Node3D { Name = "PendantLamp", Position = new Vector3(0f, 2.53f, lampZ) };
        _shot.AddChild(root);
        _pendantPivot = root;

        Box(root, "Cord", new Vector3(0.012f, 0.20f, 0.012f),
            new Vector3(0f, -0.10f, 0f), Matte("#171411", 1f));

        var shade = new MeshInstance3D
        {
            Name = "PendantShade",
            Mesh = new CylinderMesh
            {
                TopRadius = 0.04f,
                BottomRadius = 0.36f,
                Height = 0.24f,
                RadialSegments = 32,
            },
            Position = new Vector3(0f, -0.27f, 0f),
            MaterialOverride = Matte("#1b1713", 0.8f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(shade);

        var bulb = new MeshInstance3D
        {
            Name = "PendantBulb",
            Mesh = new SphereMesh { Radius = 0.045f, Height = 0.09f, RadialSegments = 16, Rings = 8 },
            Position = new Vector3(0f, -0.41f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color("#edf5ff"),
                EmissionEnabled = true,
                Emission = new Color("#dcecff"),
                EmissionEnergyMultiplier = 2f,
            },
        };
        root.AddChild(bulb);

        var spot = new SpotLight3D
        {
            Name = "PendantCone",
            Position = new Vector3(0f, -0.43f, 0f),
            RotationDegrees = new Vector3(-68f, 0f, 0f),
            LightColor = new Color("#e4efff"),
            LightEnergy = 6f,
            LightVolumetricFogEnergy = 1.0f,
            SpotRange = 3.5f,
            SpotAngle = 62f,
            SpotAttenuation = 0.8f,
            LightSize = 0f,
            ShadowEnabled = true,
            ShadowBlur = 1.4f,
            ShadowBias = 0.003f,
            ShadowNormalBias = 0.6f,
        };
        root.AddChild(spot);
        _pendantSpot = spot;

    }

    private void BuildCamera()
    {
        // One camera, three poses, all at the player's head position. The
        // trainer pose is a tilt up from the seated board pose; the leaned
        // pose is the gameplay view after the 0.7 s lean.
        _povCamera = new Camera3D
        {
            Name = "PovCamera",
            Near = 0.05f,
            Far = 100f,
        };
        _shot.AddChild(_povCamera);
        SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: -30.5f, fov: 34f);
        _povCamera.Current = true;
    }

    private void SetPov(Vector3 position, float pitchDegrees, float fov)
    {
        _povCamera.Projection = Camera3D.ProjectionType.Perspective;
        _povCamera.Position = position;
        _povCamera.RotationDegrees = new Vector3(pitchDegrees, 0f, 0f);
        _povCamera.Fov = fov;
    }

    private async Task CaptureAsync()
    {
        try
        {
            var projectRoot = ProjectSettings.GlobalizePath("res://");
            var repoRoot = Path.GetFullPath(Path.Combine(projectRoot, "..", ".."));
            var outputDir = Path.Combine(repoRoot, "blender", "renders");
            Directory.CreateDirectory(outputDir);

            SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: -30.5f, fov: 34f);
            await WaitFrames(3);
            Save(outputDir, "blockout_board.png");

            SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: 1.5f, fov: 32f);
            await WaitFrames(3);
            Save(outputDir, "blockout_trainer.png");

            SetPov(new Vector3(0f, 1.66f, -0.20f), pitchDegrees: -48f, fov: 34f);
            await WaitFrames(3);
            Save(outputDir, "blockout_leaned.png");

            GD.Print($"blockout captures written to {outputDir}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"blockout failed: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task CaptureZeroStageAsync()
    {
        try
        {
            SetPov(StagePov.SeatedTrainer);
            await ToSignal(
                GetTree().CreateTimer(0.9),
                SceneTreeTimer.SignalName.Timeout);
            await WaitFrames(3);
            var image = _shot.GetTexture().GetImage();
            SaveImage(
                image,
                "zero_production_stage.png",
                $"production trainer POV {image.GetWidth()}x{image.GetHeight()}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError($"zero-stage capture failed: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task CaptureStageUiAsync()
    {
        try
        {
            var captures = new (StagePov Pov, string Name)[]
            {
                (StagePov.SeatedBoard, "phase6_fix_20261127_board.png"),
                (StagePov.SeatedTrainer, "phase6_fix_20261127_conversation.png"),
            };
            foreach (var (pov, name) in captures)
            {
                SetPov(pov);
                await ToSignal(
                    GetTree().CreateTimer(1.0),
                    SceneTreeTimer.SignalName.Timeout);
                await WaitFrames(3);
                var image = GetTree().Root.GetTexture().GetImage();
                SaveImage(
                    image,
                    name,
                    $"{pov} dev stage UI {image.GetWidth()}x{image.GetHeight()}");
            }

            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError($"zero-stage UI capture failed: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task CapturePoseMatrixAsync()
    {
        try
        {
            var projection = _zeroProjection;
            if (projection?.Registry is null)
            {
                throw new InvalidOperationException("ZeroProjection registry is unavailable.");
            }

            var registry = projection.Registry;
            projection.SetTransitionSeconds(0);
            SetPov(StagePov.CharacterInspection);
            await ToSignal(
                GetTree().CreateTimer(0.5),
                SceneTreeTimer.SignalName.Timeout);

            const int columns = 3;
            const int cellWidth = 260;
            const int cellHeight = 217;
            var poses = registry.Poses;
            var rows = (poses.Count + columns - 1) / columns;
            var sheet = Image.CreateEmpty(
                columns * cellWidth,
                rows * cellHeight,
                false,
                Image.Format.Rgba8);
            sheet.Fill(new Color("#0b0a09"));

            for (var index = 0; index < poses.Count; index++)
            {
                var pose = poses[index];
                projection.InspectPose(pose.PoseId);
                await WaitFrames(3);
                var image = _shot.GetTexture().GetImage();
                image.Resize(cellWidth, cellHeight, Image.Interpolation.Bilinear);
                if (image.GetFormat() != Image.Format.Rgba8)
                {
                    image.Convert(Image.Format.Rgba8);
                }

                sheet.BlitRect(
                    image,
                    new Rect2I(0, 0, cellWidth, cellHeight),
                    new Vector2I(
                        (index % columns) * cellWidth,
                        (index / columns) * cellHeight));
                GD.Print($"zero-pose-matrix: {index} {pose.PoseId}");
            }

            SaveImage(sheet, "zero_pose_matrix.png", $"cells={poses.Count}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError($"zero-pose-matrix failed: {error}");
            GetTree().Quit(1);
        }
    }

    private static void SaveImage(Image image, string name, string detail)
    {
        var projectRoot = ProjectSettings.GlobalizePath("res://");
        var repoRoot = Path.GetFullPath(Path.Combine(projectRoot, "..", ".."));
        var outputDirectory = Path.Combine(repoRoot, "artifacts");
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, name);
        var result = image.SavePng(path);
        GD.Print($"zero-stage capture path={path} {detail} result={result}");
    }

    private async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
    }

    private void Save(string directory, string name)
    {
        var image = _shot.GetTexture().GetImage();
        var path = Path.Combine(directory, name);
        var result = image.SavePng(path);
        GD.Print($"capture {path} {image.GetWidth()}x{image.GetHeight()} result={result}");
    }

    private static StandardMaterial3D Matte(string color, float roughness = 0.9f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = new Color(color),
            Roughness = roughness,
            Metallic = 0f,
        };
    }

    private static ShaderMaterial TableWood()
    {
        // Object-space grain stays fixed on the tabletop as the light moves.
        var shader = new Shader
        {
            Code = @"shader_type spatial;
varying vec3 wood_position;
float hash2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise2(vec2 p) {
    vec2 i = floor(p); vec2 f = fract(p); f = f*f*(3.0-2.0*f);
    return mix(mix(hash2(i),hash2(i+vec2(1.0,0.0)),f.x),
               mix(hash2(i+vec2(0.0,1.0)),hash2(i+vec2(1.0,1.0)),f.x),f.y);
}
void vertex() { wood_position = VERTEX; }
void fragment() {
    vec2 p = wood_position.xz;
    float broad = noise2(vec2(p.x*3.0, p.y*13.0));
    float warp = noise2(vec2(p.x*5.0, p.y*22.0));
    float line = sin(p.y*150.0 + broad*12.0 + warp*3.0);
    float fine = sin(p.y*430.0 + broad*17.0 + warp*5.0);
    float fiber = noise2(vec2(p.x*7.0, p.y*95.0));
    float grain = clamp(0.48 + 0.12*line + 0.04*fine + 0.36*(broad-0.5) + 0.14*(fiber-0.5), 0.0, 1.0);
    ALBEDO = mix(vec3(0.075,0.024,0.008), vec3(0.22,0.085,0.025), grain);
    ROUGHNESS = 0.42 + 0.10*(1.0-grain);
    SPECULAR = 0.48;
}"
        };
        return new ShaderMaterial { Shader = shader };
    }

    private static StandardMaterial3D PolishedPiece(string color) => new()
    {
        AlbedoColor = new Color(color),
        Roughness = 0.28f,
        Metallic = 0.08f,
        ClearcoatEnabled = true,
        Clearcoat = 0.45f,
        ClearcoatRoughness = 0.26f,
        DisableReceiveShadows = true,
    };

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

    private static MeshInstance3D Box(Node parent, string name, Vector3 size, Vector3 position, Material material, Vector3? rotationDegrees = null)
    {
        var node = new MeshInstance3D
        {
            Name = name,
            Mesh = new BoxMesh { Size = size },
            Position = position,
            MaterialOverride = material,
        };
        if (rotationDegrees.HasValue)
        {
            node.RotationDegrees = rotationDegrees.Value;
        }
        parent.AddChild(node);
        return node;
    }
}
