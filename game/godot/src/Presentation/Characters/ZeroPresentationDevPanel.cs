using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Development-only control panel for the production Zero presentation. It
/// exposes the semantic cue vocabulary, every registered pose, the lifecycle
/// states, transition duration, camera POV and the optional renderer comparison.
/// The simulated line is driven by a real <see cref="AudioStreamPlayer"/>, so the
/// audio-finished signal is the authority for the Speaking -> Settling edge.
/// </summary>
/// <remarks>
/// The panel is created only when <see cref="OS.IsDebugBuild"/> is true and is
/// never referenced by <c>Main.tscn</c>. <see cref="Bind"/> is called by the
/// development stage after the projection exists.
/// </remarks>
public partial class ZeroPresentationDevPanel : CanvasLayer
{
    private ZeroProjection? _projection;
    private Blockout? _stage;
    private Label _status = null!;
    private Label _fadeLabel = null!;
    private OptionButton _emotion = null!;
    private OptionButton _intent = null!;
    private OptionButton _renderer = null!;
    private HSlider _fade = null!;
    private CheckButton _pause = null!;
    private AudioStreamPlayer _voice = null!;
    private bool _built;

    public override void _Ready()
    {
        Layer = 20;
        if (!OS.IsDebugBuild())
        {
            Visible = false;
            SetProcess(false);
        }
    }

    /// <summary>Attach the panel to a projection and the stage that owns the camera.</summary>
    public void Bind(ZeroProjection projection, Blockout stage)
    {
        _projection = projection;
        _stage = stage;
        if (!OS.IsDebugBuild() || _built)
        {
            return;
        }

        BuildUi();
        _built = true;
    }

    public override void _Process(double delta)
    {
        if (!_built || _projection?.Presentation is null)
        {
            return;
        }

        UpdateStatus();
    }

