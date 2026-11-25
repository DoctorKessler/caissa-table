using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace CaissaGame;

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

    private SubViewport _shot = null!;
    private Camera3D _povCamera = null!;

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
        AddChild(_shot);

        BuildEnvironment();
        BuildRoom();
        BuildTable();
        BuildBoard();
        BuildTrainer();
        BuildLights();
        BuildCamera();

        _ = CaptureAsync();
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

        var ivory = Matte("#e6d8bf", 0.45f);
        var ebony = Matte("#161616", 0.35f);
        string[] backRank = { "rook", "knight", "bishop", "queen", "king", "bishop", "knight", "rook" };
        float[] backHeight = { 0.0595f, 0.0728f, 0.0805f, 0.0893f, 0.0978f, 0.0805f, 0.0728f, 0.0595f };

        for (var file = 0; file < 8; file++)
        {
            AddPiece(root, file, 0, backRank[file], backHeight[file], surfaceY, ivory);
            AddPiece(root, file, 1, "pawn", 0.0592f, surfaceY, ivory);
            AddPiece(root, file, 6, "pawn", 0.0592f, surfaceY, ebony);
            AddPiece(root, file, 7, backRank[file], backHeight[file], surfaceY, ebony);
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
