using CaissaGame.Presentation.Characters;
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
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
/// Temporary framing blockout for the 3D stage. Builds a compact dark room
/// with box proxies for the table and board, loads the single static
/// placeholder trainer, then renders the 780x650 POV poses to
/// <c>blender/renders/</c> and quits.
/// Only the trainer is an unlit silhouette; every other surface uses normal PBR
/// and the room is keyed by one pendant lamp. There is no player body: the
/// camera is the player's head.
/// </summary>
/// <remarks>
/// Development-only scene. It is not part of <c>Main.tscn</c> and must not ship.
/// The trainer is the static, unanimated QBX mesh exported from
/// <c>blender/trainer_static.blend</c>. Run it with:
/// <code>
/// Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
///   --resolution 400x300 res://scenes/Blockout.tscn
/// </code>
/// </remarks>
public partial class Blockout : Node3D
{
    private const int ShotWidth = 780;
    private const int ShotHeight = 650;

    // The chess set's playing surface sits 0.0156 m above the table top:
    // (0.704 - 0.006) source units * 0.022357. BoardRoot is at the surface.
    private const float TableTop = 0.753f;

    private const string TrainerPath = "res://assets/models/char_trainer.glb";
    private const string ZeroProjectionPath = "res://scenes/ZeroProjection.tscn";
    private const float ZeroStageZ = -1.90f;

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

    /// <summary>Initial camera preset; the dev stage starts on the production trainer shot.</summary>
    [Export] public StagePov InitialPov { get; set; } = StagePov.SeatedBoard;

    private SubViewport _shot = null!;
    private Camera3D _povCamera = null!;
    private Marker3D _zeroAnchor = null!;
    private ZeroProjection? _zeroProjection;
    private Node3D? _boardPiecesRoot;
    private MeshInstance3D?[] _stagePieces = Array.Empty<MeshInstance3D?>();
    private readonly Dictionary<string, BoxMesh> _stageMeshes = new(StringComparer.Ordinal);
    private StandardMaterial3D? _stageIvory;
    private StandardMaterial3D? _stageEbony;
    private float _boardSurfaceY = 0.0156f;

    /// <summary>Environment-owned marker that defines Zero's feet placement.</summary>
    public Marker3D ZeroAnchor => _zeroAnchor;

    /// <summary>The stage's own 3D viewport, for a playable host to display.</summary>
    public SubViewport ShotViewport => _shot;

    /// <summary>One occupied square as the referee reports it. Rendering data only.</summary>
    public readonly record struct StageBoardPiece(int Square, char Symbol, bool IsWhite);

