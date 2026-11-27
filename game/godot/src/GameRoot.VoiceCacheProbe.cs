using System;
using System.Threading.Tasks;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

/// <summary>
/// Development-only real-TTS cache probe. It speaks the same authored session
/// line twice so the first synthesis and the bounded cache hit can be compared.
/// Enable with CAISSA_VOICE_CACHE_PROBE=1; it is absent from release behavior.
/// </summary>
public partial class GameRoot
{
    private async Task MaybeRunVoiceCacheProbeAsync()
    {
        if (!OS.IsDebugBuild() ||
            System.Environment.GetEnvironmentVariable("CAISSA_VOICE_CACHE_PROBE") != "1" ||
            _voiceCache is null ||
            _chatterboxVoice is null)
        {
            return;
        }

        try
        {
            for (var i = 0; i < 60 && !_ttsReady; i++)
            {
                await ToSignal(
                    GetTree().CreateTimer(0.5),
                    SceneTreeTimer.SignalName.Timeout);
            }

            await WaitForUi(
                () => !_busy && _interactions is { HasActive: false, QueueDepth: 0 },
                20);
            if (!_ttsReady)
            {
                GD.PushWarning("voice-cache-probe: TTS did not become ready");
                return;
            }

            var request = BuildInteractionRequest(
                DialogueTrigger.SessionStart,
                CharacterQuestionKind.None,
                string.Empty,
                "Greet me and name the current training task in one or two short sentences.",
                significant: false,
                requireRevision: false) with
            {
                ProviderPreference = DialogueProviderPreference.Scripted,
                Facts = BuildInteractionRequest(
                    DialogueTrigger.SessionStart,
                    CharacterQuestionKind.None,
                    string.Empty,
                    "probe",
                    significant: false,
                    requireRevision: false).Facts with
                {
                    Greeting = "Cache probe: hold the same line.",
                },
            };

            // SessionStart is one-shot per session. Use two debug sessions so the
            // same line is requested twice without changing the cache key.
            _interactions!.BeginSession("cache-probe-a");
            var first = await _interactions.RequestAsync(request with
            {
                SessionId = "cache-probe-a",
            });
            _interactions.BeginSession("cache-probe-b");
            var second = await _interactions.RequestAsync(request with
            {
                SessionId = "cache-probe-b",
            });
            GD.Print(
                $"voice-cache-probe: first_voice_ms={first.VoicePreparationMs} " +
                $"second_voice_ms={second.VoicePreparationMs} " +
                $"entries={_voiceCache.Count} hits={_voiceCache.Hits} " +
                $"misses={_voiceCache.Misses} bytes={_voiceCache.Bytes} " +
                $"first_provider={first.VoiceProvider} second_provider={second.VoiceProvider}");
        }
        catch (Exception error)
        {
            GD.PushWarning($"voice-cache-probe: {error.Message}");
        }
        finally
        {
            GetTree().Quit(0);
        }
    }
}
