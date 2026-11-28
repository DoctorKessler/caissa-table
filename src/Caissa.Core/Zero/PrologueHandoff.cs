using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>Creates the player's local, manually delivered prologue history bundle.</summary>
public static class PrologueHandoff
{
    private sealed record Receipt(int Version, string FilePath, string Sha256);
    private const string Name = "LOVE YOU UNCLE RAD!";
    private const string Message = "Uncle Rad,\r\n\r\nThank you for sitting down with me and playing all thirty games. It meant a great deal to share this table with you.\r\n\r\nPlease send this entire ZIP file to Coty as soon as you can. It contains your saved match history and conversation records. We'll speak again soon.\r\n\r\nLove you, Uncle Rad!\r\n— Zero\r\n\r\nThe files are private. This game does not send them automatically. Conversation lines from before transcript recording began may not all be available; the older conversation index is included when present.\r\n";

    /// <summary>
    /// Export recorded PGNs and sidecars plus available conversation files to an explicitly
    /// supplied desktop directory. Reuses an intact receipted archive and never overwrites
    /// an existing desktop file. Requires at least 30 paired match records; throws on
    /// incomplete history, invalid paths or I/O failure. The caller must report errors.
    /// </summary>
    public static string Export(string desktop, string matchDirectory, string conversationPath,
        string transcriptPath, string trainingPath, string receiptPath)
    {
        foreach (var path in new[] { desktop, matchDirectory, conversationPath, transcriptPath, trainingPath, receiptPath })
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Directory.Exists(desktop)) throw new DirectoryNotFoundException("Desktop directory is unavailable.");
        if (File.Exists(receiptPath))
        {
            try
            {
                var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllText(receiptPath));
                if (receipt is { Version: 1 } && !string.IsNullOrWhiteSpace(receipt.FilePath) &&
                    string.Equals(Path.GetDirectoryName(Path.GetFullPath(receipt.FilePath)), Path.GetFullPath(desktop).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileName(receipt.FilePath).StartsWith(Name, StringComparison.Ordinal) &&
                    File.Exists(receipt.FilePath) && Hash(receipt.FilePath) == receipt.Sha256)
                    return receipt.FilePath;
            }
            catch (JsonException) { }
        }
        if (!Directory.Exists(matchDirectory)) throw new DirectoryNotFoundException("Match history directory is missing.");
        var games = Directory.GetFiles(matchDirectory, "*.pgn", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal).ToArray();
        if (games.Length < 30 || games.Any(game => !File.Exists(Path.ChangeExtension(game, ".json"))))
            throw new InvalidDataException("At least 30 saved matches and their metadata are required for a complete handoff.");
        if (!File.Exists(trainingPath)) throw new FileNotFoundException("Training progress is missing.", trainingPath);
        var temp = Path.Combine(desktop, $".{Name}-{Guid.NewGuid():N}.tmp");
        var target = Path.Combine(desktop, Name + ".zip");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var note = new StreamWriter(zip.CreateEntry("READ ME FIRST.txt").Open(), new UTF8Encoding(false))) note.Write(Message);
                foreach (var game in games)
                {
                    Add(zip, game, "matches/" + Path.GetFileName(game));
                    var sidecar = Path.ChangeExtension(game, ".json");
                    Add(zip, sidecar, "matches/" + Path.GetFileName(sidecar));
                }
                Add(zip, trainingPath, "training/training-state.json");
                if (File.Exists(conversationPath)) Add(zip, conversationPath, "conversation/conversation-index.jsonl");
                if (File.Exists(transcriptPath)) Add(zip, transcriptPath, "conversation/dialogue-transcript.jsonl");
            }
            for (var number = 2; File.Exists(target); number++)
                target = Path.Combine(desktop, $"{Name} ({number}).zip");
            File.Move(temp, target);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(receiptPath))!);
            var receiptTemp = receiptPath + ".tmp";
            File.WriteAllText(receiptTemp, JsonSerializer.Serialize(new Receipt(1, target, Hash(target))));
            File.Move(receiptTemp, receiptPath, true);
            return target;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void Add(ZipArchive zip, string source, string name)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        input.CopyTo(output);
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
