using System.Text.Json;
using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>One player utterance and the accepted reply, stored as conversation, not canon.</summary>
public sealed record ZeroConversationTurn(string GameId, string PlayerText, string? ZeroReply);

/// <summary>A bounded local lexical index for previously recorded player conversations.</summary>
public sealed class ZeroConversationIndex
{
    private const int MaxEntries = 5000;
    private static readonly Regex Words = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    { "the", "and", "for", "that", "what", "with", "you", "your", "was", "are", "have", "about", "can", "how", "did", "does", "tell", "remember", "me", "my", "i", "is", "of", "to", "a", "in", "it" };
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["songs"] = "music_topic", ["bands"] = "music_topic", ["music"] = "music_topic",
        ["song"] = "music_topic", ["band"] = "music_topic",
        ["favorite"] = "favorite", ["favourite"] = "favorite",
        ["teams"] = "team", ["sports"] = "sport", ["games"] = "game",
    };
    private readonly string _path;
    private readonly List<ZeroConversationTurn> _turns = new();
    private readonly Dictionary<string, HashSet<int>> _index = new(StringComparer.Ordinal);
    private readonly object _sync = new();

    /// <summary>Open the explicit JSONL path and index the newest entries; malformed rows are ignored. I/O errors propagate.</summary>
    public ZeroConversationIndex(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        if (!File.Exists(path)) return;
        foreach (var line in File.ReadLines(path).TakeLast(MaxEntries))
        {
            try
            {
                var turn = JsonSerializer.Deserialize<ZeroConversationTurn>(line);
                if (turn is not null && IsValid(turn)) AddToIndex(turn);
            }
            catch (JsonException) { }
        }
    }

    /// <summary>Read every valid archived turn for background semantic indexing; malformed rows are ignored and I/O errors propagate.</summary>
    public static IReadOnlyList<ZeroConversationTurn> LoadAll(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path)) return Array.Empty<ZeroConversationTurn>();
        var turns = new List<ZeroConversationTurn>();
        // Background indexing must not prevent the main thread from appending
        // a player's next message. A partial final row is safely ignored and a
        // later refresh will read it once the append completes.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            try
            {
                var turn = JsonSerializer.Deserialize<ZeroConversationTurn>(line);
                if (turn is not null && IsValid(turn)) turns.Add(turn);
            }
            catch (JsonException) { }
        }
        return turns;
    }

    /// <summary>Append one player utterance and optional accepted reply; throws on invalid input or write failure.</summary>
    public void Append(ZeroConversationTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        if (!IsValid(turn)) throw new ArgumentException("Conversation turn has invalid text or game id.", nameof(turn));
        lock (_sync)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_path))!;
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
            {
                if (stream.Length > 0)
                {
                    stream.Seek(-1, SeekOrigin.End);
                    if (stream.ReadByte() != '\n')
                    {
                        stream.Seek(0, SeekOrigin.End);
                        stream.WriteByte((byte)'\n');
                    }
                }
                stream.Seek(0, SeekOrigin.End);
                using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
                writer.WriteLine(JsonSerializer.Serialize(turn));
            }
            AddToIndex(turn);
            if (_turns.Count > MaxEntries) RebuildNewest();
        }
    }

    /// <summary>Find up to three relevant prior player statements. Empty queries or no overlap return no results.</summary>
    public IReadOnlyList<ZeroConversationTurn> Search(string query, int limit = 3)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (limit is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(limit));
        lock (_sync)
        {
            var scores = new Dictionary<int, int>();
            foreach (var word in Terms(query))
            {
                if (!_index.TryGetValue(word, out var entries)) continue;
                foreach (var entry in entries) scores[entry] = scores.GetValueOrDefault(entry) + 1;
            }
            return scores.OrderByDescending(pair => pair.Value).ThenByDescending(pair => pair.Key)
                .Select(pair => _turns[pair.Key])
                .DistinctBy(turn => (turn.GameId, turn.PlayerText))
                .Take(limit).ToArray();
        }
    }

    /// <summary>Return lexical matches plus recent turns for model-based semantic selection, bounded to 96 candidates.</summary>
    public IReadOnlyList<ZeroConversationTurn> Candidates(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        lock (_sync)
        {
            return Search(query).Concat(_turns.AsEnumerable().Reverse()
                    .DistinctBy(turn => (turn.GameId, turn.PlayerText)).Take(93))
                .DistinctBy(turn => (turn.GameId, turn.PlayerText)).Take(96).ToArray();
        }
    }

    /// <summary>Return up to eight recent turns for one match in chronological order, combining pending inputs with completed replies.</summary>
    public IReadOnlyList<ZeroConversationTurn> RecentForGame(string gameId, int limit = 8)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        if (limit is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(limit));
        lock (_sync)
        {
            return _turns.AsEnumerable().Reverse().Where(turn => turn.GameId == gameId)
                .DistinctBy(turn => (turn.GameId, turn.PlayerText)).Take(limit).Reverse().ToArray();
        }
    }

    private static bool IsValid(ZeroConversationTurn turn) =>
        !string.IsNullOrWhiteSpace(turn.GameId) && turn.GameId.Length <= 128 &&
        !string.IsNullOrWhiteSpace(turn.PlayerText) && turn.PlayerText.Length <= 280 &&
        (turn.ZeroReply is null || turn.ZeroReply.Length <= 280);

    private static IEnumerable<string> Terms(string text) => Words.Matches(text.ToLowerInvariant())
        .Select(match => match.Value).Where(word => word.Length >= 3 && !Stop.Contains(word))
        .Select(word => Aliases.GetValueOrDefault(word, word)).Distinct(StringComparer.Ordinal);

    private void AddToIndex(ZeroConversationTurn turn)
    {
        var index = _turns.Count;
        _turns.Add(turn);
        foreach (var term in Terms(turn.PlayerText))
        {
            if (!_index.TryGetValue(term, out var entries)) _index[term] = entries = new HashSet<int>();
            entries.Add(index);
        }
    }

    private void RebuildNewest()
    {
        var latest = _turns.TakeLast(MaxEntries).ToArray();
        _turns.Clear();
        _index.Clear();
        foreach (var turn in latest) AddToIndex(turn);
    }
}
