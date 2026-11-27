using System;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Speech;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>Deterministic speech-lifetime estimates used only for text-only lines.</summary>
public static class SpeechTiming
{
    public static double EstimateSeconds(string text, double wordsPerSecond = 3.0)
    {
        var words = (text ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var estimate = words / Math.Max(0.5, wordsPerSecond);
        return Math.Clamp(estimate, 0.9, 7.0);
    }
}

/// <summary>No audio; the coordinator uses the text lifetime and an explicit EndSpeaking.</summary>
public sealed class SilentVoiceProvider : ICharacterVoiceProvider
{
    public string ProviderId => "silent";

    public Task<VoicePreparedAudio> PrepareAsync(
        CharacterDialogueRequest request,
        string speech,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            VoicePreparedAudio.Silent(SpeechTiming.EstimateSeconds(speech)));
    }
}

/// <summary>
/// Plays a prerecorded WAV fixture from the project. It exercises the real
/// AudioStreamPlayer/WAV completion path without a voice model. If the fixture
/// is missing it emits a deterministic tone of the estimated line length and
/// reports that fallback as an error, so a broken fixture is never mistaken for
/// a recorded performance.
/// </summary>
public sealed class PrerecordedVoiceProvider : ICharacterVoiceProvider
{
    private readonly string _path;

    public PrerecordedVoiceProvider(string directory, string fileName = "zero_prerecorded.wav")
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("directory is required", nameof(directory));
        }

        _path = directory.TrimEnd('/') + "/" + fileName;
    }

    public string ProviderId => "prerecorded";

    public Task<VoicePreparedAudio> PrepareAsync(
        CharacterDialogueRequest request,
        string speech,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (WavFile.TryLoad(_path, out var bytes))
        {
            return Task.FromResult(
                VoicePreparedAudio.Spoken(bytes, null, $"prerecorded:{_path}"));
        }

        var duration = SpeechTiming.EstimateSeconds(speech);
        return Task.FromResult(new VoicePreparedAudio(
            ToneWav(duration),
            duration,
            "prerecorded:tone-fallback",
            false,
            $"prerecorded fixture missing or unreadable: {_path}"));
    }

    internal static byte[] WavFromPcm(byte[] pcm, int sampleRate, bool stereo)
    {
        var channels = stereo ? 2 : 1;
        var blockAlign = channels * 2;
        var wav = new byte[44 + pcm.Length];
        WriteAscii(wav, 0, "RIFF");
        WriteInt(wav, 4, 36 + pcm.Length);
        WriteAscii(wav, 8, "WAVE");
        WriteAscii(wav, 12, "fmt ");
        WriteInt(wav, 16, 16);
        WriteShort(wav, 20, 1);
        WriteShort(wav, 22, channels);
        WriteInt(wav, 24, sampleRate);
        WriteInt(wav, 28, sampleRate * blockAlign);
        WriteShort(wav, 32, blockAlign);
        WriteShort(wav, 34, 16);
        WriteAscii(wav, 36, "data");
        WriteInt(wav, 40, pcm.Length);
        Buffer.BlockCopy(pcm, 0, wav, 44, pcm.Length);
        return wav;
    }

    /// <summary>Generate a 16-bit mono PCM tone as a development timing fixture.</summary>
    public static byte[] ToneWav(double seconds, int sampleRate = 24_000, double frequency = 220)
    {
        var clamped = Math.Clamp(seconds, 0.2, 12.0);
        var frames = Math.Max(1, (int)(sampleRate * clamped));
        var dataLength = frames * 2;
        var wav = new byte[44 + dataLength];

        WriteAscii(wav, 0, "RIFF");
        WriteInt(wav, 4, 36 + dataLength);
        WriteAscii(wav, 8, "WAVE");
        WriteAscii(wav, 12, "fmt ");
        WriteInt(wav, 16, 16);
        WriteShort(wav, 20, 1);
        WriteShort(wav, 22, 1);
        WriteInt(wav, 24, sampleRate);
        WriteInt(wav, 28, sampleRate * 2);
        WriteShort(wav, 32, 2);
        WriteShort(wav, 34, 16);
        WriteAscii(wav, 36, "data");
        WriteInt(wav, 40, dataLength);

        var edge = Math.Max(1, (int)(sampleRate * 0.02));
        for (var i = 0; i < frames; i++)
        {
            var envelope = Math.Min(
                1.0,
                Math.Min(i / (double)edge, (frames - i) / (double)edge));
            var sample = (short)(Math.Sin(2 * Math.PI * frequency * i / sampleRate) * 2400 * envelope);
            wav[44 + i * 2] = (byte)(sample & 0xff);
            wav[44 + i * 2 + 1] = (byte)((sample >> 8) & 0xff);
        }

        return wav;
    }

    private static void WriteAscii(byte[] target, int offset, string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            target[offset + i] = (byte)text[i];
        }
    }

    private static void WriteInt(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value & 0xff);
        target[offset + 1] = (byte)((value >> 8) & 0xff);
        target[offset + 2] = (byte)((value >> 16) & 0xff);
        target[offset + 3] = (byte)((value >> 24) & 0xff);
    }

    private static void WriteShort(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value & 0xff);
        target[offset + 1] = (byte)((value >> 8) & 0xff);
    }
}

