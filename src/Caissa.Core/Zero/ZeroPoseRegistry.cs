namespace Caissa.Core.Zero;

/// <summary>
/// One explicit entry point for the game's semantic pose data. The caller
/// supplies the path; this loader performs no repository discovery of its own.
/// </summary>
public static class ZeroPoseRegistry
{
    /// <summary>
    /// Read and validate a pose registry JSON file.
    /// </summary>
    /// <param name="path">Path to a JSON array of <see cref="PoseRegistryEntry"/>.</param>
    /// <returns>The validated entries in file order.</returns>
    /// <exception cref="ArgumentException">The path is blank or the registry is unusable.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidDataException">The JSON is malformed or the wrong shape.</exception>
    public static IReadOnlyList<PoseRegistryEntry> Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("path is required", nameof(path));
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException("pose registry file was not found", path);
        }

        var entries = ZeroJson.Deserialize<List<PoseRegistryEntry>>(File.ReadAllText(path));
        return Validate(entries);
    }

    /// <summary>
    /// Validate registry entries and their fallback references. This checks the
    /// data contract only; it does not require a particular pose vocabulary.
    /// </summary>
    /// <exception cref="ArgumentException">The registry is empty or invalid.</exception>
    public static IReadOnlyList<PoseRegistryEntry> Validate(
        IReadOnlyList<PoseRegistryEntry> entries)
    {
        if (entries is null || entries.Count == 0)
        {
            throw new ArgumentException("pose registry is empty", nameof(entries));
        }

        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                errors.Add("pose registry contains a null entry");
                continue;
            }

            if (!ids.Add(entry.PoseId))
            {
                errors.Add($"duplicate pose_id '{entry.PoseId}'");
            }

            errors.AddRange(entry.Validate().Select(error => $"{entry.PoseId}: {error}"));
        }

        foreach (var entry in entries.Where(entry => entry?.FallbackPose is not null))
        {
            if (!ids.Contains(entry!.FallbackPose!))
            {
                errors.Add(
                    $"{entry.PoseId}: fallback_pose '{entry.FallbackPose}' is not registered");
            }
        }

        if (errors.Count > 0)
        {
            throw new ArgumentException(
                "invalid pose registry: " + string.Join("; ", errors),
                nameof(entries));
        }

        return entries.ToArray();
    }

    /// <summary>
    /// Project the registry to the semantic options exposed in Zero's
    /// observation. Filenames and animation states never enter the model prompt.
    /// </summary>
    public static IReadOnlyList<ZeroPoseOption> Options(
        IReadOnlyList<PoseRegistryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries
            .Select(entry => new ZeroPoseOption(entry.PoseId, entry.Intent))
            .ToArray();
    }
}