using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>Stores the last observed game session time at a caller-provided path.</summary>
public sealed class ZeroVisitStore(string path)
{
    private readonly string _path = !string.IsNullOrWhiteSpace(path) ? path : throw new ArgumentException("A visit path is required.", nameof(path));
    private sealed record Visit(int Version, DateTimeOffset SeenAtUtc);

    /// <summary>Load the last visit, or null if absent; malformed or unsupported data throws.</summary>
    public DateTimeOffset? Load()
    {
        if (!File.Exists(_path)) return null;
        var visit = JsonSerializer.Deserialize<Visit>(File.ReadAllText(_path)) ?? throw new InvalidDataException("Visit data is empty.");
        if (visit.Version != 1 || visit.SeenAtUtc == default) throw new InvalidDataException("Visit data has unsupported fields.");
        return visit.SeenAtUtc;
    }

    /// <summary>Atomically write a caller-supplied observation time. I/O errors propagate.</summary>
    public void Save(DateTimeOffset now)
    {
        if (now == default) throw new ArgumentOutOfRangeException(nameof(now));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Visit(1, now)));
        File.Move(temp, _path, true);
    }
}
