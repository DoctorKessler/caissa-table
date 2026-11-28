using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>Checks the local prologue reset password and moves old saves to a recoverable backup.</summary>
public static class PrologueReset
{
    private static readonly byte[] Expected = Convert.FromHexString("e3bad6926db932ebb404a5918fed64dd0eca6af29e17e99898e8359688419d4f");

    /// <summary>Verify the supplied password without retaining or logging it.</summary>
    public static bool IsAuthorized(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("caissa-prologue-reset/v1:" + password));
        return CryptographicOperations.FixedTimeEquals(digest, Expected);
    }

    /// <summary>
    /// Move explicitly named save files and directories into a new backup directory.
    /// Missing inputs are ignored. Returns the backup path; invalid overlapping paths,
    /// a failed move or write raise an exception. Completed moves are rolled back on failure.
    /// This method does not inspect the password; the caller must verify it first.
    /// </summary>
    public static string BackupAndReset(IReadOnlyList<string> paths, string backupParent)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupParent);
        var parent = Path.GetFullPath(backupParent);
        var sources = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (sources.Any(source => IsWithin(parent, source)) ||
            sources.Any(a => sources.Any(b => a != b && IsWithin(a, b))))
            throw new ArgumentException("Backup and save locations must not overlap.");
        Directory.CreateDirectory(parent);
        var backup = Path.Combine(parent, "prologue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        var moved = new List<(string Source, string Target, bool Directory)>();
        try
        {
            for (var i = 0; i < sources.Length; i++)
            {
                var source = sources[i];
                var isDirectory = Directory.Exists(source);
                if (!isDirectory && !File.Exists(source)) continue;
                var target = Path.Combine(backup, $"{i:D2}-{Path.GetFileName(source)}");
                if (isDirectory) Directory.Move(source, target); else File.Move(source, target);
                moved.Add((source, target, isDirectory));
            }
            File.WriteAllText(Path.Combine(backup, "backup-manifest.json"), JsonSerializer.Serialize(
                moved.Select(x => new { original_path = x.Source, backup_path = x.Target, directory = x.Directory }),
                new JsonSerializerOptions { WriteIndented = true }));
            return backup;
        }
        catch (Exception error)
        {
            var failures = new List<string>();
            foreach (var item in moved.AsEnumerable().Reverse())
            {
                try
                {
                    if (item.Directory) Directory.Move(item.Target, item.Source); else File.Move(item.Target, item.Source);
                }
                catch (Exception restoreError) { failures.Add($"{item.Source}: {restoreError.Message}"); }
            }
            if (failures.Count > 0) throw new IOException($"Reset failed and some files remain in backup '{backup}': {string.Join("; ", failures)}", error);
            throw;
        }
    }

    private static bool IsWithin(string candidate, string parent) =>
        candidate.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
