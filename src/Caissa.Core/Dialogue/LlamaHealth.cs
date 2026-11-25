using System.Text.Json;

namespace Caissa.Core.Dialogue;

/// <summary>
/// Probes the llama.cpp <c>/health</c> endpoint using the server's JSON status
/// contract. Shared by the process supervisor and the dialogue readiness check.
/// </summary>
/// <param name="http">Caller-owned HTTP client; this method does not dispose it.</param>
/// <param name="baseUrl">Absolute loopback base URL, with or without a trailing slash.</param>
/// <param name="cancellationToken">Caller cancellation; cancellation is rethrown.</param>
/// <returns>
/// True only for HTTP success with a JSON <c>status</c> of <c>ok</c> or
/// <c>no slot available</c>. Transport errors, timeouts and malformed or
/// unrelated responses return false.
/// </returns>
/// <exception cref="OperationCanceledException">
/// The caller canceled <paramref name="cancellationToken"/>.
/// </exception>
internal static class LlamaHealth
{
    internal static async Task<bool> IsHealthyAsync(
        HttpClient http,
        string baseUrl,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.GetAsync(
                $"{baseUrl.TrimEnd('/')}/health",
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("status", out var status) ||
                status.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            return status.GetString() is "ok" or "no slot available";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient.Timeout uses cancellation internally; report it as unhealthy.
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}