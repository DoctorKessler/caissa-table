using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>One previously displayed line, treated as untrusted conversational context.</summary>
public sealed record ZeroDialogueEntry(string Speaker, string Text);

/// <summary>Read recent displayed dialogue for one match from the explicit transcript path.</summary>
public static class ZeroDialogueHistory
{
    /// <summary>
    /// Returns up to eight chronological lines, optionally including previous matches, omitting the current
    /// question if it was just recorded. Missing files yield an empty list; malformed
    /// rows are skipped and I/O failures propagate to the caller.
    /// </summary>
    public static IReadOnlyList<ZeroDialogueEntry> ReadRecent(string path, string gameId, string currentQuestion, bool includePriorGames = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        if (!File.Exists(path)) return Array.Empty<ZeroDialogueEntry>();
        var recent = new Queue<ZeroDialogueEntry>();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var row = doc.RootElement;
                if (!row.TryGetProperty("game_id", out var game) ||
                    (!includePriorGames && game.GetString() != gameId) ||
                    !row.TryGetProperty("speaker", out var speaker) ||
                    !row.TryGetProperty("text", out var text)) continue;
                var name = speaker.GetString();
                var message = text.GetString();
                if ((name != "You" && name != "Zero") || string.IsNullOrWhiteSpace(message)) continue;
                recent.Enqueue(new ZeroDialogueEntry(name, message));
                if (recent.Count > 9) recent.Dequeue();
            }
            catch (JsonException) { }
            catch (InvalidOperationException) { }
        }
        var entries = recent.ToList();
        if (entries.Count > 0 && entries[^1].Speaker == "You" && entries[^1].Text.Trim() == currentQuestion.Trim())
            entries.RemoveAt(entries.Count - 1);
        return entries.TakeLast(8).ToArray();
    }
}