/// <summary>
/// Loads a WAV from the raw project file or from the imported resource in an
/// exported PCK. Shared by the prerecorded fixture and authored voice clips so
/// neither path grows a second WAV reader.
/// </summary>
public static class WavFile
{
    public static bool Exists(string path) =>
        Godot.FileAccess.FileExists(path) ||
        ResourceLoader.Exists(path, "AudioStreamWav");

    public static bool TryLoad(string path, out byte[] wav)
    {
        wav = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        // FileAccess sees the raw fixture in the editor. An exported PCK
        // contains the imported AudioStreamWav instead, so fall back to the
        // resource loader rather than reporting a false missing-fixture error.
        if (Godot.FileAccess.FileExists(path))
        {
            var bytes = Godot.FileAccess.GetFileAsBytes(path);
            if (bytes is { Length: > 44 })
            {
                wav = bytes;
                return true;
            }
        }

        // Exists() is quiet; Load() logs an engine error for an absent clip.
        if (ResourceLoader.Exists(path) &&
            ResourceLoader.Load<AudioStreamWav>(path) is { } imported &&
            imported.Format == AudioStreamWav.FormatEnum.Format16Bits &&
            imported.Data is { Length: > 0 } pcm)
        {
            wav = PrerecordedVoiceProvider.WavFromPcm(
                pcm,
                imported.MixRate,
                imported.Stereo);
            return true;
        }

        return false;
    }
}

/// <summary>
/// Reuses the existing Chatterbox client. The request is bounded by a local
/// timeout so an unavailable service cannot hold a dialogue transaction for the
/// client's transport timeout.
/// </summary>
public sealed class ChatterboxVoiceProvider : ICharacterVoiceProvider
{
    private readonly TtsClient _client;
    private readonly string? _voice;
    private readonly TimeSpan _timeout;
    private readonly CharacterVoiceCache? _cache;
    private readonly string _modelId;
    private readonly string _voiceConfig;

    public ChatterboxVoiceProvider(
        TtsClient client,
        string? voice = null,
        double timeoutSeconds = 20,
        CharacterVoiceCache? cache = null,
        string modelId = "chatterbox-turbo",
        string voiceConfig = "pcm16-24k-v1")
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _voice = voice;
        _timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 120));
        _cache = cache;
        _modelId = modelId;
        _voiceConfig = voiceConfig;
    }

    public string ProviderId => "chatterbox";

    public async Task<VoicePreparedAudio> PrepareAsync(
        CharacterDialogueRequest request,
        string speech,
        CancellationToken cancellationToken)
    {
        var cacheable = _cache is not null && CharacterVoiceCache.IsCacheable(request.Trigger);
        var key = cacheable
            ? CharacterVoiceCache.Key(
                request.CharacterId,
                request.VoiceId,
                ProviderId,
                _modelId,
                _voiceConfig,
                speech)
            : string.Empty;
        if (cacheable && _cache!.TryGet(key, out var cached))
        {
            GD.Print(
                $"voice-cache: hit chars={speech.Length} entries={_cache.Count} " +
                $"hits={_cache.Hits} bytes={_cache.Bytes}");
            return cached with { Source = "chatterbox:cache" };
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            var result = await _client
                .SynthesizeAsync(speech, _voice, timeout.Token)
                .ConfigureAwait(false);
            if (result.Ok)
            {
                var prepared = VoicePreparedAudio.Spoken(result.Wav!, null, "chatterbox");
                if (cacheable)
                {
                    _cache!.Put(key, prepared);
                }

                return prepared;
            }

            return VoicePreparedAudio.Unavailable(result.Error ?? "chatterbox returned no audio");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return VoicePreparedAudio.Unavailable(
                $"chatterbox did not respond within {_timeout.TotalSeconds:0}s");
        }
        catch (Exception error)
        {
            return VoicePreparedAudio.Unavailable(
                $"chatterbox: {error.GetType().Name}: {error.Message}");
        }
    }
}
