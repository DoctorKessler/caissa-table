using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Caissa.Core.Processes;

namespace Caissa.Core.Engines;

/// <summary>A UCI failure with the engine's own diagnostic tail attached.</summary>
public sealed class UciException : Exception
{
    public UciException(string message) : base(message) { }
}

/// <summary>Whether a reported score is exact or only a bound.</summary>
public enum UciScoreBound
{
    None,
    Lower,
    Upper,
}

/// <summary>
/// One bounded UCI search result. The score is from the side-to-move's point of
/// view, exactly as UCI reports it; callers that show a player-perspective value
/// must negate it when the opponent is to move.
/// </summary>
public sealed record UciAnalysis(
    string BestMove,
    int Depth,
    long Nodes,
    int? ScoreCentipawns,
    int? MateIn,
    IReadOnlyList<string> PrincipalVariation,
    string? EngineName,
    UciScoreBound ScoreBound = UciScoreBound.None);

/// <summary>
/// Runs one UCI engine (Caissa, Stockfish, ...) as a separate operating-system
/// process and speaks the standard UCI protocol to it. No engine code is linked
/// into the game, which is what keeps a GPLv3 Stockfish a distinct executable.
/// </summary>
/// <remarks>
/// The protocol is line based. <see cref="BestMoveAsync"/> sends the base position
/// plus the full move list; it never pairs the current FEN with that list, because
/// UCI would replay the moves twice. Calls are serialised by a semaphore.
/// </remarks>
public sealed class UciEngine : IAsyncDisposable
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MoveTimeout = TimeSpan.FromSeconds(45);

    private readonly string _path;
    private readonly string _workingDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<string> _stderrTail = new();
    private readonly ChildProcessJob _childJob = ChildProcessJob.Create();
    private Process? _process;
    private Channel<string>? _lines;
    private bool _disposed;

    /// <param name="path">Absolute path to the engine executable.</param>
    /// <param name="workingDirectory">Directory for relative engine assets.</param>
    /// <param name="id">Stable id used in logs and error messages.</param>
    public UciEngine(string path, string workingDirectory, string? id = null)
    {
        _path = path;
        _workingDirectory = workingDirectory;
        Id = id ?? Path.GetFileNameWithoutExtension(path);
    }

    public string Id { get; }

    /// <summary>Test seam: the current engine child.</summary>
    internal Process? ChildProcess => _process;

    /// <summary>Test seam: job that owns the engine child.</summary>
    internal ChildProcessJob LifetimeJob => _childJob;

    /// <summary>The UCI engine name reported by the <c>id name</c> line, once started.</summary>
    public string? EngineName { get; private set; }

    /// <summary>
    /// Start the process and complete the UCI handshake. Idempotent: a second call
    /// on a running engine returns immediately.
    /// </summary>
    /// <param name="options">UCI options to set after <c>uciok</c>.</param>
    /// <exception cref="FileNotFoundException">The executable does not exist.</exception>
    /// <exception cref="UciException">The engine did not answer <c>uciok</c>/<c>readyok</c>.</exception>
    public async Task StartAsync(
        IReadOnlyDictionary<string, string>? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_process is { HasExited: false } && _lines is not null)
            {
                return;
            }

            if (!File.Exists(_path))
            {
                throw new FileNotFoundException(
                    $"UCI engine not found at '{_path}'. Set CAISSA_ENGINE_PATH or place the engine under engines/.",
                    _path);
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = _path,
                WorkingDirectory = _workingDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (!_process.Start())
            {
                throw new UciException($"could not start {_path}");
            }

            _childJob.Assign(_process);

            _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = true,
            });
            _ = Task.Run(() => PumpAsync(_process.StandardOutput, _lines.Writer), CancellationToken.None);
            _ = Task.Run(() => DrainErrorsAsync(_process.StandardError), CancellationToken.None);

            await SendAsync("uci", cancellationToken).ConfigureAwait(false);
            var header = await ReadUntilAsync(
                line => line.Trim() == "uciok",
                StartupTimeout,
                cancellationToken).ConfigureAwait(false);

            EngineName = header
                .FirstOrDefault(line => line.StartsWith("id name ", StringComparison.Ordinal))?
                .Substring("id name ".Length)
                .Trim();

            if (options is not null)
            {
                foreach (var (name, value) in options)
                {
                    await SendAsync($"setoption name {name} value {value}", cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await SendAsync("isready", cancellationToken).ConfigureAwait(false);
            await ReadUntilAsync(line => line.Trim() == "readyok", StartupTimeout, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Tell the engine a new game starts and wait until it is ready.</summary>
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendAsync("ucinewgame", cancellationToken).ConfigureAwait(false);
            await SendAsync("isready", cancellationToken).ConfigureAwait(false);
            await ReadUntilAsync(line => line.Trim() == "readyok", StartupTimeout, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Ask for one move under a fixed node budget. Returns the UCI string, e.g.
    /// <c>e2e4</c>. The caller must still validate it with the referee.
    /// </summary>
    /// <param name="initialFen">Base position, normally <c>startpos</c>.</param>
    /// <param name="moves">Full UCI history played from <paramref name="initialFen"/>.</param>
    /// <param name="nodes">Fixed node budget; never a clock.</param>
    /// <exception cref="UciException">No <c>bestmove</c>, or the engine exited.</exception>
    public async Task<string> BestMoveAsync(
        string initialFen,
        IReadOnlyList<string> moves,
        int nodes,
        CancellationToken cancellationToken = default)
    {
        if (nodes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nodes), nodes, "nodes must be positive");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_process is null || _lines is null || _process.HasExited)
            {
                throw new UciException($"{Id} is not running; call StartAsync first");
            }

            var basePosition = initialFen == Chess.GameSession.StartFen
                ? "startpos"
                : $"fen {initialFen}";
            var position = $"position {basePosition}";
            if (moves.Count > 0)
            {
                position += " moves " + string.Join(' ', moves);
            }

            await SendAsync(position, cancellationToken).ConfigureAwait(false);
            await SendAsync($"go nodes {nodes}", cancellationToken).ConfigureAwait(false);
            var lines = await ReadUntilAsync(
                line => line.StartsWith("bestmove", StringComparison.Ordinal),
                MoveTimeout,
                cancellationToken).ConfigureAwait(false);

            var best = lines
                .LastOrDefault(line => line.StartsWith("bestmove", StringComparison.Ordinal))?
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .ElementAtOrDefault(1);

            if (string.IsNullOrWhiteSpace(best) || best == "(none)")
            {
                throw new UciException($"{Id} returned no usable bestmove: {Diagnostics()}");
            }

            return best;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Run one fixed-node search and return its UCI assessment. This is the same
    /// independent-process bridge as <see cref="BestMoveAsync"/>; it never changes
    /// the game, and its score is reported from the side-to-move's perspective.
    /// </summary>
    /// <param name="initialFen">Base position, normally <c>startpos</c>.</param>
    /// <param name="moves">Full UCI history played from <paramref name="initialFen"/>.</param>
    /// <param name="nodes">Fixed node budget; never a clock.</param>
    /// <exception cref="UciException">The engine exited or did not answer.</exception>
    public async Task<UciAnalysis> AnalyzeAsync(
        string initialFen,
        IReadOnlyList<string> moves,
        int nodes,
        CancellationToken cancellationToken = default)
    {
        if (nodes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nodes), nodes, "nodes must be positive");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_process is null || _lines is null || _process.HasExited)
            {
                throw new UciException($"{Id} is not running; call StartAsync first");
            }

            var basePosition = initialFen == Chess.GameSession.StartFen
                ? "startpos"
                : $"fen {initialFen}";
            var position = $"position {basePosition}";
            if (moves.Count > 0)
            {
                position += " moves " + string.Join(' ', moves);
            }

            await SendAsync(position, cancellationToken).ConfigureAwait(false);
            await SendAsync($"go nodes {nodes}", cancellationToken).ConfigureAwait(false);
            var lines = await ReadUntilAsync(
                line => line.StartsWith("bestmove", StringComparison.Ordinal),
                MoveTimeout,
                cancellationToken).ConfigureAwait(false);

            return ParseAnalysis(lines, EngineName);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Parse the output of one bounded search. This is public so the UCI parser can
    /// be tested without launching an engine; it tolerates missing score or PV fields.
    /// </summary>
    public static UciAnalysis ParseAnalysis(
        IReadOnlyList<string> lines,
        string? engineName = null)
    {
        var bestMove = string.Empty;
        var depth = 0;
        long nodes = 0;
        int? scoreCentipawns = null;
        int? mateIn = null;
        var scoreBound = UciScoreBound.None;
        IReadOnlyList<string> principalVariation = Array.Empty<string>();

        foreach (var line in lines)
        {
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            if (tokens[0] == "bestmove")
            {
                bestMove = tokens.ElementAtOrDefault(1) is { } value && value != "(none)"
                    ? value
                    : string.Empty;
                continue;
            }

            if (tokens[0] != "info")
            {
                continue;
            }

            for (var index = 1; index < tokens.Length; index++)
            {
                switch (tokens[index])
                {
                    case "depth":
                        if (index + 1 < tokens.Length &&
                            int.TryParse(tokens[index + 1], NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out var parsedDepth))
                        {
                            depth = parsedDepth;
                            index++;
                        }
                        break;
                    case "nodes":
                        if (index + 1 < tokens.Length &&
                            long.TryParse(tokens[index + 1], NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out var parsedNodes))
                        {
                            nodes = parsedNodes;
                            index++;
                        }
                        break;
                    case "score":
                        if (index + 2 < tokens.Length)
                        {
                            var kind = tokens[index + 1];
                            if (int.TryParse(tokens[index + 2], NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out var score))
                            {
                                if (kind == "cp")
                                {
                                    scoreCentipawns = score;
                                    mateIn = null;
                                }
                                else if (kind == "mate")
                                {
                                    mateIn = score;
                                    scoreCentipawns = null;
                                }

                                scoreBound = tokens.ElementAtOrDefault(index + 3) switch
                                {
                                    "lowerbound" => UciScoreBound.Lower,
                                    "upperbound" => UciScoreBound.Upper,
                                    _ => UciScoreBound.None,
                                };
                            }

                            index += 2;
                        }
                        break;
                    case "pv":
                        principalVariation = tokens[(index + 1)..];
                        index = tokens.Length;
                        break;
                }
            }
        }

        return new UciAnalysis(
            bestMove,
            depth,
            nodes,
            scoreCentipawns,
            mateIn,
            principalVariation,
            engineName,
            scoreBound);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var process = _process;
        if (process is not null && !process.HasExited)
        {
            try
            {
                process.StandardInput.WriteLine("quit");
                process.StandardInput.Flush();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Best effort: the process is already gone.
                }
            }
        }

        process?.Dispose();
        _process = null;
        _childJob.Dispose();
        _gate.Dispose();
    }

    private async Task SendAsync(string text, CancellationToken cancellationToken)
    {
        if (_process is null)
        {
            throw new UciException($"{Id} has no process");
        }

        try
        {
            await _process.StandardInput.WriteLineAsync(text.AsMemory(), cancellationToken)
                .ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            throw new UciException($"{Id} stdin closed: {error.Message}");
        }
    }

    private async Task<List<string>> ReadUntilAsync(
        Func<string, bool> done,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (_lines is null)
        {
            throw new UciException($"{Id} is not running");
        }

        var seen = new List<string>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        while (true)
        {
            string line;
            try
            {
                line = await _lines.Reader.ReadAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new UciException(
                    $"{Id} was silent for {timeout.TotalSeconds:0.#}s waiting for a UCI reply. {Diagnostics()}");
            }
            catch (ChannelClosedException)
            {
                throw new UciException($"{Id} exited. {Diagnostics()}");
            }

            seen.Add(line);
            if (done(line))
            {
                return seen;
            }
        }
    }

    private static async Task PumpAsync(StreamReader reader, ChannelWriter<string> writer)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                writer.TryWrite(line);
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task DrainErrorsAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (_stderrTail)
                {
                    _stderrTail.Enqueue(line);
                    while (_stderrTail.Count > 20)
                    {
                        _stderrTail.Dequeue();
                    }
                }
            }
        }
        catch
        {
            // Diagnostics only.
        }
    }

    private string Diagnostics()
    {
        lock (_stderrTail)
        {
            return _stderrTail.Count == 0
                ? "engine stderr is empty"
                : "engine stderr: " + string.Join(" | ", _stderrTail);
        }
    }
}
