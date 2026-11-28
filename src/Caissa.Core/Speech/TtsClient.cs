using System.Net.Http.Json;
using System.Text.Json;

namespace Caissa.Core.Speech;

/// <summary>Result of a synthesis attempt; the error is for the UI, never fatal.</summary>
public sealed record TtsResult(byte[]? Wav, string? Error)
{
    public bool Ok => Wav is { Length: > 44 };
}

/// <summary>
/// Calls the local Chatterbox Turbo service and returns 16-bit PCM WAV bytes.
/// The game keeps playing without voice when the service is absent or busy.
/// </summary>
public sealed class TtsClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public TtsClient(string baseUrl, HttpClient? http = null)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    }

    /// <summary>True when the service is up and its model is loaded.</summary>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _http.GetAsync($"{_baseUrl}/health", cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return json.RootElement.TryGetProperty("ready", out var ready) && ready.GetBoolean();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Return voice IDs advertised by the service, or an empty list on transport or schema failure.</summary>
    public async Task<IReadOnlyList<string>> GetAvailableVoicesAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _http.GetAsync($"{_baseUrl}/voices", cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Array.Empty<string>();
            }

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (!json.RootElement.TryGetProperty("voices", out var voices) ||
                voices.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<string>();
            }

            return voices.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!)
                .ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Synthesise <paramref name="text"/> with the named voice. A missing voice file
    /// means the model's default voice. Never throws for transport failures.
    /// </summary>
    public async Task<TtsResult> SynthesizeAsync(
        string text,
        string? voice = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(
                $"{_baseUrl}/speak",
                new { text = PronunciationText(text), voice },
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                return new TtsResult(null, $"TTS {response.StatusCode}: {Truncate(detail)}");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            return new TtsResult(bytes, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            return new TtsResult(null, error.Message);
        }
    }

    /// <summary>Prepare text for speech only: Coty is pronounced like Cody. Displayed dialogue is unchanged.</summary>
    public static string PronunciationText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return System.Text.RegularExpressions.Regex.Replace(text,
            @"(?<![\p{L}\p{N}_])Coty(?![\p{L}\p{N}_])", "Cody",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    private static string Truncate(string text) =>
        text.Length <= 200 ? text : text[..200] + "…";

    public void Dispose() => _http.Dispose();
}
