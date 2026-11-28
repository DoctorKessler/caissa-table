using System.Net.Http.Json;
using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>Requests embeddings from an explicitly supplied llama-compatible local service.</summary>
public sealed class ZeroEmbeddingClient
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    /// <summary>Create a client for a loopback service; invalid or non-loopback URLs raise an argument exception.</summary>
    public ZeroEmbeddingClient(Uri baseAddress, HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(http);
        if (!baseAddress.IsAbsoluteUri || !baseAddress.IsLoopback || baseAddress.Scheme is not ("http" or "https"))
            throw new ArgumentException("Embedding service must use an absolute loopback HTTP URL.", nameof(baseAddress));
        _endpoint = new Uri(baseAddress.ToString().TrimEnd('/') + "/v1/embeddings");
        _http = http;
    }

    /// <summary>Embed 1 to 16 texts, preserving input order. Transport, malformed response, and cancellation failures propagate.</summary>
    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count is < 1 or > 16 || texts.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Provide 1 to 16 nonempty texts.", nameof(texts));
        using var response = await _http.PostAsJsonAsync(_endpoint, new { input = texts }, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var rows = document.RootElement.GetProperty("data").EnumerateArray()
            .Select(x => (Index: x.GetProperty("index").GetInt32(), Vector: x.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray()))
            .OrderBy(x => x.Index).ToArray();
        if (rows.Length != texts.Count || rows.Where((row, i) => row.Index != i).Any())
            throw new InvalidDataException("Embedding service returned missing or duplicate input indices.");
        return rows.Select(x => x.Vector).ToArray();
    }
}
