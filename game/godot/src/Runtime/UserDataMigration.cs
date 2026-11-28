using System;
using System.Collections.Generic;
using System.IO;

namespace CaissaGame.Runtime;

/// <summary>Result of copying save data from the previous product directory.</summary>
public sealed record UserDataMigrationResult(
    int FilesCopied,
    IReadOnlyList<string> FailedPaths);

/// <summary>Copies user-owned game data into a renamed product's data directory.</summary>
public static class UserDataMigration
{
    /// <summary>The previous Godot project name used for app user data.</summary>
    public const string LegacyProductDirectoryName = "Caissa's Table";

    /// <summary>
    /// Copy missing ratings, match archives and Zero training data from the legacy
    /// directory into the current one. Existing destination files are never
    /// overwritten; shader caches, logs and other engine data are not copied.
    /// The source directory remains intact. Returns copied-file count and any
    /// per-file failures; throws for invalid/overlapping roots or directory-level
    /// I/O failures.
    /// </summary>
    /// <param name="legacyDirectory">Previous Godot user-data directory.</param>
    /// <param name="currentDirectory">Current Godot user-data directory.</param>
    public static UserDataMigrationResult CopyMissingUserState(
        string legacyDirectory,
        string currentDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentDirectory);

        var legacyRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(legacyDirectory));
        var currentRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
        if (string.Equals(legacyRoot, currentRoot, StringComparison.OrdinalIgnoreCase))
        {
            return new UserDataMigrationResult(0, Array.Empty<string>());
        }

        if (IsSameOrNestedPath(legacyRoot, currentRoot) || IsSameOrNestedPath(currentRoot, legacyRoot))
        {
            throw new ArgumentException("Legacy and current user-data directories must be separate.");
        }

        if (!Directory.Exists(legacyRoot))
        {
            return new UserDataMigrationResult(0, Array.Empty<string>());
        }

        var copied = 0;
        var failures = new List<string>();
        Directory.CreateDirectory(currentRoot);

        var legacyDatabase = Path.Combine(legacyRoot, "rating.sqlite3");
        var currentDatabase = Path.Combine(currentRoot, "rating.sqlite3");
        var databaseWasMissing = !File.Exists(currentDatabase);
        if (databaseWasMissing && File.Exists(legacyDatabase))
        {
            CopyFileIfMissing(legacyDatabase, currentDatabase, ref copied, failures);
            if (File.Exists(currentDatabase))
            {
                // SQLite can have committed pages in the write-ahead log. Copy
                // it only when this migration also introduced the database.
                CopyFileIfMissing(
                    legacyDatabase + "-wal",
                    currentDatabase + "-wal",
                    ref copied,
                    failures);
            }
        }

        CopyDirectoryIfPresent("matches", legacyRoot, currentRoot, ref copied, failures);
        CopyDirectoryIfPresent("zero", legacyRoot, currentRoot, ref copied, failures);
        return new UserDataMigrationResult(copied, failures);
    }

    private static bool IsSameOrNestedPath(string parent, string candidate)
    {
        var prefix = parent + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void CopyDirectoryIfPresent(
        string relativeDirectory,
        string legacyRoot,
        string currentRoot,
        ref int copied,
        List<string> failures)
    {
        var sourceRoot = Path.Combine(legacyRoot, relativeDirectory);
        if (!Directory.Exists(sourceRoot))
        {
            return;
        }

        var pending = new Stack<string>();
        pending.Push(sourceRoot);
        while (pending.Count > 0)
        {
            var sourceDirectory = pending.Pop();
            foreach (var sourceFile in Directory.EnumerateFiles(sourceDirectory))
            {
                if ((File.GetAttributes(sourceFile) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                var relativePath = Path.GetRelativePath(legacyRoot, sourceFile);
                CopyFileIfMissing(
                    sourceFile,
                    Path.Combine(currentRoot, relativePath),
                    ref copied,
                    failures);
            }

            foreach (var childDirectory in Directory.EnumerateDirectories(sourceDirectory))
            {
                if ((File.GetAttributes(childDirectory) & FileAttributes.ReparsePoint) == 0)
                {
                    pending.Push(childDirectory);
                }
            }
        }
    }

    private static void CopyFileIfMissing(
        string sourcePath,
        string destinationPath,
        ref int copied,
        List<string> failures)
    {
        if (!File.Exists(sourcePath) || File.Exists(destinationPath))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            File.Copy(sourcePath, destinationPath, overwrite: false);
            copied++;
        }
        catch (IOException)
        {
            if (!File.Exists(destinationPath))
            {
                failures.Add(destinationPath);
            }
        }
        catch (UnauthorizedAccessException)
        {
            failures.Add(destinationPath);
        }
    }
}