    private void BuildUi()
    {
        var projection = _projection!;
        var presentation = projection.Presentation!;
        if (projection.Registry is null)
        {
            GD.PushError("ZeroPresentationDevPanel requires a loaded projection registry.");
            return;
        }

        var root = new Control
        {
            Name = "PanelRoot",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        var panel = new PanelContainer
        {
            Name = "ZeroPresentationPanel",
            MouseFilter = Control.MouseFilterEnum.Stop,
            AnchorLeft = 1f,
            AnchorTop = 0f,
            AnchorRight = 1f,
            AnchorBottom = 1f,
            OffsetLeft = -404f,
            OffsetRight = -12f,
            OffsetTop = 12f,
            OffsetBottom = -12f,
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.03f, 0.028f, 0.025f, 0.94f),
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
        root.AddChild(panel);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 12);
        margin.AddThemeConstantOverride("margin_right", 10);
        margin.AddThemeConstantOverride("margin_top", 10);
        margin.AddThemeConstantOverride("margin_bottom", 10);
        panel.AddChild(margin);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        margin.AddChild(scroll);

        var column = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(360f, 0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        column.AddThemeConstantOverride("separation", 7);
        scroll.AddChild(column);

        AddLabel(column, "ZERO PRESENTATION", 15, "#d8b36a");
        AddLabel(
            column,
            "Development only. Not mounted in Main.tscn.",
            10,
            "#9a8c7a",
            wrap: true);

        _status = AddLabel(column, "loading…", 11, "#e8dcc8", wrap: true);
        _status.CustomMinimumSize = new Vector2(0f, 146f);

        AddSection(column, "LIFECYCLE");
        var states = new GridContainer { Columns = 3 };
        states.AddThemeConstantOverride("h_separation", 5);
        states.AddThemeConstantOverride("v_separation", 5);
        column.AddChild(states);
        AddButton(states, "Idle", () => presentation.ResetToIdle());
        AddButton(states, "Listening", () => presentation.BeginListening(CurrentCue()));
        AddButton(states, "Processing", () => presentation.BeginProcessing(CurrentCue()));
        AddButton(states, "Speaking", () => presentation.BeginSpeaking(CurrentCue()));
        AddButton(states, "Settling", () => presentation.EndSpeaking());
        AddButton(states, "Interrupt", InterruptSpeech);

        _pause = new CheckButton
        {
            Text = "Pause hold cycling",
            ButtonPressed = presentation.IsPaused,
        };
        _pause.AddThemeFontSizeOverride("font_size", 11);
        _pause.Toggled += paused => presentation.PauseCycling(paused);
        column.AddChild(_pause);

        AddSection(column, "SEMANTIC CUE");
        _emotion = AddOptions(column, "Emotion", projection.Registry.EmotionTags);
        _intent = AddOptions(column, "Intent", projection.Registry.IntentTags);
        var cueRow = new HBoxContainer();
        cueRow.AddThemeConstantOverride("separation", 5);
        column.AddChild(cueRow);
        AddButton(cueRow, "Apply cue", () => presentation.RequestCue(CurrentCue()));
        AddButton(cueRow, "Clear cue", () =>
        {
            _emotion.Selected = 0;
            _intent.Selected = 0;
            presentation.RequestCue(PresentationCue.Empty);
        });

        AddSection(column, "TRANSITION");
        _fade = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 1.0,
            Step = 0.01,
            Value = presentation.TransitionSeconds,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _fade.ValueChanged += value => projection.SetTransitionSeconds(value);
        column.AddChild(_fade);
        _fadeLabel = AddLabel(
            column,
            $"fade {presentation.TransitionSeconds:0.00}s",
            10,
            "#9a8c7a");

        AddSection(column, "RENDERER");
        _renderer = new OptionButton
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _renderer.AddItem("Two-sprite crossfade (default)");
        _renderer.AddItem("Single-plane mask prototype");
        _renderer.Selected = projection.UsingSinglePlane ? 1 : 0;
        _renderer.ItemSelected += index =>
        {
            if (!projection.UseSinglePlane(index == 1))
            {
                _renderer.Selected = projection.UsingSinglePlane ? 1 : 0;
            }
        };
        column.AddChild(_renderer);

        AddSection(column, "CAMERA");
        var cameras = new GridContainer { Columns = 2 };
        cameras.AddThemeConstantOverride("h_separation", 5);
        cameras.AddThemeConstantOverride("v_separation", 5);
        column.AddChild(cameras);
        AddButton(cameras, "Production trainer", () =>
            _stage?.SetPov(StagePov.SeatedTrainer));
        AddButton(cameras, "Full-body inspect", () =>
            _stage?.SetPov(StagePov.CharacterInspection));

        AddSection(column, "POSE INSPECTION");
        var poses = new GridContainer { Columns = 2 };
        poses.AddThemeConstantOverride("h_separation", 5);
        poses.AddThemeConstantOverride("v_separation", 5);
        column.AddChild(poses);
        foreach (var pose in projection.Registry.Poses)
        {
            var id = pose.PoseId;
            AddButton(poses, id, () => projection.InspectPose(id));
        }

        AddSection(column, "SIMULATED DIALOGUE");
        var dialogue = new GridContainer { Columns = 2 };
        dialogue.AddThemeConstantOverride("h_separation", 5);
        dialogue.AddThemeConstantOverride("v_separation", 5);
        column.AddChild(dialogue);
        AddButton(dialogue, "Run full cycle", RunDialogueCycle);
        AddButton(dialogue, "Speak 1.1 s", SimulateSpeech);
        AddButton(dialogue, "Stop audio", InterruptSpeech);
        AddButton(dialogue, "Reset", () => presentation.ResetToIdle());

        _voice = new AudioStreamPlayer { Name = "SimulatedVoice" };
        AddChild(_voice);
        presentation.BindVoice(_voice);

        AddLabel(
            column,
            "The tone is only an audio lifetime; the pose comes from the registry. " +
            "Space in the isolated preview still pauses its own cycling.",
            9,
            "#7f6f5c",
            wrap: true);
    }

    private void UpdateStatus()
    {
        var projection = _projection!;
        var presentation = projection.Presentation!;
        var renderer = projection.UsingSinglePlane
            ? (object?)projection.SinglePlaneRenderer
            : projection.CrossfadeRenderer;
        var layerLine = projection.UsingSinglePlane && projection.SinglePlaneRenderer is { } single
            ? $"plane blend {single.Blend:0.00} · layers {single.VisibleSpriteCount}"
            : projection.CrossfadeRenderer is { } cross
                ? $"front {TextureName(cross.FrontTexture)} {cross.FrontOpacity:0.00} · " +
                    $"back {TextureName(cross.BackTexture)} {cross.BackOpacity:0.00} · " +
                    $"layers {cross.VisibleSpriteCount}"
                : "renderer unavailable";
        var busy = projection.CrossfadeRenderer?.IsBusy == true ||
            projection.SinglePlaneRenderer?.IsBusy == true;
        _status.Text =
            $"state {presentation.State.ToString().ToUpperInvariant()} · " +
            $"pose {OrDash(presentation.ActivePoseId)}\n" +
            $"cue {CueLabel(presentation.Cue)} · hold {Hold(presentation.HoldRemaining)} · " +
            $"paused {(presentation.IsPaused ? "yes" : "no")} · " +
            $"inspect {(presentation.IsInspecting ? "yes" : "no")}\n" +
            $"resolution {presentation.LastResolution}\n" +
            $"request {presentation.LastRequest}\n" +
            $"fade {presentation.TransitionSeconds:0.00}s · busy {(busy ? "yes" : "no")} · " +
            $"voice {(presentation.HasVoice ? "bound" : "none")} " +
            $"{(_voice?.Playing == true ? "playing" : "idle")}\n" +
            $"renderer {(projection.UsingSinglePlane ? "single-plane" : "two-sprite")} · " +
            $"{layerLine}\n" +
            $"registry {projection.Registry?.Poses.Count ?? 0} · " +
            $"default {projection.Registry?.DefaultPoseId ?? "—"} · " +
            $"camera {_stage?.CurrentPov.ToString() ?? "—"}";

        _fadeLabel.Text = $"fade {presentation.TransitionSeconds:0.00}s";
        if (Math.Abs(_fade.Value - presentation.TransitionSeconds) > 0.001)
        {
            _fade.Value = presentation.TransitionSeconds;
        }
    }

    private void SimulateSpeech()
    {
        if (_projection is not { Presentation: { } presentation })
        {
            return;
        }

        _voice.Stop();
        _voice.Stream = ToneStream(1.1);
        presentation.BeginSpeaking(CurrentCue());
        _voice.Play();
    }

    private void InterruptSpeech()
    {
        _voice?.Stop();
        _projection?.Presentation?.EndSpeaking(true);
    }

    private async void RunDialogueCycle()
    {
        if (_projection is not { Presentation: { } presentation })
        {
            return;
        }

        try
        {
            presentation.BeginListening(CurrentCue());
            await ToSignal(
                GetTree().CreateTimer(0.6),
                SceneTreeTimer.SignalName.Timeout);
            presentation.BeginProcessing(CurrentCue());
            await ToSignal(
                GetTree().CreateTimer(0.8),
                SceneTreeTimer.SignalName.Timeout);
            if (_projection is not null && IsInstanceValid(_projection))
            {
                SimulateSpeech();
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero presentation simulator failed: {error.Message}");
        }
    }

    private PresentationCue CurrentCue() => new(
        SelectedTag(_emotion),
        SelectedTag(_intent));

    private static string SelectedTag(OptionButton options) =>
        options.Selected <= 0 ? string.Empty : options.GetItemText(options.Selected);

    private OptionButton AddOptions(
        VBoxContainer parent,
        string label,
        IReadOnlyList<string> tags)
    {
        AddLabel(parent, label, 10, "#9a8c7a");
        var options = new OptionButton
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        options.AddItem("(any)");
        foreach (var tag in tags)
        {
            options.AddItem(tag);
        }

        options.Selected = 0;
        parent.AddChild(options);
        return options;
    }

    private static Label AddLabel(
        Container parent,
        string text,
        int size,
        string color,
        bool wrap = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap
                ? TextServer.AutowrapMode.WordSmart
                : TextServer.AutowrapMode.Off,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", new Color(color));
        parent.AddChild(label);
        return label;
    }

    private static void AddSection(Container parent, string title)
    {
        var separator = new HSeparator();
        parent.AddChild(separator);
        AddLabel(parent, title, 10, "#d8b36a");
    }

    private static Button AddButton(Container parent, string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0f, 28f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        button.AddThemeFontSizeOverride("font_size", 10);
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    private static string TextureName(Texture2D? texture) =>
        texture is null ? "—" : Path.GetFileName(texture.ResourcePath);

    private static string OrDash(string value) => value.Length == 0 ? "—" : value;

    private static string CueLabel(PresentationCue cue) =>
        $"{(cue.Emotion.Length == 0 ? "any" : cue.Emotion)}/" +
        $"{(cue.Intent.Length == 0 ? "any" : cue.Intent)}";

    private static string Hold(double seconds) =>
        double.IsFinite(seconds) ? $"{Math.Max(0, seconds):0.0}s" : "held";

    private static AudioStreamWav ToneStream(double seconds)
    {
        const int rate = 22_050;
        var count = Math.Max(1, (int)(rate * seconds));
        var data = new byte[count * 2];
        var edge = Math.Max(1, (int)(rate * 0.02));
        for (var i = 0; i < count; i++)
        {
            var fade = Math.Min(1.0, Math.Min(i / (double)edge, (count - i) / (double)edge));
            var sample = (short)(Math.Sin(2 * Math.PI * 220 * i / rate) * 900 * fade);
            data[i * 2] = (byte)(sample & 0xff);
            data[i * 2 + 1] = (byte)((sample >> 8) & 0xff);
        }

        return new AudioStreamWav
        {
            Data = data,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = false,
        };
    }
}
