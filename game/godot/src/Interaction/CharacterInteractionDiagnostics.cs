using System;
using CaissaGame.Presentation.Characters;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>
/// Development-only overlay for the playable interaction flow. F10 toggles it.
/// It is created only in debug builds and is never referenced by a release
/// scene; it reads coordinator and presentation state and never changes either.
/// </summary>
public partial class CharacterInteractionDiagnostics : CanvasLayer
{
    private CharacterInteractionCoordinator? _coordinator;
    private CharacterPresentationController? _presentation;
    private Func<string>? _runtimeStatus;
    private PanelContainer _panel = null!;
    private Label _label = null!;
    private double _elapsed;

    public override void _Ready()
    {
        Layer = 18;
        if (!OS.IsDebugBuild())
        {
            Visible = false;
            SetProcess(false);
            SetProcessInput(false);
            return;
        }

        BuildUi();
        _panel.Visible = false;
    }

    /// <summary>Attach the coordinator and the presenter that owns the pose state.</summary>
    public void Bind(
        CharacterInteractionCoordinator coordinator,
        CharacterPresentationController? presentation,
        Func<string>? runtimeStatus = null)
    {
        _coordinator = coordinator;
        _presentation = presentation;
        _runtimeStatus = runtimeStatus;
        if (OS.IsDebugBuild())
        {
            _label.Text = "interaction diagnostics ready · F10";
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (!OS.IsDebugBuild() ||
            @event is not InputEventKey { Pressed: true, Echo: false } key ||
            key.Keycode != Key.F10)
        {
            return;
        }

        _panel.Visible = !_panel.Visible;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (!OS.IsDebugBuild() || !_panel.Visible || _coordinator is null)
        {
            return;
        }

        _elapsed += delta;
        if (_elapsed < 0.1)
        {
            return;
        }

        _elapsed = 0;
        _label.Text = BuildText();
    }

    private string BuildText()
    {
        var coordinator = _coordinator!;
        var active = coordinator.ActiveSnapshot;
        var last = coordinator.LastSnapshot;
        var snapshot = active ?? last;
        var presentation = _presentation;
        var state = presentation is null
            ? "presentation none"
            : $"state {presentation.State.ToString().ToUpperInvariant()} · " +
                $"pose {OrDash(presentation.ActivePoseId)} · " +
                $"cue {Cue(presentation.Cue)} · " +
                $"resolution {presentation.LastResolution}";
        var lines = new[]
        {
            "ZERO INTERACTION · development only",
            $"session {OrDash(coordinator.SessionId)} · character {coordinator.CharacterId}",
            $"interaction {OrDash(snapshot?.InteractionId)} · trigger {snapshot?.Trigger.ToString() ?? "—"} · " +
                $"revision {snapshot?.BoardStateRevision.ToString() ?? "—"} / {coordinator.LatestBoardRevision}",
            $"phase {(active?.Phase.ToString() ?? last?.Phase.ToString() ?? "idle")} · " +
                $"queue {coordinator.QueueDepth} · priority {snapshot?.Priority ?? 0}",
            $"dialogue {coordinator.DialogueProviderId} (last {OrDash(snapshot?.DialogueProvider)}) · " +
                $"voice {coordinator.VoiceProviderId} (last {OrDash(snapshot?.VoiceProvider)})",
            $"generation {Ms(snapshot?.GenerationMs)} · voice prep {Ms(snapshot?.VoicePreparationMs)} · " +
                $"playback {Ms(snapshot?.PlaybackMs)} · queue {Ms(snapshot?.QueueDelayMs)}",
            $"first audio {Ms(snapshot?.TimeToFirstAudioMs)} · total {Ms(snapshot?.TotalMs)}",
            $"audio prepared {snapshot?.AudioPrepared.ToString() ?? "—"} · " +
                $"started {snapshot?.PlaybackStarted.ToString() ?? "—"} · " +
                $"completed {snapshot?.PlaybackCompleted.ToString() ?? "—"}",
            $"pose {OrDash(snapshot?.PoseId ?? presentation?.ActivePoseId)} · " +
                $"emotion {OrDash(snapshot?.Emotion)} · intent {OrDash(snapshot?.Intent)}",
            state,
            $"cancellation {OrDash(coordinator.LastCancellationReason)}",
            $"failure {OrDash(coordinator.LastFailure)}",
            _runtimeStatus?.Invoke() ?? "runtime: unobserved",
        };
        return string.Join("\n", lines);
    }

    private void BuildUi()
    {
        _panel = new PanelContainer
        {
            Name = "InteractionDiagnosticsPanel",
            MouseFilter = Control.MouseFilterEnum.Stop,
            OffsetLeft = 18,
            OffsetTop = 18,
            OffsetRight = 610,
            OffsetBottom = 238,
        };
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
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
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 8,
            ContentMarginBottom = 8,
        });
        AddChild(_panel);

        _label = new Label
        {
            Text = "interaction diagnostics ready · F10",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _label.AddThemeFontSizeOverride("font_size", 10);
        _label.AddThemeColorOverride("font_color", new Color("#d8cbb8"));
        _panel.AddChild(_label);
    }

    private static string OrDash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static string Ms(long? value) => value is null ? "—" : $"{value}ms";

    private static string Cue(PresentationCue cue) =>
        $"{(cue.Emotion.Length == 0 ? "any" : cue.Emotion)}/" +
        $"{(cue.Intent.Length == 0 ? "any" : cue.Intent)}";
}
