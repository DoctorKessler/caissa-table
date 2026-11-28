using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Caissa.Core.Dialogue;
using Caissa.Core.Zero;

namespace CaissaGame.Runtime;

/// <summary>Owns the local embedding process and rebuildable conversation cache for one game instance.</summary>
internal sealed class SemanticMemoryRuntime : IDisposable
{
    private const string ModelId = "all-minilm-l6-v2-f16-797b70c4edf85907";
    private readonly string _archive;
    private readonly LocalLlmServer _server;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly ZeroEmbeddingClient _client;
    private readonly ZeroSemanticMemoryIndex _index;
    private readonly ZeroSemanticMemoryIndex _chessIndex;
    private readonly IReadOnlyDictionary<string, ZeroChessKnowledgePassage> _chessPassages;
    private readonly ZeroConversationTurn[] _chessTurns;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Action<string> _warn;
    private readonly Task _startup;
    private IReadOnlyList<ZeroConversationTurn> _turns = Array.Empty<ZeroConversationTurn>();
    private volatile bool _ready;
    private volatile bool _chessReady;

    /// <summary>Start an owned loopback CPU server and index the archive in the background; constructor errors propagate.</summary>
    public SemanticMemoryRuntime(string archive, string cache, string model, string cpuServer,
        IReadOnlyList<ZeroChessKnowledgePassage> chessPassages, Action<string> warn)
    {
        _archive = archive;
        _warn = warn;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var url = $"http://127.0.0.1:{port}";
        _server = new LocalLlmServer(new LocalLlmServerOptions
        {
            BaseUrl = url, ModelPath = model, CpuServerPath = cpuServer,
            Backend = "cpu", ContextSize = 512, EmbeddingsOnly = true,
            ForceStart = true, StartupTimeout = TimeSpan.FromSeconds(30),
            LogPath = Path.Combine(Path.GetTempPath(), $"caissa-memory-{Environment.ProcessId}.log"),
        });
        _client = new ZeroEmbeddingClient(new Uri(url), _http);
        _index = new ZeroSemanticMemoryIndex(cache, ModelId);
        _chessIndex = new ZeroSemanticMemoryIndex(cache + ".chess", ModelId);
        _chessPassages = chessPassages.ToDictionary(p => p.Id, StringComparer.Ordinal);
        _chessTurns = chessPassages.Select(p => new ZeroConversationTurn(p.Id, $"{p.Heading}: {p.Text}", null)).ToArray();
        _startup = Task.Run(async () =>
        {
            try
            {
                await _server.EnsureStartedAsync(_stop.Token).ConfigureAwait(false);
                await RefreshCoreAsync(_stop.Token).ConfigureAwait(false);
                await _gate.WaitAsync(_stop.Token).ConfigureAwait(false);
                try
                {
                    await _chessIndex.UpdateAsync(_chessTurns, _client.EmbedAsync, _stop.Token).ConfigureAwait(false);
                    _chessReady = true;
                }
                finally { _gate.Release(); }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception error) { _warn($"semantic memory unavailable: {error.Message}"); }
        });
    }

    /// <summary>Queue a background refresh after a conversation append. The archive remains authoritative.</summary>
    public void QueueRefresh() => _ = Task.Run(async () =>
    {
        try
        {
            await _startup.ConfigureAwait(false);
            if (!_ready || _stop.IsCancellationRequested) return;
            await RefreshCoreAsync(_stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { _warn($"semantic memory update failed: {error.Message}"); }
    });

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var turns = ZeroConversationIndex.LoadAll(_archive);
            await _index.UpdateAsync(turns, _client.EmbedAsync, cancellationToken).ConfigureAwait(false);
            _turns = turns;
            _ready = true;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Return ranked player statements, or null when indexing or the local service is unavailable.</summary>
    public async Task<ZeroSemanticRecall?> RecallAsync(string question, string gameId, CancellationToken cancellationToken)
    {
        if (!_ready || _stop.IsCancellationRequested || !await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) return null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var vectors = await _client.EmbedAsync(new[] { question }, timeout.Token).ConfigureAwait(false);
            // The current question was saved before inference; do not present it as a past memory.
            var previous = _turns.Where(t => t.GameId != gameId || t.PlayerText != question).ToArray();
            var memories = _index.Search(vectors[0], previous, minimumSimilarity: .25);
            var chess = _chessReady
                ? _chessIndex.Search(vectors[0], _chessTurns, minimumSimilarity: .45)
                    .Select(turn => _chessPassages[turn.GameId]).ToArray()
                : Array.Empty<ZeroChessKnowledgePassage>();
            return new ZeroSemanticRecall(memories, chess);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _ready = false;
        _server.Dispose();
        _http.Dispose();
    }
}
