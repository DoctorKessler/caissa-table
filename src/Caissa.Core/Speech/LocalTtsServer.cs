using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Caissa.Core.Processes;

namespace Caissa.Core.Speech;

/// <summary>Files and loopback endpoint used to supervise the packaged Chatterbox service.</summary>
public sealed record LocalTtsServerOptions
{
    /// <summary>Absolute loopback URL used by the game, normally <c>http://127.0.0.1:8765</c>.</summary>
    public required string BaseUrl { get; init; }

    /// <summary>Absolute path to the bundled CPython executable.</summary>
    public required string PythonPath { get; init; }

    /// <summary>Absolute path to <c>services/tts/app.py</c>.</summary>
    public required string ServiceScript { get; init; }

    /// <summary>Directory containing the selected voice reference WAV.</summary>
    public required string VoiceDirectory { get; init; }

    /// <summary>Offline Hugging Face cache containing the pinned model snapshot.</summary>
    public required string ModelCache { get; init; }

    /// <summary>Absolute snapshot directory used by Chatterbox's local-only model loader.</summary>
    public required string ModelDirectory { get; init; }

    /// <summary>Writable per-user output directory (unused when SaveOutput is false).</summary>
    public required string OutputDirectory { get; init; }

    /// <summary>Maximum time to load model weights and report ready.</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromMinutes(7);

    /// <summary>Start a child even if a healthy service already answers this URL.</summary>
    public bool ForceStart { get; init; }

    /// <summary>Optional append-only child log path; defaults to the system temp directory.</summary>
    public string? LogPath { get; init; }

    /// <summary>PyTorch device selected by the service; shipping defaults to CUDA.</summary>
    public string Device { get; init; } = "cuda";

    /// <summary>Persist generated WAV files for diagnostics. The game normally consumes response bytes only.</summary>
    public bool SaveOutput { get; init; }
}

/// <summary>The selected service and whether this game process started it.</summary>
public sealed record LocalTtsStart(bool Owned, int? ProcessId, string BaseUrl, string? LogPath);

/// <summary>Raised when the bundled Chatterbox process cannot become ready.</summary>
public sealed class LocalTtsServerException(string message) : Exception(message);

/// <summary>
/// Starts or reuses a loopback Chatterbox service, waits for model readiness,
/// and stops only the Python process tree it owns. Startup errors include the
/// service log tail so a missing CUDA device or model file is diagnosable.
/// </summary>
public sealed class LocalTtsServer : IDisposable
{
    private readonly LocalTtsServerOptions _options;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _logLock = new();
    private readonly ChildProcessJob _childJob = ChildProcessJob.Create();
    private Process? _process;
    private StreamWriter? _log;
    private int? _processId;
    private string? _lastHealthError;
    private bool _stopUnconfirmed;
    private bool _disposed;

    public LocalTtsServer(LocalTtsServerOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
        {
            throw new ArgumentException("BaseUrl must be an absolute loopback http URL.", nameof(options));
        }

        RequireFile(options.PythonPath, "Bundled CPython was not found.");
        RequireFile(options.ServiceScript, "The Chatterbox service script was not found.");
        if (!Directory.Exists(options.VoiceDirectory))
        {
            throw new DirectoryNotFoundException($"Chatterbox voice directory was not found: {options.VoiceDirectory}");
        }
        if (!Directory.Exists(options.ModelCache))
        {
            throw new DirectoryNotFoundException($"Offline Chatterbox model cache was not found: {options.ModelCache}");
        }
        if (!Directory.Exists(options.ModelDirectory))
        {
            throw new DirectoryNotFoundException($"Pinned Chatterbox model snapshot was not found: {options.ModelDirectory}");
        }
    }

    /// <summary>PID of the owned Python child, or null when the service was reused externally.</summary>
    public int? ProcessId => _processId;

    /// <summary>True only when this instance started the service process.</summary>
    public bool OwnsProcess => _process is not null;

    /// <summary>Path to the append-only service log while an owned child runs.</summary>
    public string? LogPath => _log is null ? null : _options.LogPath ?? DefaultLogPath();

