using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Caissa.Core.Processes;

namespace Caissa.Core.Rating;

/// <summary>A rating failure with an action the caller can show the player.</summary>
public sealed class RatingException : Exception
{
    public RatingException(string message) : base(message) { }
}

/// <summary>One verified result to rate. Score is 1, 0.5 or 0 for the player.</summary>
public sealed record RatingRequest(
    string MatchId,
    string PlayerId,
    string OpponentId,
    double Score,
    string Termination,
    string Pgn);

/// <summary>
/// What the game shows after a rated game. Ratings are on the in-game bot-calibrated
/// Glicko-2 pool; they are never FIDE, Lichess or chess.com ratings.
/// </summary>
public sealed record RatingSnapshot(
    double Rating,
    double RatingDeviation,
    IReadOnlyList<double> Interval95,
    int RatedGames,
    int PeriodsPlayed,
    bool Provisional,
    double? LastInactivityDays,
    int Revision,
    string Scale);

/// <summary>
/// Bridge to <c>python -m rating.cli</c>, the single rating authority.
/// It passes the finished PGN's SHA-256 so the ledger can reject tampered results.
/// </summary>
public sealed class RatingClient
{
    private readonly string _pythonPath;
    private readonly string _databasePath;
    private readonly string _workingDirectory;
    private readonly string _poolId;
    private readonly string? _poolsPath;

    public RatingClient(
        string pythonPath,
        string databasePath,
        string workingDirectory,
        string poolId = "standard-rapid-v1",
        string? poolsPath = null)
    {
        _pythonPath = pythonPath;
        _databasePath = databasePath;
        _workingDirectory = workingDirectory;
        _poolId = poolId;
        _poolsPath = poolsPath;
    }

    /// <summary>Record one finished game and return the player's new snapshot.</summary>
    /// <exception cref="RatingException">Python is missing, the CLI failed, or JSON was unusable.</exception>
    public async Task<RatingSnapshot> RecordAsync(
        RatingRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Pgn))
        {
            throw new RatingException("a rating needs a finished PGN");
        }

        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(request.Pgn))).ToLowerInvariant();

        var json = await RunAsync(new[]
        {
            "record",
            "--player", request.PlayerId,
            "--opponent", request.OpponentId,
            "--score", request.Score.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture),
            "--match-id", request.MatchId,
            "--termination", request.Termination,
            "--pgn-sha256", hash,
            "--pool", _poolId,
        }, cancellationToken).ConfigureAwait(false);

        return ReadSnapshot(json, "snapshot");
    }

    /// <summary>The player's current snapshot, or null when they have no rated game yet.</summary>
    public async Task<RatingSnapshot?> SnapshotAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await RunAsync(new[]
            {
                "snapshot",
                "--player", playerId,
                "--pool", _poolId,
            }, cancellationToken).ConfigureAwait(false);
            return ReadSnapshot(json, "snapshot");
        }
        catch (RatingException)
        {
            return null;
        }
    }

    private async Task<JsonDocument> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_pythonPath))
        {
            throw new RatingException(
                $"rating backend not found at '{_pythonPath}'. Restore the packaged runtime " +
                "or run the workspace setup.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _pythonPath,
            WorkingDirectory = _workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add("-B");
        startInfo.ArgumentList.Add("-m");
        startInfo.ArgumentList.Add("rating.cli");
        startInfo.ArgumentList.Add("--db");
        startInfo.ArgumentList.Add(_databasePath);
        if (_poolsPath is not null)
        {
            startInfo.ArgumentList.Add("--pools");
            startInfo.ArgumentList.Add(_poolsPath);
        }
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var job = ChildProcessJob.Create();
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new RatingException("could not start the rating CLI");
        }

        job.Assign(process);

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Already gone.
            }

            throw new RatingException("the rating CLI took more than 30s");
        }

        var output = await stdout.ConfigureAwait(false);
        var errors = await stderr.ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new RatingException(
                $"rating CLI wrote no JSON (exit {process.ExitCode}). {Truncate(errors)}");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(output);
        }
        catch (JsonException error)
        {
            throw new RatingException($"rating CLI returned invalid JSON: {error.Message}");
        }

        if (document.RootElement.TryGetProperty("ok", out var ok) && !ok.GetBoolean())
        {
            var message = document.RootElement.TryGetProperty("error", out var error)
                ? error.GetString()
                : "unknown rating error";
            document.Dispose();
            throw new RatingException(message ?? "unknown rating error");
        }

        return document;
    }

    private static RatingSnapshot ReadSnapshot(JsonDocument document, string property)
    {
        using (document)
        {
            if (!document.RootElement.TryGetProperty(property, out var snapshot) ||
                snapshot.ValueKind != JsonValueKind.Object)
            {
                throw new RatingException("the rating CLI returned no snapshot");
            }

            var interval = snapshot.TryGetProperty("interval95", out var values)
                ? values.EnumerateArray().Select(value => value.GetDouble()).ToArray()
                : Array.Empty<double>();

            return new RatingSnapshot(
                snapshot.GetProperty("rating").GetDouble(),
                snapshot.GetProperty("rating_deviation").GetDouble(),
                interval,
                snapshot.GetProperty("rated_games").GetInt32(),
                snapshot.TryGetProperty("periods_played", out var periods) ? periods.GetInt32() : 0,
                snapshot.TryGetProperty("provisional", out var provisional) && provisional.GetBoolean(),
                snapshot.TryGetProperty("last_inactivity_days", out var gap) &&
                    gap.ValueKind == JsonValueKind.Number
                    ? gap.GetDouble()
                    : null,
                snapshot.TryGetProperty("revision", out var revision) ? revision.GetInt32() : 0,
                snapshot.TryGetProperty("scale", out var scale)
                    ? scale.GetString() ?? string.Empty
                    : string.Empty);
        }
    }

    private static string Truncate(string text) =>
        text.Length <= 300 ? text : text[..300] + "…";
}
