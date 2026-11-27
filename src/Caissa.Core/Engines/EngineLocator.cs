namespace Caissa.Core.Engines;

/// <summary>Raised when a required executable cannot be found for the current build.</summary>
public sealed class EngineNotFoundException : Exception
{
    public EngineNotFoundException(string message) : base(message) { }
}

/// <summary>
/// Finds the repository root and the engine executables, with one rule set for the
/// editor, the tests and an exported game. Environment variables win, then the
/// in-repo lab paths, then an <c>engines/</c> folder beside the game executable.
/// </summary>
public static class EngineLocator
{
    private static readonly Lazy<string> Root = new(FindRepositoryRoot);

    /// <summary>The workspace root that contains <c>pyproject.toml</c> and <c>engines/</c>.</summary>
    public static string RepositoryRoot => Root.Value;

    /// <summary>
    /// Absolute path to Caissa. Override with <c>CAISSA_ENGINE_PATH</c>; otherwise
    /// <c>engines/caissa/caissa.exe</c> is used. The engine stays a separate process.
    /// </summary>
    public static string CaissaPath => Resolve(
        "CAISSA_ENGINE_PATH",
        Path.Combine("engines", "caissa", "caissa.exe"),
        "Caissa");

    /// <summary>
    /// Absolute path to Stockfish. Override with <c>STOCKFISH_PATH</c>. Stockfish is
    /// GPLv3 and is shipped only as this distinct UCI executable, never linked in.
    /// </summary>
    public static string StockfishPath => Resolve(
        "STOCKFISH_PATH",
        Path.Combine("engines", "stockfish", "stockfish.exe"),
        "Stockfish");

    /// <summary>Path to the repository Python, used by the development rating bridge.</summary>
    public static string VenvPython
    {
        get
        {
            var windows = Path.Combine(RepositoryRoot, ".venv", "Scripts", "python.exe");
            if (File.Exists(windows))
            {
                return windows;
            }

            var posix = Path.Combine(RepositoryRoot, ".venv", "bin", "python");
            return File.Exists(posix) ? posix : windows;
        }
    }

    /// <summary>The default development rating ledger.</summary>
    public static string RatingDatabase => Path.Combine(RepositoryRoot, "data", "rating.sqlite3");

    /// <summary>The CPython executable deployed beside the Windows game.</summary>
    public static string PackagedRatingPython =>
        Path.Combine(RepositoryRoot, "python", "python.exe");

    /// <summary>The packaged JSON projection of the measured rating pool configuration.</summary>
    public static string PackagedRatingPools =>
        Path.Combine(RepositoryRoot, "config", "rating-pools.json");

    /// <summary>The measured bot presets the game shows.</summary>
    public static string BotConfig => Path.Combine(RepositoryRoot, "config", "game-bots.json");

    /// <summary>The semantic pose registry used by Zero's pose director.</summary>
    public static string ZeroPoseConfig =>
        Path.Combine(RepositoryRoot, "config", "zero-poses.json");

    private static string Resolve(string variable, string relative, string label)
    {
        var configured = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var inRepo = Path.Combine(RepositoryRoot, relative);
        if (File.Exists(inRepo))
        {
            return inRepo;
        }

        var besideExecutable = Path.Combine(ExecutableDirectory, relative);
        if (File.Exists(besideExecutable))
        {
            return besideExecutable;
        }

        throw new EngineNotFoundException(
            $"{label} executable not found. Expected '{inRepo}' or '{besideExecutable}'. " +
            $"Set {variable} to the executable path.");
    }

    /// <summary>
    /// Directory containing the game host, not the .NET single-file extraction
    /// cache that <see cref="AppContext.BaseDirectory"/> may point at.
    /// </summary>
    private static string ExecutableDirectory
    {
        get
        {
            var processPath = Environment.ProcessPath;
            return !string.IsNullOrWhiteSpace(processPath)
                ? Path.GetDirectoryName(processPath) ?? AppContext.BaseDirectory
                : AppContext.BaseDirectory;
        }
    }

    private static string FindRepositoryRoot()
    {
        var configured = Environment.GetEnvironmentVariable("CAISSA_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        // A package with config/ and engines/ beside the executable is self-contained.
        // Check it before walking ancestors: a user directory above the game may also
        // contain a pyproject.toml and engines/ that have nothing to do with this game.
        var executableDirectory = ExecutableDirectory;
        if (File.Exists(Path.Combine(executableDirectory, "config", "game-bots.json")) &&
            Directory.Exists(Path.Combine(executableDirectory, "engines")))
        {
            return executableDirectory;
        }

        foreach (var start in new[] { executableDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            for (var depth = 0; depth < 12 && directory is not null; depth++)
            {
                if (File.Exists(Path.Combine(directory.FullName, "pyproject.toml")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "engines")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        // Exported build layout: <game>/engines/caissa/caissa.exe next to the exe.
        return executableDirectory;
    }
}
