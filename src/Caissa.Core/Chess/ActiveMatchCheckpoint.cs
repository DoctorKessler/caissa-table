using System.Text.Json;
using Caissa.Core.Zero;

namespace Caissa.Core.Chess;

/// <summary>Versioned referee-owned state of a match that can be resumed.</summary>
public sealed record ActiveMatchCheckpoint(
    int Version, string MatchId, string PlayerId, string BotId, string InitialFen,
    IReadOnlyList<string> Moves, string CurrentFen, bool PlayerIsWhite,
    bool AssistanceUsed, ZeroAssistanceLevel AssistanceLevel,
    string? Ending, DateTimeOffset SavedAtUtc, string? CompletionPgn = null);

/// <summary>Loads and atomically writes one explicitly located match checkpoint.</summary>
public sealed class ActiveMatchCheckpointStore(string path)
{
    private readonly string _path = !string.IsNullOrWhiteSpace(path) ? path : throw new ArgumentException("A checkpoint path is required.", nameof(path));

    /// <summary>Load and validate a checkpoint, or return null when absent. Invalid or unreadable saves throw.</summary>
    public ActiveMatchCheckpoint? Load()
    {
        if (!File.Exists(_path)) return null;
        var state = JsonSerializer.Deserialize<ActiveMatchCheckpoint>(File.ReadAllText(_path))
            ?? throw new InvalidDataException("Match checkpoint is empty.");
        _ = Restore(state);
        return state;
    }

    /// <summary>Replay and validate all saved moves with the referee, including a saved resignation.</summary>
    public static GameSession Restore(ActiveMatchCheckpoint state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != 1 || string.IsNullOrWhiteSpace(state.MatchId) ||
            string.IsNullOrWhiteSpace(state.PlayerId) || string.IsNullOrWhiteSpace(state.BotId) ||
            string.IsNullOrWhiteSpace(state.InitialFen) || state.Moves is null || state.Moves.Count > 2048 ||
            !ZeroTeachingPolicy.IsDefined(state.AssistanceLevel) || state.Ending is not (null or "resignation") ||
            state.CompletionPgn is { Length: > 1048576 })
            throw new InvalidDataException("Match checkpoint has invalid or unsupported fields.");
        var session = new GameSession(state.InitialFen);
        foreach (var move in state.Moves) session.ApplyUci(move);
        if (!string.Equals(session.Fen, state.CurrentFen, StringComparison.Ordinal))
            throw new InvalidDataException("Match checkpoint position does not match its move history.");
        if (state.Ending == "resignation")
        {
            if (session.IsOver) throw new InvalidDataException("Cannot resign an already finished position.");
            session.Resign(state.PlayerIsWhite);
        }
        if (state.CompletionPgn is not null && !session.IsOver)
            throw new InvalidDataException("An unfinished match cannot have a final PGN.");
        return session;
    }

    /// <summary>Validate and atomically replace the checkpoint; the prior file survives a failed write.</summary>
    public void Save(ActiveMatchCheckpoint state)
    {
        _ = Restore(state);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, _path, true);
    }

    /// <summary>Remove a completed match checkpoint, if present.</summary>
    public void Clear() { if (File.Exists(_path)) File.Delete(_path); }
}
