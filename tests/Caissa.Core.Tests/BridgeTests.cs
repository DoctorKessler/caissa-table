using Caissa.Core.Chess;
using Caissa.Core.Dialogue;
using Caissa.Core.Engines;
using Caissa.Core.Rating;
using Caissa.Core.Speech;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class BridgeTests
{
    [Fact]
    public void Uci_analysis_parser_reads_score_depth_nodes_and_pv()
    {
        var analysis = UciEngine.ParseAnalysis(
            new[]
            {
                "info depth 17 seldepth 22 score cp 18 nodes 90000 pv e2e4 e7e5",
                "info depth 18 seldepth 24 score cp 24 nodes 120000 pv e2e4 e7e5 g1f3",
                "bestmove e2e4 ponder e7e5",
            },
            "Stockfish 19");

        Assert.Equal("e2e4", analysis.BestMove);
        Assert.Equal(18, analysis.Depth);
        Assert.Equal(120000, analysis.Nodes);
        Assert.Equal(24, analysis.ScoreCentipawns);
        Assert.Null(analysis.MateIn);
        Assert.Equal(new[] { "e2e4", "e7e5", "g1f3" }, analysis.PrincipalVariation);
        Assert.Equal("Stockfish 19", analysis.EngineName);
    }

    [Fact]
    public void Uci_analysis_parser_preserves_negative_mate_distance()
    {
        var analysis = UciEngine.ParseAnalysis(
            new[]
            {
                "info depth 12 score mate -3 nodes 5000 pv h7h8q",
                "bestmove h7h8q",
            });

        Assert.Equal(-3, analysis.MateIn);
        Assert.Null(analysis.ScoreCentipawns);
    }

    [Fact]
    public async Task Caissa_returns_a_legal_move_through_uci()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_ENGINES") != "1")
        {
            return;
        }

        await using var engine = new UciEngine(
            EngineLocator.CaissaPath,
            EngineLocator.RepositoryRoot,
            "caissa-test");
        await engine.StartAsync(new Dictionary<string, string> { ["Hash"] = "16", ["Threads"] = "1" });

        var game = new GameSession();
        var best = await engine.BestMoveAsync(game.InitialFen, game.UciMoves, 100);

        var outcome = game.ApplyUci(best);
        Assert.Equal(best, outcome.Uci);
        Assert.Single(game.UciMoves);
        Assert.False(string.IsNullOrWhiteSpace(engine.EngineName));
    }

    [Fact]
    public async Task Stockfish_uses_the_same_separate_uci_bridge()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_ENGINES") != "1")
        {
            return;
        }

        await using var engine = new UciEngine(
            EngineLocator.StockfishPath,
            EngineLocator.RepositoryRoot,
            "stockfish-test");
        await engine.StartAsync(new Dictionary<string, string> { ["Hash"] = "16", ["Threads"] = "1" });

        var game = new GameSession();
        var best = await engine.BestMoveAsync(game.InitialFen, game.UciMoves, 20_000);
        var outcome = game.ApplyUci(best);

        Assert.Equal(best, outcome.Uci);
        Assert.Single(game.UciMoves);
    }

    [Fact]
    public async Task Rating_cli_records_one_verified_game()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_RATING") != "1")
        {
            return;
        }

        var db = Path.Combine(Path.GetTempPath(), $"rating-{Guid.NewGuid():N}.sqlite3");
        try
        {
            var game = new GameSession();
            game.TryMove(Square("f2"), Square("f3"));
            game.TryMove(Square("e7"), Square("e5"));
            game.TryMove(Square("g2"), Square("g4"));
            game.TryMove(Square("d8"), Square("h4"));
            var pgn = game.ToPgn("Player", "The Collector");
            var result = game.Result(playerIsWhite: true);

            var client = new RatingClient(
                EngineLocator.VenvPython,
                db,
                EngineLocator.RepositoryRoot);
            var snapshot = await client.RecordAsync(new RatingRequest(
                $"match-{Guid.NewGuid():N}",
                "test-player",
                "caissa-100",
                result.PlayerScore!.Value,
                result.Termination,
                pgn));

            Assert.InRange(snapshot.Rating, 1000, 2200);
            Assert.True(snapshot.RatingDeviation > 0);
            Assert.Equal(1, snapshot.RatedGames);
            Assert.True(snapshot.Provisional);
            Assert.Contains("glicko-2", snapshot.Scale, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
            {
                var file = db + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    [Fact]
    public async Task Live_llm_returns_a_schema_valid_line()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_LLM") != "1")
        {
            return;
        }

        using var client = new DialogueClient(new LlmOptions(
            "http://127.0.0.1:8080", "qwen3.5-4b", MaxTokens: 80, Temperature: 0.4, TimeoutSeconds: 90));
        var facts = new DialogueFacts(
            "The Collector", "smug and material-obsessed", "middlegame",
            "Nf3", "Qxb2", "Pawn", 1, false, false, null, null, 12);

        var line = await client.GenerateAsync(facts);

        Assert.True(line.FromModel, $"model unavailable or invalid; source={line.Source}");
        Assert.False(string.IsNullOrWhiteSpace(line.Speech));
        Assert.Contains(line.Expression, new[]
        {
            "neutral", "confident", "annoyed", "surprised", "pleased", "frustrated",
        });
    }

    [Fact]
    public async Task Tts_service_returns_a_playable_wav()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_TTS") != "1")
        {
            return;
        }

        using var client = new TtsClient("http://127.0.0.1:8765");
        Assert.True(await client.IsReadyAsync());

        var result = await client.SynthesizeAsync("Well played. [chuckle] Try not to lose anything.", "collector");

        Assert.True(result.Ok, result.Error);
        Assert.Equal((byte)'R', result.Wav![0]);
        Assert.True(result.Wav.Length > 10_000);
    }

    private static int Square(string name) => name[0] - 'a' + ((name[1] - '1') * 8);
}
