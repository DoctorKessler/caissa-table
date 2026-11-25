using System.Text.Json;
using System.Text.Json.Serialization;

namespace Caissa.Core.Engines;

/// <summary>Voice and manner for one character. Text is prompt content, never policy.</summary>
public sealed record BotPersona(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("style")] string Style,
    [property: JsonPropertyName("voice")] string Voice,
    [property: JsonPropertyName("greeting")] string Greeting);

/// <summary>
/// One playable opponent: a pinned engine budget, its measured in-game rating and
/// the pool opponent id the rating ledger knows. Ratings are bot-calibrated, never FIDE.
/// </summary>
public sealed record BotPreset(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("nodes")] int Nodes,
    [property: JsonPropertyName("rating")] double Rating,
    [property: JsonPropertyName("rating_uncertainty")] double RatingUncertainty,
    [property: JsonPropertyName("pool_opponent")] string PoolOpponent,
    [property: JsonPropertyName("persona")] BotPersona Persona);

/// <summary>Local AI service endpoints; the game degrades to text fallbacks when absent.</summary>
public sealed record GameServices(
    [property: JsonPropertyName("llm_url")] string LlmUrl,
    [property: JsonPropertyName("llm_model")] string LlmModel,
    [property: JsonPropertyName("tts_url")] string TtsUrl);

/// <summary>The validated contents of <c>config/game-bots.json</c>.</summary>
public sealed record GameCatalog(
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("pool_id")] string PoolId,
    [property: JsonPropertyName("player_id")] string PlayerId,
    [property: JsonPropertyName("services")] GameServices Services,
    [property: JsonPropertyName("bots")] IReadOnlyList<BotPreset> Bots);

/// <summary>
/// Reads and validates the game catalog. This is the single source of truth for
/// which opponents the UI may start and which node budgets they use.
/// </summary>
public static class BotCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Load and validate a catalog file.
    /// </summary>
    /// <exception cref="FileNotFoundException">The file is missing.</exception>
    /// <exception cref="InvalidDataException">The schema, ids, nodes or ratings are invalid.</exception>
    public static GameCatalog Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"bot catalog not found at '{path}'; expected config/game-bots.json", path);
        }

        var catalog = JsonSerializer.Deserialize<GameCatalog>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"'{path}' is empty");

        if (catalog.Schema != "caissa/game-bots/v1")
        {
            throw new InvalidDataException($"unsupported catalog schema '{catalog.Schema}'");
        }

        if (catalog.Bots.Count == 0)
        {
            throw new InvalidDataException("catalog has no bots");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bot in catalog.Bots)
        {
            if (!ids.Add(bot.Id))
            {
                throw new InvalidDataException($"duplicate bot id '{bot.Id}'");
            }

            if (bot.Nodes <= 0)
            {
                throw new InvalidDataException($"bot '{bot.Id}' has a non-positive node budget");
            }

            if (bot.Rating <= 0)
            {
                throw new InvalidDataException($"bot '{bot.Id}' has no measured rating");
            }

            if (string.IsNullOrWhiteSpace(bot.PoolOpponent))
            {
                throw new InvalidDataException($"bot '{bot.Id}' has no pool opponent id");
            }

            if (bot.Engine != "caissa")
            {
                throw new InvalidDataException(
                    $"bot '{bot.Id}' names engine '{bot.Engine}'; only the shipped 'caissa' engine is allowed");
            }
        }

        return catalog;
    }
}
