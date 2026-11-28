using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>A rebuildable local vector cache of player statements. Conversation remains the source of truth.</summary>
public sealed class ZeroSemanticMemoryIndex
{
    private sealed record CacheFile(int Version, string ModelId, Dictionary<string, float[]> Vectors);
    private readonly string _path;
    private readonly string _modelId;
    private readonly Dictionary<string, float[]> _vectors;

    /// <summary>Open a cache for the specified model; unreadable or mismatched cache data is discarded. The conversation file is never modified.</summary>
    public ZeroSemanticMemoryIndex(string path, string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        _path = path;
        _modelId = modelId;
        _vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path)) return;
            var cache = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path));
            if (cache is not { Version: 1 } || cache.ModelId != modelId || cache.Vectors is null) return;
            var dimension = 0;
            foreach (var (key, value) in cache.Vectors)
                if (IsValid(value) && (dimension == 0 || dimension == value.Length))
                {
                    dimension = value.Length;
                    _vectors[key] = value;
                }
        }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Embed missing unique statements in batches and atomically save the cache. The supplied
    /// embedder receives original player text and returns one finite nonzero vector per input.
    /// Throws on invalid vectors, cancellation, embedder failure, or file write failure.
    /// </summary>
    public async Task UpdateAsync(IReadOnlyList<ZeroConversationTurn> turns,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<float[]>>> embed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(embed);
        var missing = turns.Select(t => t.PlayerText).Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal).Where(t => !_vectors.ContainsKey(Key(t))).ToArray();
        var updated = new Dictionary<string, float[]>(_vectors, StringComparer.Ordinal);
        foreach (var batch in missing.Chunk(16))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var embeddings = await embed(batch, cancellationToken).ConfigureAwait(false);
            if (embeddings.Count != batch.Length || embeddings.Any(v => !IsValid(v)) ||
                embeddings.Select(v => v.Length).Distinct().Count() != 1 ||
                (updated.Count > 0 && embeddings.Any(v => v.Length != updated.First().Value.Length)))
                throw new InvalidDataException("Embedding service returned invalid or inconsistent vectors.");
            for (var i = 0; i < batch.Length; i++) updated[Key(batch[i])] = embeddings[i];
        }
        if (missing.Length == 0) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temporary = _path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new CacheFile(1, _modelId, updated)), cancellationToken).ConfigureAwait(false);
        File.Move(temporary, _path, true);
        foreach (var (key, value) in updated) _vectors[key] = value;
    }

    /// <summary>Return up to three original turns ranked by cosine similarity; incompatible query vectors raise an error.</summary>
    public IReadOnlyList<ZeroConversationTurn> Search(float[] query, IReadOnlyList<ZeroConversationTurn> turns, int limit = 3, double minimumSimilarity = -1)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(turns);
        if (!IsValid(query) || limit is < 1 or > 3 || !double.IsFinite(minimumSimilarity) || minimumSimilarity is < -1 or > 1) throw new ArgumentException("Invalid query vector, result limit or similarity threshold.");
        if (_vectors.Values.Any(v => v.Length != query.Length)) throw new ArgumentException("Query embedding dimensions do not match the index.");
        return turns.Reverse().DistinctBy(t => (t.GameId, t.PlayerText))
            .Where(t => _vectors.ContainsKey(Key(t.PlayerText)))
            .Select(t => (Turn: t, Score: Cosine(query, _vectors[Key(t.PlayerText)])))
            .Where(x => x.Score >= minimumSimilarity).OrderByDescending(x => x.Score).Take(limit).Select(x => x.Turn).ToArray();
    }

    private static string Key(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static bool IsValid(float[]? v) => v is { Length: > 0 and <= 8192 } && v.All(float.IsFinite) && v.Any(x => x != 0);
    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Length; i++) { dot += (double)a[i] * b[i]; aa += (double)a[i] * a[i]; bb += (double)b[i] * b[i]; }
        return dot / Math.Sqrt(aa * bb);
    }
}
