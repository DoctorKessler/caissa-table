using System.Net;
using System.Text.Json;
using System.Diagnostics;
using Caissa.Core.Chess;
using Caissa.Core.Dialogue;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroChatTests
{
    private static readonly ZeroLoreFact VisibleFact = new(
        "visible-fact",
        "The visible fact.",
        true,
        true);

    private static readonly ZeroLoreFact LockedFact = new(
        "locked-fact",
        "The locked fact.",
        true,
        false);

    [Fact]
    public async Task Prompt_contains_only_player_audible_lore()
    {
        var handler = new CapturingHandler(ValidResponse("The visible fact applies here."));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var line = await client.GenerateAsync(Request());

        Assert.True(line.FromModel);
        Assert.Equal("The visible fact applies here.", line.Speech);
        Assert.NotNull(handler.Body);

        using var outer = JsonDocument.Parse(handler.Body);
        var prompt = outer.RootElement
            .GetProperty("messages")[1]
            .GetProperty("content")
            .GetString();
        Assert.NotNull(prompt);

        Assert.DoesNotContain("\"final_assessment\"", prompt);
        Assert.Contains("The visible fact.", prompt);
        Assert.Contains("\"audible_lore\"", prompt);
        Assert.Contains("\"narrative_phase\":\"baseline\"", prompt);
        Assert.Contains("\"unlocked_phase\":\"baseline\"", prompt);
        Assert.Contains("Finish one more game", prompt);
        Assert.Contains("\"material_balance_player_pawns\":0", prompt);
        Assert.DoesNotContain("The locked fact.", prompt);
        Assert.DoesNotContain("locked-fact", prompt);
        Assert.DoesNotContain("forbidden", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_final_assessment_is_the_only_grade_source_in_the_prompt()
    {
        var handler = new CapturingHandler(ValidResponse("The report is ready."));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var line = await client.GenerateAsync(FinalRequest(Assessment()));

        Assert.True(line.FromModel);
        Assert.NotNull(handler.Body);
        using var outer = JsonDocument.Parse(handler.Body);
        var prompt = outer.RootElement
            .GetProperty("messages")[1]
            .GetProperty("content")
            .GetString();
        Assert.NotNull(prompt);
        Assert.Contains("\"final_assessment\"", prompt);
        Assert.Contains("\"skill_grade\":\"c\"", prompt);
        Assert.Contains("\"growth_grade\":\"s\"", prompt);
        Assert.Contains("\"report_to_coty\"", prompt);
        Assert.Contains("Coty, Chich completed the 30-game training iteration.", prompt);
        Assert.DoesNotContain("forbidden", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Prompt_contains_the_full_observation_and_stockfish_assessment()
    {
        var handler = new CapturingHandler(ValidResponse("Stockfish likes the position."));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));
        var request = Request();
        request = request with { Observation = Observation(request.Canon) };

        var line = await client.GenerateAsync(request);

        Assert.True(line.FromModel);
        Assert.NotNull(handler.Body);
        using var outer = JsonDocument.Parse(handler.Body);
        var prompt = outer.RootElement
            .GetProperty("messages")[1]
            .GetProperty("content")
            .GetString();
        Assert.NotNull(prompt);
        Assert.Contains("\"observation\"", prompt);
        Assert.Contains("\"initial_fen\"", prompt);
        Assert.Contains("\"legal_uci_moves\"", prompt);
        Assert.Contains("\"recent_ui_events\"", prompt);
        Assert.Contains("\"ui-001\"", prompt);
        Assert.Contains("\"analysis\"", prompt);
        Assert.Contains("\"engine\":\"Stockfish\"", prompt);
        Assert.Contains("\"engine_version\":\"Stockfish 19\"", prompt);
        Assert.Contains("e2e4", prompt);
        Assert.DoesNotContain("\"zero_canon\"", prompt);
        Assert.DoesNotContain("forbidden", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("locked-fact", prompt);
    }

    [Fact]
    public void Stale_stockfish_analysis_is_omitted_from_the_chat_prompt()
    {
        var request = Request();
        var observation = Observation(request.Canon);
        var staleAnalysis = observation.Analysis! with
        {
            PositionVersion = observation.PositionVersion - 1,
        };
        request = request with
        {
            Observation = observation with { Analysis = staleAnalysis },
        };

        var prompt = ZeroChatClient.RequestJson(request);
        Assert.Contains("\"observation\"", prompt);
        Assert.DoesNotContain("\"analysis\"", prompt);
        Assert.DoesNotContain("Stockfish 19", prompt);
    }

    [Fact]
    public async Task Live_stockfish_assessment_is_included_fresh_and_omitted_when_stale()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_ENGINES") != "1")
        {
            return;
        }

        var request = Request();
        var observation = Observation(request.Canon);
        await using var engine = new UciEngine(
            EngineLocator.StockfishPath,
            EngineLocator.RepositoryRoot,
            "zero-live-smoke");
        await engine.StartAsync(new Dictionary<string, string>
        {
            ["Hash"] = "16",
            ["Threads"] = "1",
            ["MultiPV"] = "1",
        });

        var timer = Stopwatch.StartNew();
        var analysis = await engine.AnalyzeAsync(
            observation.Board.InitialFen ?? GameSession.StartFen,
            observation.Board.Moves.Select(move => move.Uci).ToArray(),
            20_000);
        timer.Stop();
        var assessment = ZeroStockfishAssessment.Build(
            analysis,
            observation.PositionVersion,
            observation.Board.SideToMove == ChessSide.White,
            observation.Board.PlayerColor == ChessSide.White,
            timer.ElapsedMilliseconds);

        Assert.NotNull(assessment);
        Assert.NotNull(assessment!.Score);
        Assert.True(assessment.Depth > 0);
        Assert.NotEmpty(assessment.Candidates);

        var freshPrompt = ZeroChatClient.RequestJson(request with
        {
            Observation = observation with { Analysis = assessment },
        });
        Assert.Contains("\"analysis\"", freshPrompt);
        Assert.Contains(assessment.Engine, freshPrompt);

        var staleAssessment = assessment with
        {
            PositionVersion = observation.PositionVersion - 1,
        };
        var stalePrompt = ZeroChatClient.RequestJson(request with
        {
            Observation = observation with { Analysis = staleAssessment },
        });
        Assert.DoesNotContain("\"analysis\"", stalePrompt);
        Assert.DoesNotContain(assessment.Engine, stalePrompt);
    }

    private static ObservationSnapshot Observation(ZeroCanonFacts canon)
    {
        var moves = new[]
        {
            new ZeroMoveFacts("e2e4", "e4", 1, false, null, false, false, false),
            new ZeroMoveFacts("e7e5", "e5", 2, false, null, false, false, false),
        };
        var board = new ZeroBoardFacts(
            "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 2",
            ChessSide.White,
            ChessSide.White,
            2,
            false,
            null,
            null,
            false,
            false,
            0,
            moves[^1],
            moves,
            GameSession.StartFen,
            new[] { "g1f3", "f1c4" });
        var score = new ZeroScore(ScoreKind.Cp, 24, ChessSide.White, 24, null);
        var analysis = new ZeroAnalysisFacts(
            "Stockfish",
            "Stockfish 19",
            2,
            120,
            18,
            120_000,
            score,
            new[]
            {
                new ZeroAnalysisCandidate(1, score, new[] { "g1f3", "g8f6" }, Array.Empty<string>()),
            },
            "normal",
            new[] { "Fixed-node estimate." });

        return new ObservationSnapshot(
            ZeroSchemas.Observation,
            "obs-test",
            "game-test",
            2,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            "ui-001",
            "piece_selected",
            GamePhase.Opening,
            board,
            new ZeroClockFacts(null, null, null, Array.Empty<long>()),
            new[]
            {
                new ZeroUiEvent("ui-001", "piece_selected", 10, 2, "GameRoot.ui", "e2", null, null),
            },
            new[] { new ZeroUiEventCount("piece_selected", 1) },
            analysis,
            Array.Empty<ZeroInsightFacts>(),
            null,
            canon,
            new ZeroCommentaryContext(
                Array.Empty<string>(),
                null,
                Array.Empty<ZeroPoseOption>(),
                0,
                false,
                HintMode.None,
                CommentaryFrequency.Normal,
                "What is happening?"));
    }

    [Fact]
    public async Task Offline_llm_returns_a_safe_fallback()
    {
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:1", "none", TimeoutSeconds: 2));

        var line = await client.GenerateAsync(Request());

        Assert.False(line.FromModel);
        Assert.Equal("llm-offline", line.Source);
        Assert.DoesNotContain("rating", line.Speech, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_rating_mention_is_rejected_by_the_sanitiser()
    {
        var handler = new CapturingHandler(ValidResponse("Your rating is 2100."));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var line = await client.GenerateAsync(Request());

        Assert.False(line.FromModel);
        Assert.Equal("llm-invalid", line.Source);
        Assert.DoesNotContain("2100", line.Speech);
    }

    [Fact]
    public async Task A_blank_question_is_rejected_before_the_http_call()
    {
        var handler = new CapturingHandler(ValidResponse("unused"));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        await Assert.ThrowsAsync<ArgumentException>(
            () => client.GenerateAsync(Request(" ")));
        Assert.Null(handler.Body);
    }

    [Fact]
    public async Task Mismatched_canon_and_training_phases_never_call_the_model()
    {
        var handler = new CapturingHandler(ValidResponse("unused"));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));
        var request = Request();
        request = request with
        {
            Canon = request.Canon with { Phase = NarrativePhase.Coaching },
        };

        var line = await client.GenerateAsync(request);

        Assert.False(line.FromModel);
        Assert.Equal("llm-invalid", line.Source);
        Assert.Null(handler.Body);
    }

    [Fact]
    public async Task A_disclosure_list_cannot_smuggle_a_locked_fact_into_the_prompt()
    {
        var handler = new CapturingHandler(ValidResponse("The visible fact applies here."));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));
        var request = Request();
        request = request with
        {
            Disclosure = request.Disclosure with
            {
                AudibleFacts = new[] { VisibleFact, LockedFact },
            },
        };

        var line = await client.GenerateAsync(request);

        Assert.True(line.FromModel);
        Assert.DoesNotContain("The locked fact.", handler.Body);
        Assert.DoesNotContain("locked-fact", handler.Body);
    }

    [Fact]
    public void Audible_facts_filter_locked_entries()
    {
        var request = Request();

        var audible = Assert.Single(request.AudibleFacts);

        Assert.Equal("visible-fact", audible.FactId);
        Assert.True(audible.PlayerMayHear);
        Assert.Equal("baseline-notice", request.Disclosure.Task!.TaskId);
    }

    private static ZeroChatRequest FinalRequest(ZeroFinalAssessment assessment) =>
        Request() with
        {
            Canon = new ZeroCanonFacts(
                NarrativePhase.FinalAssessment,
                "Zero",
                "AI scout and trainer",
                "Prepare Uncle Rad for the tournament.",
                Array.Empty<ZeroLoreFact>(),
                Array.Empty<string>()),
            Training = new ZeroTrainingProgress(
                30,
                30,
                NarrativePhase.FinalAssessment,
                0,
                true,
                "Final assessment.",
                12,
                5,
                13),
            Disclosure = new ZeroDisclosureState(
                null,
                false,
                0,
                0,
                5,
                5,
                NarrativePhase.FinalAssessment,
                Array.Empty<ZeroLoreFact>(),
                10,
                2,
                3,
                2,
                12,
                5,
                13,
                ZeroPlayerResult.Loss),
            FinalAssessment = assessment,
        };

    private static ZeroFinalAssessment Assessment() =>
        ZeroFinalAssessment.TryBuild(
            new ZeroTrainingProgress(
                30,
                30,
                NarrativePhase.FinalAssessment,
                0,
                true,
                "Final assessment.",
                12,
                5,
                13),
            new ZeroDisclosureState(
                null,
                false,
                0,
                0,
                5,
                5,
                NarrativePhase.FinalAssessment,
                Array.Empty<ZeroLoreFact>(),
                10,
                2,
                3,
                2,
                12,
                5,
                13,
                ZeroPlayerResult.Loss),
            new ZeroResultTally(1, 0, 4),
            new ZeroResultTally(6, 2, 1))!;

    private static ZeroChatRequest Request(string question = "What should I focus on?") =>
        new(
            question,
            new ZeroCanonFacts(
                NarrativePhase.Baseline,
                "Zero",
                "AI scout and trainer",
                "Prepare Uncle Rad for the tournament.",
                new[] { VisibleFact, LockedFact },
                new[] { "locked-fact" }),
            new ZeroChatBoardFacts(
                "The Collector",
                "opening",
                4,
                "Nf3",
                null,
                "Nf6",
                null,
                0,
                false,
                false,
                null),
            new ZeroTrainingProgress(
                3,
                30,
                NarrativePhase.Baseline,
                27,
                false,
                "Five calibration games; establish Chich's starting grade."),
            new ZeroDisclosureState(
                new ZeroDisclosureTask(
                    "baseline-notice",
                    1,
                    NarrativePhase.Baseline,
                    ZeroDisclosureTaskKind.Reflection,
                    2,
                    "Finish another game",
                    "Finish one more game, then tell me one thing you noticed."),
                true,
                1,
                1,
                1,
                5,
                NarrativePhase.Baseline,
                new[] { VisibleFact },
                1,
                1,
                0,
                1,
                0,
                0,
                0,
                ZeroPlayerResult.Unknown));

    private static string ValidResponse(string speech) =>
        JsonSerializer.Serialize(new
        {
            choices = new[]
            {
                new
                {
                    message = new
                    {
                        content = JsonSerializer.Serialize(new
                        {
                            speech,
                            expression = "neutral",
                            delivery = "calm",
                        }),
                    },
                },
            },
        });

    private sealed class CapturingHandler(string responseBody) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody),
            };
        }
    }
}
