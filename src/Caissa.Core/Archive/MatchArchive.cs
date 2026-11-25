using System.Text.Json;
using System.Text.Json.Serialization;

namespace Caissa.Core.Archive;

/// <summary>
/// Provenance for one finished game. Every measured number the lab later reports should
/// be traceable to one of these files through <see cref="MatchId"/>.
/// </summary>
public sealed record MatchMetadata(
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("match_id")] string MatchId,
    [property: JsonPropertyName("played_at_utc")] string PlayedAtUtc,
    [property: JsonPropertyName("game_version")] string GameVersion,
    [property: JsonPropertyName("player_id")] string PlayerId,
    [property: JsonPropertyName("opponent_id")] string OpponentId,
    [property: JsonPropertyName("opponent_rating")] double OpponentRating,
    [property: JsonPropertyName("opponent_rating_uncertainty")] double OpponentRatingUncertainty,
    [property: JsonPropertyName("bot_nodes")] int BotNodes,
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("initial_fen")] string InitialFen,
    [property: JsonPropertyName("time_control")] string TimeControl,
    [property: JsonPropertyName("result")] string Result,
    [property: JsonPropertyName("termination")] string Termination,
    [property: JsonPropertyName("pgn_sha256")] string PgnSha256);

/// <summary>Writes a PGN and its metadata sidecar into a caller-chosen directory.</summary>
public static class MatchArchive
{
    /// <summary>
    /// Save <paramref name="pgn"/> as <c>&lt;match_id&gt;.pgn</c> and the metadata as
    /// <c>&lt;match_id&gt;.json</c>. Returns both paths.
    /// </summary>
    /// <exception cref="IOException">The directory or a file cannot be written.</exception>
    public static (string PgnPath, string JsonPath) Save(
        string directory,
        string matchId,
        string pgn,
        MatchMetadata metadata)
    {
        Directory.CreateDirectory(directory);
        var safeId = string.Concat(matchId.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        var pgnPath = Path.Combine(directory, safeId + ".pgn");
        var jsonPath = Path.Combine(directory, safeId + ".json");

        File.WriteAllText(pgnPath, pgn);
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(metadata, new JsonSerializerOptions
        {
            WriteIndented = true,
        }));

        return (pgnPath, jsonPath);
    }
}