    /// <summary>The mounted production character, or null on the legacy blockout.</summary>
    public ZeroProjection? Projection => _zeroProjection;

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
        BuildRoom();
        BuildTable();
        BuildBoard();
        BuildZeroAnchor();
        if (MountZero)
        {
            BuildZeroBackdrop();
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

    private void BuildZeroBackdrop()
    {
        // The approved silhouette is pure black and the lit back wall falls to
        // near black at this distance. A quiet warm panel keeps the head and
        // shoulders readable without changing the artwork, room or camera.
        var gradient = new Gradient
        {
            Colors = new[]
            {
                new Color("#5c5145"),
                new Color("#443c33"),
                new Color(0.29f, 0.26f, 0.23f, 0f),
            },
            Offsets = new[] { 0f, 0.62f, 1f },
        };
        var wash = new GradientTexture2D
        {
            Gradient = gradient,
            Width = 256,
            Height = 320,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f),
            FillTo = new Vector2(1f, 0.5f),
        };
        var panel = new MeshInstance3D
        {
            Name = "ZeroBackdrop",
            Mesh = new QuadMesh { Size = new Vector2(2.2f, 2.8f) },
            Position = new Vector3(0f, 1.28f, -2.56f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = wash,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
            },
        };
        _shot.AddChild(panel);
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

    /// <summary>Apply one of the stage's fixed camera presets.</summary>
    public void SetPov(StagePov pov)
    {
        CurrentPov = pov;
        switch (pov)
        {
            case StagePov.SeatedBoard:
                SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: -30.5f, fov: 34f);
                break;
            case StagePov.SeatedTrainer:
                SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: 1.5f, fov: 32f);
                break;
            case StagePov.LeanedGameplay:
                SetPov(new Vector3(0f, 1.66f, -0.20f), pitchDegrees: -48f, fov: 34f);
                break;
            case StagePov.CharacterInspection:
                // Same production eye position with a wider review lens. This is
                // development-only; it does not replace the production POVs.
                SetPov(new Vector3(0f, 1.36f, 0.02f), pitchDegrees: -14f, fov: 62f);
                break;
        }
    }

    private void BuildEnvironment()
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("#050403"),
            // Low ambient fill keeps the normal-PBR room readable; the pendant
            // remains the only light fixture. The trainer is unshaded.
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("#6d6459"),
            AmbientLightEnergy = 0.35f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = false,
        };
        _shot.AddChild(new WorldEnvironment { Environment = environment });
    }

    private void BuildRoom()
    {
        var root = new Node3D { Name = "RoomBlockout" };
        _shot.AddChild(root);

        var wall = Matte("#3d3935", 0.85f);
        var floor = Matte("#2a2724", 0.80f);
        var ceiling = Matte("#34302c", 0.90f);

        // A compact room is enough for the three POVs; no deep tunnel or ribs.
        const float length = 4.0f;
        var centerZ = -0.70f;

        Box(root, "Floor", new Vector3(3.30f, 0.10f, length), new Vector3(0f, -0.05f, centerZ), floor);
        Box(root, "Ceiling", new Vector3(3.30f, 0.10f, length), new Vector3(0f, 2.53f, centerZ), ceiling);
        Box(root, "WallLeft", new Vector3(0.10f, 2.48f, length), new Vector3(-1.65f, 1.24f, centerZ), wall);
        Box(root, "WallRight", new Vector3(0.10f, 2.48f, length), new Vector3(1.65f, 1.24f, centerZ), wall);
        Box(root, "BackWall", new Vector3(3.30f, 2.48f, 0.10f), new Vector3(0f, 1.24f, -2.70f), wall);
    }

    private void BuildTable()
    {
        var root = new Node3D { Name = "TableBlockout" };
        _shot.AddChild(root);

        var wood = Matte("#4a3524", 0.55f);
        const float tableZ = -1.0f;

        Box(root, "Top", new Vector3(1.46f, 0.06f, 0.62f), new Vector3(0f, TableTop - 0.03f, tableZ), wood);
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
        var root = new Node3D { Name = "BoardBlockout", Position = new Vector3(0f, TableTop, -1.0f) };
        _shot.AddChild(root);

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

        if (MirrorBoard)
        {
            _stagePieces = new MeshInstance3D?[64];
            return;
        }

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
    /// Number of visible referee proxy pieces. It is a read-only view of the
    /// last <see cref="SyncBoard"/> call, not an independent board state.
    /// </summary>
    public int StagePieceCount
    {
        get
        {
            var count = 0;
            foreach (var piece in _stagePieces)
            {
                if (piece is { Visible: true })
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Copy referee occupancy into the 3D proxy pieces. Called on the main thread
    /// after a move; no legality, turn or result logic lives here.
    /// </summary>
    public void SyncBoard(IReadOnlyList<StageBoardPiece> pieces)
    {
        if (!MirrorBoard || _boardPiecesRoot is null)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(pieces);
        var occupied = new Dictionary<int, StageBoardPiece>();
        foreach (var piece in pieces)
        {
            if (piece.Square is >= 0 and < 64)
            {
                occupied[piece.Square] = piece;
            }
        }

        for (var square = 0; square < 64; square++)
        {
            var node = EnsureStagePiece(square);
            if (!occupied.TryGetValue(square, out var piece))
            {
                node.Visible = false;
                continue;
            }

            var height = StageHeight(piece.Symbol);
            node.Mesh = StageMesh(piece.Symbol, height);
            node.MaterialOverride = piece.IsWhite ? _stageIvory : _stageEbony;
            node.Position = new Vector3(
                -0.1925f + (square % 8) * 0.055f,
                _boardSurfaceY + height / 2f,
                0.1925f - (square / 8) * 0.055f);
            node.Visible = true;
        }
    }

    private MeshInstance3D EnsureStagePiece(int square)
    {
        var existing = _stagePieces[square];
        if (existing is not null)
        {
            return existing;
        }

        var node = new MeshInstance3D
        {
            Name = $"RefereePiece_{square}",
            Visible = false,
        };
        _boardPiecesRoot!.AddChild(node);
        _stagePieces[square] = node;
        return node;
    }

    private BoxMesh StageMesh(char symbol, float height)
    {
        var key = $"{symbol}:{height:0.0000}";
        if (!_stageMeshes.TryGetValue(key, out var mesh))
        {
            mesh = new BoxMesh { Size = new Vector3(0.036f, height, 0.036f) };
            _stageMeshes[key] = mesh;
        }

        return mesh;
    }

    private static float StageHeight(char symbol) => symbol switch
    {
        'K' => 0.0978f,
        'Q' => 0.0893f,
        'B' => 0.0805f,
        'N' => 0.0728f,
        'R' => 0.0595f,
        _ => 0.0592f,
    };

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
        var root = new Node3D { Name = "Trainer", Position = new Vector3(0f, 0f, -1.90f) };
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
        // One pendant lamp between the seat and the trainer. Its visible cone
        // shade hangs over the table; the spot is the only light in the room.
        var root = new Node3D { Name = "PendantLamp" };
        _shot.AddChild(root);

        const float lampZ = -0.95f;
        Box(root, "Cord", new Vector3(0.012f, 0.20f, 0.012f),
            new Vector3(0f, 2.43f, lampZ), Matte("#171411", 1f));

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
            Position = new Vector3(0f, 2.26f, lampZ),
            MaterialOverride = Matte("#1b1713", 0.8f),
        };
        root.AddChild(shade);

        var bulb = new MeshInstance3D
        {
            Name = "PendantBulb",
            Mesh = new SphereMesh { Radius = 0.045f, Height = 0.09f, RadialSegments = 16, Rings = 8 },
            Position = new Vector3(0f, 2.12f, lampZ),
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color("#ffe0b0"),
                EmissionEnabled = true,
                Emission = new Color("#ffd49a"),
                EmissionEnergyMultiplier = 2f,
            },
        };
        root.AddChild(bulb);

        var spot = new SpotLight3D
        {
            Name = "PendantCone",
            Position = new Vector3(0f, 2.10f, lampZ),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            LightColor = new Color("#ffd7a5"),
            LightEnergy = 8f,
            SpotRange = 5.5f,
            SpotAngle = 42f,
            SpotAttenuation = 1f,
            ShadowEnabled = false,
        };
        _shot.AddChild(spot);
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
            SetPov(StagePov.SeatedTrainer);
            await ToSignal(
                GetTree().CreateTimer(1.0),
                SceneTreeTimer.SignalName.Timeout);
            await WaitFrames(3);
            var image = GetTree().Root.GetTexture().GetImage();
            SaveImage(
                image,
                "zero_stage_ui.png",
                $"dev stage UI {image.GetWidth()}x{image.GetHeight()}");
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
