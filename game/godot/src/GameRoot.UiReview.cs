using System;
using System.IO;
using System.Threading.Tasks;
using Caissa.Core.Engines;
using CaissaGame.Interaction;
using CaissaGame.Runtime;
using Godot;

namespace CaissaGame;

/// <summary>
/// Debug-only rendered-window review. CAISSA_UI_REVIEW=full walks the normal
/// controls and writes PNGs under artifacts/phase4_ui; CAISSA_UI_REVIEW=degraded
/// captures startup with unreachable services. It is not referenced in release.
/// </summary>
public partial class GameRoot
{
    private bool _uiReviewStarted;

    private async Task MaybeRunUiReviewAsync()
    {
        var scenario = System.Environment.GetEnvironmentVariable("CAISSA_UI_REVIEW");
        if (_uiReviewStarted || !OS.IsDebugBuild() || string.IsNullOrWhiteSpace(scenario))
        {
            return;
        }

        _uiReviewStarted = true;

        if (DisplayServer.GetName() == "headless")
        {
            GD.PushWarning("ui-review: requires a rendered window, not --headless");
            return;
        }

        var directory = Path.Combine(EngineLocator.RepositoryRoot, "artifacts", "phase4_ui");
        Directory.CreateDirectory(directory);
        try
        {
            await ToSignal(
                GetTree().CreateTimer(scenario == "degraded" ? 2.5 : 1.2),
                SceneTreeTimer.SignalName.Timeout);
            if (scenario == "degraded")
            {
                // Give the bounded health probes their normal completion time;
                // the capture is of the terminal fallback state, not a spinner.
                await WaitForUi(() => !ServiceProbePending(), 40);
            }

            await CaptureUi(directory, scenario == "degraded"
                ? "degraded_startup"
                : "01_startup");
            if (scenario == "degraded")
            {
                return;
            }

            await WaitForUi(() => !_busy && _interactions is { HasActive: false, QueueDepth: 0 }, 12);
            OnSquarePressed(12); // e2
            await CaptureUi(directory, "02_piece_selection");
            OnSquarePressed(28); // e4
            await WaitForUi(() => !_busy, 12);
            await CaptureUi(directory, "03_gameplay");
            await WaitForUi(
                () => _interactions is { HasActive: false, QueueDepth: 0 },
                12);

            _zeroInput.Text = "What should I focus on?";
            await CaptureUi(directory, "04_freeform_input");

            // Use the real Ask button path, not the private helper, so the
            // rendered control and its submit handler are both exercised.
            _zeroSend.EmitSignal(BaseButton.SignalName.Pressed);
            _zeroInput.Text = string.Empty;
            await ToSignal(
                GetTree().CreateTimer(0.7),
                SceneTreeTimer.SignalName.Timeout);
            await CaptureUi(directory, "05_dialogue_playback");
            await WaitForUi(
                () => !_busy && _interactions is { HasActive: false, QueueDepth: 0 },
                20);
            await CaptureUi(directory, "06_answer_complete");

            var hint = SubmitZeroQuestionAsync(CharacterQuestionKind.Hint, string.Empty);
            await ToSignal(
                GetTree().CreateTimer(0.5),
                SceneTreeTimer.SignalName.Timeout);
            await CaptureUi(directory, "07_assistance");
            await hint;

            _resignButton.EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(
                GetTree().CreateTimer(1.0),
                SceneTreeTimer.SignalName.Timeout);
            await CaptureUi(directory, "08_match_completion");

            // Exercise the remaining player controls through their real
            // handlers, then leave the review on a fresh, muted match.
            StartNewGame();
            await ToSignal(
                GetTree().CreateTimer(0.8),
                SceneTreeTimer.SignalName.Timeout);
            await CaptureUi(directory, "09_new_game");

            _opponentPicker.Selected = 1;
            OnOpponentSelected(1);
            OnVoiceToggled(false);
            _voiceToggle.ButtonPressed = false;
            await ToSignal(
                GetTree().CreateTimer(0.8),
                SceneTreeTimer.SignalName.Timeout);
            await CaptureUi(directory, "10_opponent_muted");
            OnVoiceToggled(true);
            _voiceToggle.ButtonPressed = true;

            foreach (var kind in new[]
            {
                CharacterQuestionKind.Evaluation,
                CharacterQuestionKind.LastMove,
                CharacterQuestionKind.Performance,
            })
            {
                await SubmitZeroQuestionAsync(kind, string.Empty);
                await WaitForUi(
                    () => _interactions is { HasActive: false, QueueDepth: 0 },
                    12);
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"ui-review: {error.Message}");
        }
        finally
        {
            GetTree().Quit(0);
        }
    }

    private bool ServiceProbePending() =>
        _runtime.Get("llm")?.State is RuntimeServiceState.Starting or
            RuntimeServiceState.Loading or
            RuntimeServiceState.WarmingUp ||
        _runtime.Get("tts")?.State is RuntimeServiceState.Starting or
            RuntimeServiceState.Loading or
            RuntimeServiceState.WarmingUp;

    private async Task WaitForUi(Func<bool> condition, double timeoutSeconds)
    {
        var deadline = (long)Time.GetTicksMsec() + (long)(timeoutSeconds * 1000);
        while (!condition() && (long)Time.GetTicksMsec() < deadline)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task CaptureUi(string directory, string name)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var image = GetViewport().GetTexture().GetImage();
        var path = Path.Combine(directory, $"{name}.png");
        var error = image.SavePng(path);
        GD.Print(
            error == Error.Ok
                ? $"ui-review: captured {path} size={image.GetWidth()}x{image.GetHeight()}"
                : $"ui-review: capture failed {name}: {error}");
    }
}