    /// <summary>True when the configured service reports that its model is ready.</summary>
    public Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default) =>
        ProbeHealthAsync(cancellationToken);

    /// <summary>
    /// Reuse a healthy service, or start the bundled one and wait for model load.
    /// Throws <see cref="LocalTtsServerException"/> on startup failure.
    /// </summary>
    public async Task<LocalTtsStart> EnsureStartedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopUnconfirmed)
            {
                throw new LocalTtsServerException(
                    "A previous owned Chatterbox process did not confirm exit; refusing to reuse or restart the port.");
            }

            if (_process is { HasExited: false } && await ProbeHealthAsync(cancellationToken).ConfigureAwait(false))
            {
                return Result();
            }

            if (_process is not null && !StopCore())
            {
                throw new LocalTtsServerException(
                    "A previous owned Chatterbox process did not confirm exit; refusing to reuse or restart the port.");
            }

            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_options.ForceStart && await ProbeHealthAsync(cancellationToken).ConfigureAwait(false))
            {
                _processId = null;
                return Result();
            }

            try
            {
                _lastHealthError = null;
                _process = StartProcess();
                _processId = _process.Id;
                if (await WaitUntilHealthyAsync(_process, cancellationToken).ConfigureAwait(false))
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    return Result();
                }

                var tail = ReadLogTail();
                var reason = string.IsNullOrWhiteSpace(_lastHealthError)
                    ? $"did not become ready within {_options.StartupTimeout.TotalSeconds:0}s"
                    : $"reported a model load error: {_lastHealthError}";
                throw new LocalTtsServerException(
                    $"Bundled Chatterbox {reason}." +
                    (tail.Length == 0 ? string.Empty : $" Service log: {tail}"));
            }
            catch
            {
                StopCore();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Stop the owned service and wait up to ten seconds for its process tree to exit.</summary>
    public async Task<bool> StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return StopCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopCore();
        _childJob.Dispose();
        _http.Dispose();
        // Keep _gate alive so in-flight EnsureStartedAsync can unwind cleanly.
    }

    private static void RequireFile(string path, string message)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(message, path);
        }
    }

    private Process StartProcess()
    {
        var uri = new Uri(_options.BaseUrl);
        var serviceDirectory = Path.GetDirectoryName(_options.ServiceScript) ?? AppContext.BaseDirectory;
        var info = new ProcessStartInfo
        {
            FileName = _options.PythonPath,
            WorkingDirectory = serviceDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(_options.ServiceScript);
        info.Environment.Remove("PYTHONHOME");
        info.Environment.Remove("PYTHONPATH");
        info.Environment.Remove("VIRTUAL_ENV");
        info.Environment.Remove("TTS_MOCK");
        info.Environment["TTS_HOST"] = "127.0.0.1";
        info.Environment["TTS_PORT"] = uri.Port.ToString();
        info.Environment["TTS_DEVICE"] = _options.Device;
        info.Environment["TTS_VOICE_DIR"] = _options.VoiceDirectory;
        info.Environment["TTS_OUTPUT_DIR"] = _options.OutputDirectory;
        info.Environment["TTS_SAVE_OUTPUT"] = _options.SaveOutput ? "1" : "0";
        info.Environment["HF_HOME"] = _options.ModelCache;
        info.Environment["HF_HUB_CACHE"] = Path.Combine(_options.ModelCache, "hub");
        info.Environment["TTS_MODEL_DIR"] = _options.ModelDirectory;
        info.Environment["HF_HUB_OFFLINE"] = "1";
        info.Environment["TRANSFORMERS_OFFLINE"] = "1";
        info.Environment["HF_HUB_DISABLE_TELEMETRY"] = "1";
        info.Environment["PYTHONDONTWRITEBYTECODE"] = "1";

        var logPath = _options.LogPath ?? DefaultLogPath();
        var logDirectory = Path.GetDirectoryName(logPath);
        if (!string.IsNullOrEmpty(logDirectory))
        {
            Directory.CreateDirectory(logDirectory);
        }
        _log = new StreamWriter(new FileStream(
            logPath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite))
        {
            AutoFlush = true,
        };
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, args) => AppendLog(args.Data);
        process.ErrorDataReceived += (_, args) => AppendLog(args.Data);
        if (!process.Start())
        {
            throw new LocalTtsServerException($"Could not start bundled CPython: {_options.PythonPath}");
        }

        if (!_childJob.Assign(process))
        {
            AppendLog("[supervisor] warning: Python child was not bound to the kill-on-close job");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        AppendLog($"[supervisor] started pid={process.Id} url={_options.BaseUrl}");
        return process;
    }

    private async Task<bool> WaitUntilHealthyAsync(Process process, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + _options.StartupTimeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                AppendLog($"[supervisor] process exited with code {process.ExitCode}");
                return false;
            }

            var health = await ReadHealthAsync(cancellationToken).ConfigureAwait(false);
            if (health.Ready)
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(health.Error))
            {
                _lastHealthError = health.Error;
                AppendLog($"[supervisor] service reported model load error: {health.Error}");
                return false;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        AppendLog("[supervisor] startup timed out");
        return false;
    }

    private async Task<bool> ProbeHealthAsync(CancellationToken cancellationToken)
    {
        var health = await ReadHealthAsync(cancellationToken).ConfigureAwait(false);
        _lastHealthError = health.Error;
        return health.Ready;
    }

    private async Task<(bool Ready, string? Error)> ReadHealthAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(
                $"{_options.BaseUrl.TrimEnd('/')}/health", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (false, null);
            }

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            var root = json.RootElement;
            var ready = root.TryGetProperty("ready", out var readyProperty) &&
                readyProperty.ValueKind == JsonValueKind.True;
            var error = root.TryGetProperty("error", out var errorProperty) &&
                errorProperty.ValueKind == JsonValueKind.String
                ? errorProperty.GetString()
                : null;
            return (ready, error);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (false, null);
        }
    }

    private bool StopCore()
    {
        if (_stopUnconfirmed)
        {
            return false;
        }

        var stopped = true;
        var process = _process;
        _process = null;
        if (process is not null)
        {
            var pid = process.Id;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                stopped = process.WaitForExit(10_000);
                if (!stopped)
                {
                    AppendLog($"[supervisor] process {pid} did not exit after kill");
                }
            }
            catch (Exception error)
            {
                stopped = false;
                AppendLog($"[supervisor] stop warning: {error.Message}");
            }
            finally
            {
                process.Dispose();
            }

            if (!stopped)
            {
                _stopUnconfirmed = true;
            }
            else
            {
                AppendLog($"[supervisor] child_stopped=true pid={pid}");
            }
        }

        lock (_logLock)
        {
            _log?.Dispose();
            _log = null;
        }
        _processId = null;
        return stopped;
    }

    private void AppendLog(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        lock (_logLock)
        {
            _log?.WriteLine(line);
        }
    }

    private string ReadLogTail()
    {
        var path = _options.LogPath ?? DefaultLogPath();
        try
        {
            return File.Exists(path)
                ? string.Join(" | ", File.ReadLines(path).TakeLast(12))
                : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private LocalTtsStart Result() => new(
        OwnsProcess,
        _processId,
        _options.BaseUrl.TrimEnd('/'),
        LogPath);

    private static string DefaultLogPath() =>
        Path.Combine(Path.GetTempPath(), "caissa-chatterbox.log");
}
