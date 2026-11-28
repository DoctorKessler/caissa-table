using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Caissa.Core.Processes;

namespace Caissa.Core.Dialogue;

/// <summary>Options for the optional loopback llama.cpp process owned by the game.</summary>
public sealed record LocalLlmServerOptions
{
    /// <summary>Loopback URL the game will call, typically <c>http://127.0.0.1:8080</c>.</summary>
    public required string BaseUrl { get; init; }

    /// <summary>Absolute path to the bundled GGUF.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Absolute path to the CUDA llama-server, if bundled.</summary>
    public string? GpuServerPath { get; init; }

    /// <summary>Absolute path to the CPU llama-server, if bundled.</summary>
    public string? CpuServerPath { get; init; }

    /// <summary>Context window passed to llama.cpp. 8192 covers a long game's observation without truncation.</summary>
    public int ContextSize { get; init; } = 8192;

    /// <summary>Maximum time to load the model and answer <c>/health</c>.</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Start a bundled child even when another loopback server is healthy. Used by
    /// the staged-export smoke test so it cannot accidentally reuse a dev server.
    /// </summary>
    public bool ForceStart { get; init; }

    /// <summary>Optional append-only child log path; defaults under the system temp directory.</summary>
    public string? LogPath { get; init; }

    /// <summary>Optional backend override: <c>auto</c>, <c>gpu</c>, or <c>cpu</c>.</summary>
    public string Backend { get; init; } = "auto";

    /// <summary>Run the CPU server in pooled embedding mode instead of dialogue mode.</summary>
    public bool EmbeddingsOnly { get; init; }
}

/// <summary>The selected runtime and whether this game instance started it.</summary>
public sealed record LocalLlmStart(
    string Backend,
    bool Owned,
    int? ProcessId,
    string BaseUrl,
    string? LogPath);

/// <summary>Raised when the bundled llama.cpp process cannot become healthy.</summary>
public sealed class LocalLlmServerException : Exception
{
    public LocalLlmServerException(string message) : base(message) { }
}

/// <summary>A process owned by the supervisor, abstracted for restart tests.</summary>
internal interface ILocalLlmProcess : IDisposable
{
    int Id { get; }
    bool HasExited { get; }
    int ExitCode { get; }
    void Kill();
    bool WaitForExit(int milliseconds);
}

/// <summary>Starts one llama.cpp backend; replaced by a fake in restart tests.</summary>
internal delegate ILocalLlmProcess LocalLlmProcessStarter(
    string server,
    string backend,
    LocalLlmServerOptions options,
    Action<string?> appendLog);

/// <summary>
/// Owns the optional bundled llama.cpp server for one game process. It reuses an
/// already-running loopback service, probes the CUDA runtime for a device,
/// falls back to the CPU runtime, waits for <c>/health</c>, and terminates only
/// the process tree it started when the game exits.
/// </summary>
/// <remarks>
/// External servers are never killed. The process is loopback-only and receives
/// the bundled GGUF path; it has no web UI, agent/tools switches, or network
/// access requirement. Failure is reported to the caller so the game can use its
/// authored dialogue fallback.
/// </remarks>
public sealed class LocalLlmServer : IDisposable
{
    private static readonly Regex DeviceLine = new(
        @"^\s*\S+:\s+\S",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly LocalLlmServerOptions _options;
    private readonly Func<CancellationToken, Task<bool>> _healthProbe;
    private readonly LocalLlmProcessStarter _processStarter;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _logLock = new();
    private readonly ChildProcessJob _childJob = ChildProcessJob.Create();
    private ILocalLlmProcess? _process;
    private StreamWriter? _log;
    private int? _processId;
    private string? _backend;
    private bool _stopUnconfirmed;
    private bool _disposed;

    public LocalLlmServer(LocalLlmServerOptions options)
        : this(options, null, null)
    {
    }

    /// <summary>
    /// Test seam: inject health and process creation without touching the real
    /// HTTP endpoint or spawning a server. Production uses the public constructor.
    /// </summary>
    internal LocalLlmServer(
        LocalLlmServerOptions options,
        Func<CancellationToken, Task<bool>>? healthProbe,
        LocalLlmProcessStarter? processStarter)
    {
        _options = options;
        _healthProbe = healthProbe ?? ProbeHealthAsync;
        _processStarter = processStarter ?? StartProcess;
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp ||
            !uri.IsLoopback)
        {
            throw new ArgumentException("BaseUrl must be an absolute loopback http URL.", nameof(options));
        }

        if (!File.Exists(options.ModelPath))
        {
            throw new FileNotFoundException("The bundled GGUF was not found.", options.ModelPath);
        }
    }

