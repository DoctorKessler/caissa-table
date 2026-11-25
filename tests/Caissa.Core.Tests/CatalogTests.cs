using Caissa.Core.Engines;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class CatalogTests
{
    [Fact]
    public void Shipped_catalog_matches_the_calibrated_pool()
    {
        var catalog = BotCatalog.Load(EngineLocator.BotConfig);

        Assert.Equal("standard-rapid-v1", catalog.PoolId);
        Assert.Equal(5, catalog.Bots.Count);
        Assert.Equal(
            new[] { "caissa-100", "caissa-300", "caissa-1k", "caissa-4k", "caissa-16k" },
            catalog.Bots.Select(bot => bot.Id).ToArray());

        // Node budgets must match the registry rows that produced the measured ratings.
        Assert.Equal(new[] { 100, 300, 1000, 4000, 16000 }, catalog.Bots.Select(bot => bot.Nodes).ToArray());

        foreach (var bot in catalog.Bots)
        {
            Assert.Equal(bot.Id, bot.PoolOpponent);
            Assert.InRange(bot.Rating, 1500, 3000);
            Assert.False(string.IsNullOrWhiteSpace(bot.Persona.Greeting));
            Assert.False(string.IsNullOrWhiteSpace(bot.Persona.Voice));
        }
    }

    [Fact]
    public void Catalog_rejects_duplicate_ids()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bots-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
        {
          "schema": "caissa/game-bots/v1",
          "pool_id": "standard-rapid-v1",
          "player_id": "p",
          "services": { "llm_url": "", "llm_model": "", "tts_url": "" },
          "bots": [
            { "id": "a", "label": "A", "engine": "caissa", "nodes": 10, "rating": 2000,
              "rating_uncertainty": 50, "pool_opponent": "a",
              "persona": { "name": "A", "style": "", "voice": "v", "greeting": "hi" } },
            { "id": "a", "label": "A", "engine": "caissa", "nodes": 10, "rating": 2000,
              "rating_uncertainty": 50, "pool_opponent": "a",
              "persona": { "name": "A", "style": "", "voice": "v", "greeting": "hi" } }
          ]
        }
        """);

        try
        {
            Assert.Throws<InvalidDataException>(() => BotCatalog.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
