using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>One general chess reference passage, not evidence about the current board.</summary>
public sealed record ZeroChessKnowledgePassage(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("heading")] string Heading,
    [property: JsonPropertyName("text")] string Text);

/// <summary>Search the owner-provided, prebuilt chess reference without interpreting it as game state.</summary>
public sealed class ZeroChessKnowledgeIndex
{
    private sealed record FileData([property: JsonPropertyName("schema")] string Schema,
        [property: JsonPropertyName("passages")] ZeroChessKnowledgePassage[] Passages);
    private static readonly Regex Words = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    { "what", "when", "where", "why", "how", "does", "doesnt", "that", "this", "with", "from", "about", "tell", "explain", "mean", "means", "the", "and", "for", "you", "your", "can", "could", "should", "would", "please", "are", "was", "have", "my", "me", "is", "do", "to", "of", "in", "it", "on", "chess", "play", "playing", "game", "move", "moves" };
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    { ["castle"] = "castl", ["castles"] = "castl", ["castling"] = "castl", ["castled"] = "castl",
      ["checkmate"] = "mate", ["checkmates"] = "mate", ["checkmating"] = "mate",
      ["knights"] = "knight", ["bishops"] = "bishop", ["pawns"] = "pawn",
      ["rooks"] = "rook", ["queens"] = "queen", ["forks"] = "fork", ["pins"] = "pin" };
    private readonly ZeroChessKnowledgePassage[] _passages;
    /// <summary>All source passages for background semantic indexing.</summary>
    public IReadOnlyList<ZeroChessKnowledgePassage> Passages => _passages;

    /// <summary>Read a prebuilt reference; missing, invalid or unsupported files raise an error.</summary>
    public ZeroChessKnowledgeIndex(string path)
    {
        var data = JsonSerializer.Deserialize<FileData>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty chess knowledge index.");
        if (data.Schema != "caissa/chess-reference/v1" || data.Passages is null || data.Passages.Any(p =>
            p is null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Heading) || string.IsNullOrWhiteSpace(p.Text)))
            throw new InvalidDataException("Invalid chess knowledge index.");
        _passages = data.Passages;
    }

    /// <summary>Return up to three general reference passages matching query terms; no match returns an empty list.</summary>
    public IReadOnlyList<ZeroChessKnowledgePassage> Search(string question, int limit = 3)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (limit is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(limit));
        var query = Terms(question).ToHashSet(StringComparer.Ordinal);
        if (query.Count == 0) return Array.Empty<ZeroChessKnowledgePassage>();
        return _passages.Select(p => (Passage: p, Heading: Terms(p.Heading).ToHashSet(StringComparer.Ordinal), Body: Terms(p.Text).ToHashSet(StringComparer.Ordinal)))
            .Select(x => (x.Passage, Score: query.Count(x.Body.Contains) + 2 * query.Count(x.Heading.Contains)))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).Take(limit).Select(x => x.Passage).ToArray();
    }

    private static IEnumerable<string> Terms(string text) => Words.Matches(text.ToLowerInvariant())
        .Select(m => m.Value).Where(w => w.Length >= 2 && !Stop.Contains(w))
        .Select(w => Aliases.GetValueOrDefault(w, w)).Distinct(StringComparer.Ordinal);
}
