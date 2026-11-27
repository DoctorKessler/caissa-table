using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Comparative check for the established two-sprite cross-fade and the optional
/// single-plane mask renderer. Two 64x64 synthetic masks with disjoint coverage
/// are faded for one second; halfway through, the rendered alpha is measured.
/// The two-sprite path must show translucent covered pixels because both layers
/// are at 0.5 alpha. The single-plane path keeps covered pixels opaque.
/// </summary>
/// <remarks>
/// This uses generated masks, never approved artwork, and requires a real
/// renderer (do not pass <c>--headless</c>). It exits 0 when the expected
/// difference is measured and writes <c>artifacts/pose_renderer_comparison.png</c>.
/// </remarks>
public partial class PoseRendererComparisonSmoke : Node
{
    private const int Size = 64;
    private const int Shot = 256;

    public override void _Ready() => _ = RunAsync();

    private async Task RunAsync()
    {
        try
        {
            var maskA = Mask(left: true);
            var maskB = Mask(left: false);

            var two = CreateViewport();
            var single = CreateViewport();

            var twoRenderer = new Sprite3DPoseRenderer
            {
                Name = "TwoSprite",
                PixelsPerMeter = Size,
                AnchorPixelY = Size / 2f,
                ExpectedTextureSize = new Vector2I(Size, Size),
                Billboard = false,
            };
            two.AddChild(twoRenderer);

            var singleRenderer = new Sprite3DSinglePlanePoseRenderer
            {
                Name = "SinglePlane",
                PixelsPerMeter = Size,
                AnchorPixelY = Size / 2f,
                ExpectedTextureSize = new Vector2I(Size, Size),
                Billboard = false,
            };
            single.AddChild(singleRenderer);

            AddChild(two);
            AddChild(single);
            await NextFrame();

            twoRenderer.Present(maskA, 0);
            singleRenderer.Present(maskA, 0);
            await NextFrame();

            twoRenderer.Present(maskB, 1.0);
            singleRenderer.Present(maskB, 1.0);
            await ToSignal(
                GetTree().CreateTimer(0.5),
                SceneTreeTimer.SignalName.Timeout);
            await ToSignal(
                RenderingServer.Singleton,
                RenderingServer.SignalName.FramePostDraw);

            var twoImage = two.GetTexture().GetImage();
            var singleImage = single.GetTexture().GetImage();
            // Sample the interior of each synthetic mask, away from the
            // linear-filtered silhouette edge, so the comparison measures
            // global alpha rather than antialiasing.
            var twoStats = Measure(twoImage, new Vector2I(84, 128), new Vector2I(172, 128));
            var singleStats = Measure(singleImage, new Vector2I(84, 128), new Vector2I(172, 128));

            GD.Print(
                $"renderer-comparison: two_sprite covered={twoStats.Covered} " +
                $"translucent={twoStats.Translucent} " +
                $"fraction={twoStats.TranslucentFraction:0.000} " +
                $"min_alpha={twoStats.MinAlpha:0.000}");
            GD.Print(
                $"renderer-comparison: single_plane covered={singleStats.Covered} " +
                $"translucent={singleStats.Translucent} " +
                $"fraction={singleStats.TranslucentFraction:0.000} " +
                $"min_alpha={singleStats.MinAlpha:0.000}");

            Check(
                twoStats.Covered > 100,
                "two-sprite masks cover enough interior pixels to measure");
            Check(
                singleStats.Covered > 100,
                "single-plane masks cover enough interior pixels to measure");
            Check(
                twoStats.TranslucentFraction > 0.5,
                "two-sprite mid-fade is globally translucent");
            Check(
                singleStats.TranslucentFraction < 0.02,
                "single-plane mid-fade keeps covered pixels opaque");

            SaveComparison(twoImage, singleImage);
            GD.Print("pose-renderer-comparison: PASS transparent-crossfade-vs-opaque-mask");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"pose-renderer-comparison: FAIL: {error}");
            GetTree().Quit(1);
        }
    }

    private SubViewport CreateViewport()
    {
        var viewport = new SubViewport
        {
            Size = new Vector2I(Shot, Shot),
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = 1.35f,
            Position = new Vector3(0f, 0f, 2f),
            Near = 0.05f,
            Far = 10f,
        };
        viewport.AddChild(camera);
        camera.Current = true;
        return viewport;
    }

    private static Texture2D Mask(bool left)
    {
        var image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var x = left ? 6 : 36;
        image.FillRect(new Rect2I(x, 8, 22, 48), Colors.Black);
        return ImageTexture.CreateFromImage(image);
    }

    private async Task NextFrame() =>
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static Stats Measure(Image image, params Vector2I[] centers)
    {
        const int radius = 15;
        var covered = 0;
        var translucent = 0;
        var minAlpha = 1f;
        foreach (var center in centers)
        {
            for (var y = center.Y - radius; y <= center.Y + radius; y++)
            {
                for (var x = center.X - radius; x <= center.X + radius; x++)
                {
                    var alpha = image.GetPixel(x, y).A;
                    if (alpha <= 0.01f)
                    {
                        continue;
                    }

                    covered++;
                    minAlpha = Math.Min(minAlpha, alpha);
                    if (alpha < 0.99f)
                    {
                        translucent++;
                    }
                }
            }
        }

        return new Stats(
            covered,
            translucent,
            covered == 0 ? 0f : translucent / (float)covered,
            covered == 0 ? 0f : minAlpha);
    }

    private static void SaveComparison(Image two, Image single)
    {
        var sheet = Image.CreateEmpty(Shot * 2, Shot, false, Image.Format.Rgba8);
        sheet.Fill(new Color("#4d535b"));
        sheet.BlendRect(two, new Rect2I(0, 0, Shot, Shot), new Vector2I(0, 0));
        sheet.BlendRect(single, new Rect2I(0, 0, Shot, Shot), new Vector2I(Shot, 0));

        var projectRoot = ProjectSettings.GlobalizePath("res://");
        var repoRoot = Path.GetFullPath(Path.Combine(projectRoot, "..", ".."));
        var outputDirectory = Path.Combine(repoRoot, "artifacts");
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, "pose_renderer_comparison.png");
        var result = sheet.SavePng(path);
        GD.Print(
            $"renderer-comparison: image={path} left=two-sprite right=single-plane " +
            $"result={result}");
    }

    private static void Check(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }

        GD.Print($"pose-renderer-comparison: ok: {label}");
    }

    private readonly record struct Stats(
        int Covered,
        int Translucent,
        float TranslucentFraction,
        float MinAlpha);
}