    /// <summary>Last backend selected by <see cref="EnsureStartedAsync"/>.</summary>
    public string? Backend => _backend;

    /// <summary>PID of the owned child, or null when reused externally.</summary>
    public int? ProcessId => _processId;

    /// <summary>True only when this instance started the llama.cpp process.</summary>
    public bool OwnsProcess => _process is not null;

    /// <summary>Path to the append-only child log, when a child was started.</summary>
    public string? LogPath => _log is null ? null : _options.LogPath ?? DefaultLogPath();

    /// <summary>True when the configured server answers its health endpoint.</summary>
    public Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default) =>
        _healthProbe(cancellationToken);

    private Task<bool> ProbeHealthAsync(CancellationToken cancellationToken) =>
        LlamaHealth.IsHealthyAsync(_http, _options.BaseUrl, cancellationToken);

    /// <summary>
    /// Reuse an already-running server, or start the bundled CUDA/CPU runtime.
    /// Throws <see cref="LocalLlmServerException"/> with a log tail if startup fails.
    /// </summary>
    public async Task<LocalLlmStart> EnsureStartedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopUnconfirmed)
            {
                throw new LocalLlmServerException(
                    "A previous owned llama.cpp child did not confirm exit; refusing to reuse or restart a server.");
            }

            if (_process is { HasExited: false })
            {
                try
                {
                    if (await IsHealthyAsync(cancellationToken).ConfigureAwait(false))
                    {
                        return Result();
                    }
                }
                catch (OperationCanceledException)
                {
                    StopCore();
                    throw;
                }
            }

            // A crashed process is still an owned child. Dispose and wait for it
            // before an external server can be reused or a replacement started.
            if (_process is not null && !StopCore())
            {
                throw new LocalLlmServerException(
                    "A previous owned llama.cpp child did not confirm exit; refusing to reuse or restart a server.");
            }

            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_options.ForceStart && await IsHealthyAsync(cancellationToken).ConfigureAwait(false))
            {
                _backend = "external";
                _processId = null;
                return Result();
            }

            var failures = new List<string>();
            foreach (var backend in CandidateBackends())
            {
                var keep = false;
                var stopped = true;
                try
                {
                    var server = ServerFor(backend);
                    var process = _processStarter(server, backend, _options, AppendLog);
                    _process = process;
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    _backend = backend;
                    _processId = process.Id;
                    if (await WaitUntilHealthyAsync(process, cancellationToken).ConfigureAwait(false))
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);
                        keep = true;
                        return Result();
                    }

                    failures.Add($"{backend}: health check did not become ready");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception error)
                {
                    failures.Add($"{backend}: {error.Message}");
                }
                finally
                {
                    if (!keep)
                    {
                        stopped = StopCore();
                    }
                }

                if (!keep && !stopped)
                {
                    throw new LocalLlmServerException(
                        $"The {backend} llama.cpp child did not confirm exit; refusing to start another backend.");
                }
            }

            var detail = failures.Count == 0 ? "no CUDA or CPU runtime is bundled" : string.Join("; ", failures);
            throw new LocalLlmServerException(
                $"Bundled llama.cpp could not start ({detail}). " +
                "The game will use authored dialogue lines; check the child log.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Stop only the process this instance started and wait for it to exit. An
    /// external server is left untouched. Safe to call more than once.
    /// </summary>
    /// <returns>True when no owned process remains after the bounded stop attempt.</returns>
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
        // Do not dispose _gate here: an in-flight EnsureStartedAsync may still
        // be unwinding and needs to release it as the game tears down.
    }

    private IEnumerable<string> CandidateBackends()
    {
        var requested = (_options.Backend ?? "auto").Trim().ToLowerInvariant();
        if (requested == "cpu")
        {
            yield return "cpu";
            yield break;
        }

        if (requested == "gpu")
        {
            yield return "gpu";
            yield break;
        }

        if (GpuRuntimeAvailable())
        {
            yield return "gpu";
            if (!string.IsNullOrWhiteSpace(_options.CpuServerPath) && File.Exists(_options.CpuServerPath))
            {
                yield return "cpu";
            }
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(_options.CpuServerPath) && File.Exists(_options.CpuServerPath))
        {
            yield return "cpu";
        }
    }

    private bool GpuRuntimeAvailable()
    {
        if (string.IsNullOrWhiteSpace(_options.GpuServerPath) || !File.Exists(_options.GpuServerPath))
        {
            return false;
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = _options.GpuServerPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(_options.GpuServerPath) ?? AppContext.BaseDirectory,
            };
            info.ArgumentList.Add("--list-devices");
            using var probe = Process.Start(info);
            if (probe is null)
            {
                return false;
            }

            if (!probe.WaitForExit(15_000))
            {
                probe.Kill(entireProcessTree: true);
                return false;
            }

            var output = probe.StandardOutput.ReadToEnd() + probe.StandardError.ReadToEnd();
            return probe.ExitCode == 0 && output
                .Split('\n', StringSplitOptions.TrimEntries)
                .Any(line => DeviceLine.IsMatch(line) &&
                    !line.StartsWith("ggml_", StringComparison.OrdinalIgnoreCase) &&
                    !line.StartsWith("Available devices:", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private string ServerFor(string backend)
    {
        var path = backend == "cpu" ? _options.CpuServerPath : _options.GpuServerPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException($"The {backend} llama-server.exe was not found.", path ?? backend);
        }

        return path;
    }

    private ILocalLlmProcess StartProcess(
        string server,
        string backend,
        LocalLlmServerOptions options,
        Action<string?> appendLog)
    {
        var uri = new Uri(options.BaseUrl);
        var info = new ProcessStartInfo
        {
            FileName = server,
            WorkingDirectory = Path.GetDirectoryName(server) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
        {
            "-m", options.ModelPath,
            "-c", options.ContextSize.ToString(),
            "-ngl", backend == "gpu" ? "99" : "0",
            "--host", "127.0.0.1",
            "--port", uri.Port.ToString(),
            "--jinja",
            "--parallel", "1",
            "--no-webui",
            "--no-agent",
        })
        {
            info.ArgumentList.Add(argument);
        }
        if (options.EmbeddingsOnly)
        {
            foreach (var argument in new[] { "--embedding", "--pooling", "mean", "-t", "4" })
                info.ArgumentList.Add(argument);
        }

        var logPath = options.LogPath ?? DefaultLogPath();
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
        process.OutputDataReceived += (_, args) => appendLog(args.Data);
        process.ErrorDataReceived += (_, args) => appendLog(args.Data);
        if (!process.Start())
        {
            throw new LocalLlmServerException($"Could not start {server}.");
        }

        if (!_childJob.Assign(process))
        {
            AppendLog("[supervisor] warning: child was not bound to the kill-on-close job");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new ProcessLlmProcess(process);
    }

    private async Task<bool> WaitUntilHealthyAsync(ILocalLlmProcess process, CancellationToken cancellationToken)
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

            if (await IsHealthyAsync(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        AppendLog("[supervisor] startup timed out");
        return false;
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
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }

                if (!process.WaitForExit(5_000))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception retryError)
                    {
                        AppendLog($"[supervisor] second kill warning: {retryError.Message}");
                    }

                    stopped = process.WaitForExit(5_000);
                    if (!stopped)
                    {
                        AppendLog($"[supervisor] process {process.Id} did not exit after kill");
                    }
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
        }

        lock (_logLock)
        {
            _log?.Dispose();
            _log = null;
        }

        _processId = null;
        return stopped;
    }

    private LocalLlmStart Result() => new(
        _backend ?? "external",
        OwnsProcess,
        _processId,
        _options.BaseUrl.TrimEnd('/'),
        LogPath);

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

    private static string DefaultLogPath() =>
        Path.Combine(Path.GetTempPath(), "caissa-llama-server.log");
}

/// <summary>Thin production wrapper so the supervisor can be tested with a fake process.</summary>
internal sealed class ProcessLlmProcess : ILocalLlmProcess
{
    private readonly Process _process;

    public ProcessLlmProcess(Process process) => _process = process;

    public int Id => _process.Id;
    public bool HasExited => _process.HasExited;
    public int ExitCode => _process.ExitCode;
    public void Kill() => _process.Kill(entireProcessTree: true);
    public bool WaitForExit(int milliseconds) => _process.WaitForExit(milliseconds);
    public void Dispose() => _process.Dispose();
}
