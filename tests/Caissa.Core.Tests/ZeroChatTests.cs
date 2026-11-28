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
    [Fact]
    public async Task Semantic_selection_returns_only_real_candidates_and_falls_back_on_invalid_ids()
    {
        var candidates = new[]
        {
            new ZeroConversationTurn("game-1", "Batman is my favorite", null),
            new ZeroConversationTurn("game-2", "I like hockey", null),
        };
        var handler = new CapturingHandler(Envelope("{\"ids\":[1]}"));
        using var client = new ZeroChatClient(new LlmOptions("http://127.0.0.1:8080", "test"), new HttpClient(handler));
        Assert.Equal(candidates[1], Assert.Single(await client.SelectMemoriesAsync("Which sport?", candidates, Array.Empty<ZeroConversationTurn>())));
        var bad = new CapturingHandler(Envelope("{\"ids\":[99]}"));
        using var invalid = new ZeroChatClient(new LlmOptions("http://127.0.0.1:8080", "test"), new HttpClient(bad));
        Assert.Equal(candidates[0], Assert.Single(await invalid.SelectMemoriesAsync("What hero?", candidates, new[] { candidates[0] })));
    }

    [Fact]
    public async Task Semantic_selection_can_find_a_match_in_a_later_batch()
    {
        var candidates = Enumerable.Range(0, 33)
            .Select(i => new ZeroConversationTurn($"game-{i}", $"Statement {i}", null)).ToArray();
        var handler = new SequenceHandler(Envelope("{\"ids\":[]}"), Envelope("{\"ids\":[0]}"));
        using var client = new ZeroChatClient(new LlmOptions("http://127.0.0.1:8080", "test"), new HttpClient(handler));
        var result = await client.SelectMemoriesAsync("What did I say?", candidates, Array.Empty<ZeroConversationTurn>());
        Assert.Equal(candidates[32], Assert.Single(result));
    }
    [Fact]
    public async Task Included_model_answers_grounded_conversation_when_live_check_enabled()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_ZERO_LLM") != "1") return;
        using var client = new ZeroChatClient(new LlmOptions("http://127.0.0.1:18081", "qwen3.5-4b", 220, 0.6, 90));
        var request = Request("What is a fork in chess?");
        request = request with { Observation = Observation(request.Canon) };
        request = request with { Disclosure = request.Disclosure with
        {
            AudibleFacts = new[] { new ZeroLoreFact("premise-002", "The Cosmic Accord regulates conflict between realities through formal contests.", true, true) },
        } };
        var candidates = new[]
        {
            new ZeroConversationTurn("older", "Batman is my favorite hero", null),
            new ZeroConversationTurn("other", "I prefer tea", null),
        };
        var selected = await client.SelectMemoriesAsync("Which DC character do I like?", candidates, Array.Empty<ZeroConversationTurn>());
        Assert.Contains(selected, turn => turn.PlayerText.Contains("Batman", StringComparison.Ordinal));
        foreach (var question in new[] { "What is a fork in chess?", "What do you remember about punk music?", "What is the Cosmic Accord?" })
        {
            var line = await client.GenerateAsync(request with
            {
                PlayerQuestion = question,
                ConversationMemory = new[] { new ZeroConversationTurn("game-older", "I love punk music", null) },
            });
            Console.WriteLine($"LIVE ZERO {question}: {line.Speech} ({line.Source})");
            Assert.True(line.FromModel, $"{question}: {line.Source}: {line.Speech}");
            if (question.Contains("punk", StringComparison.Ordinal))
                Assert.Contains("punk", line.Speech, StringComparison.OrdinalIgnoreCase);
            if (question.Contains("Accord", StringComparison.Ordinal))
                Assert.Contains("accord", line.Speech, StringComparison.OrdinalIgnoreCase);
        }
    }
    [Fact]
    public void Recalled_statements_are_bounded_and_prior_responses_never_enter_prompt()
    {
        var request = Request() with
        {
            ConversationMemory = Enumerable.Range(0, 5)
                .Select(i => new ZeroConversationTurn($"game-{i}", $"punk memory {i}", "PRIVATE PRIOR REPLY"))
                .ToArray(),
        };
        var json = ZeroChatClient.RequestJson(request);
        Assert.Contains("punk memory 0", json);
        Assert.DoesNotContain("punk memory 3", json);
        Assert.DoesNotContain("PRIVATE PRIOR REPLY", json);
    }
    [Fact]
    public void Recent_dialogue_is_chronological_bounded_and_not_a_source_of_locked_canon()
    {
        var request = Request() with
        {
            RecentDialogue = Enumerable.Range(0, 10)
                .Select(i => new ZeroDialogueEntry(i % 2 == 0 ? "You" : "Zero", $"dialogue {i}"))
                .Concat(new[] { new ZeroDialogueEntry("Other", "ignored speaker") }).ToArray(),
        };
        var json = ZeroChatClient.RequestJson(request);
        Assert.DoesNotContain("dialogue 1", json);
        Assert.Contains("dialogue 2", json);
        Assert.Contains("dialogue 9", json);
        Assert.DoesNotContain("ignored speaker", json);
        Assert.DoesNotContain("The locked fact.", json);
    }

    [Fact]
    public void Transcript_reader_skips_other_games_and_current_question()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, new[] {
                "{\"game_id\":\"g1\",\"speaker\":\"Zero\",\"text\":\"Welcome back\"}",
                "not json",
                "{\"game_id\":\"other\",\"speaker\":\"Zero\",\"text\":\"Other game\"}",
                "{\"game_id\":\"g1\",\"speaker\":\"You\",\"text\":\"What did you say?\"}",
            });
            var line = Assert.Single(ZeroDialogueHistory.ReadRecent(path, "g1", "What did you say?"));
            Assert.Equal(new ZeroDialogueEntry("Zero", "Welcome back"), line);
            var acrossGames = ZeroDialogueHistory.ReadRecent(path, "g1", "What did you say?", includePriorGames: true);
            Assert.Equal(new[] { "Welcome back", "Other game" }, acrossGames.Select(entry => entry.Text));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Private_canon_header_is_not_sent_around_disclosure_gates()
    {
        var request = Request();
        var prompt = ZeroChatClient.RequestJson(request with
        {
            Canon = request.Canon with { Identity = "private identity", Role = "private role", Motivation = "private motive" },
            JournalPage = new ZeroJournalContext("Knight", new[] { "You can move a knight in an L shape." }),
        });
        Assert.DoesNotContain("private identity", prompt);
        Assert.DoesNotContain("private role", prompt);
        Assert.DoesNotContain("private motive", prompt);
        Assert.Contains("Knight", prompt);
        Assert.Contains("knight in an L shape", prompt);
    }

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
        var request = Request() with { AssistanceLevel = ZeroAssistanceLevel.FullSolution };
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
    public async Task Model_pose_is_validated_against_the_observation_registry()
    {
        var poses = new[]
        {
            new ZeroPoseOption("thinking", "Consider the question."),
            new ZeroPoseOption("talking_1", "Talk through the answer."),
        };
        var handler = new CapturingHandler(ValidResponse("I am considering it.", "thinking", "ui-001"));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var request = Request();
        request = request with { Observation = Observation(request.Canon, poses) };
        var reply = await client.GeneratePlanAsync(request);
        var line = reply.Line;

        Assert.True(line.FromModel);
        Assert.Equal("thinking", line.PoseId);
        Assert.NotNull(reply.Plan);
        Assert.Single(reply.Plan!.Beats);
        Assert.Equal("thinking", reply.Plan.Beats[0].PoseId);
        Assert.Equal("ui-001", reply.Plan.EvidenceIds[0]);
        Assert.Equal("player_question", reply.Plan.Topic);
        Assert.NotNull(handler.Body);
        using var outer = JsonDocument.Parse(handler.Body);
        var schema = outer.RootElement
            .GetProperty("response_format")
            .GetProperty("json_schema")
            .GetProperty("schema");
        var prompt = outer.RootElement
            .GetProperty("messages")[1]
            .GetProperty("content")
            .GetString();
        Assert.NotNull(prompt);
        Assert.Contains("\"available_poses\"", prompt);
        Assert.Contains("thinking", prompt);
        Assert.Contains(
            "thinking",
            schema.GetProperty("properties")
                .GetProperty("beats")
                .GetProperty("items")
                .GetProperty("properties")
                .GetProperty("pose_id")
                .GetProperty("enum")
                .ToString());
        Assert.Equal(
            1,
            schema.GetProperty("properties").GetProperty("beats").GetProperty("maxItems").GetInt32());
        Assert.Contains(
            "pose_id",
            schema.GetProperty("properties")
                .GetProperty("beats")
                .GetProperty("items")
                .GetProperty("required")
                .EnumerateArray()
                .Select(item => item.GetString()));
    }

    [Fact]
    public async Task Unregistered_model_pose_uses_a_safe_registered_fallback()
    {
        var poses = new[]
        {
            new ZeroPoseOption("neutral_1", "Default listening."),
            new ZeroPoseOption("thinking", "Consider the question."),
        };
        var handler = new CapturingHandler(ValidResponse("I am considering it.", "invented_pose"));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var request = Request();
        request = request with { Observation = Observation(request.Canon, poses) };
        var reply = await client.GeneratePlanAsync(request);
        var line = reply.Line;

        Assert.True(line.FromModel);
        Assert.Equal("neutral_1", line.PoseId);
        Assert.NotNull(reply.Plan);
        Assert.Equal("neutral_1", reply.Plan!.Beats[0].PoseId);
    }

    [Fact]
    public async Task Malformed_model_plan_returns_a_safe_line_and_single_beat_plan()
    {
        var poses = new[]
        {
            new ZeroPoseOption("neutral_1", "Default listening."),
        };
        var handler = new CapturingHandler(Envelope(JsonSerializer.Serialize(new
        {
            speech = "This is the old shape.",
            expression = "neutral",
            delivery = "calm",
        })));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var request = Request();
        request = request with { Observation = Observation(request.Canon, poses) };
        var reply = await client.GeneratePlanAsync(request);

        Assert.False(reply.Line.FromModel);
        Assert.Equal("llm-invalid", reply.Line.Source);
        Assert.NotNull(reply.Plan);
        Assert.Single(reply.Plan!.Beats);
        Assert.Equal("neutral_1", reply.Plan.Beats[0].PoseId);
        Assert.Equal("ui-001", reply.Plan.EvidenceIds[0]);
    }

    [Fact]
    public async Task Multiple_model_beats_are_rejected_in_favour_of_a_safe_plan()
    {
        var poses = new[]
        {
            new ZeroPoseOption("neutral_1", "Default listening."),
            new ZeroPoseOption("talking_1", "Talk through the answer."),
        };
        var content = JsonSerializer.Serialize(new
        {
            beats = new[]
            {
                new { say = "First beat.", pose_id = "talking_1" },
                new { say = "Second beat.", pose_id = "neutral_1" },
            },
            evidence_ids = new[] { "ui-001" },
            topic = "player_question",
            expression = "neutral",
            delivery = "calm",
        });
        var handler = new CapturingHandler(Envelope(content));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var request = Request();
        request = request with { Observation = Observation(request.Canon, poses) };
        var reply = await client.GeneratePlanAsync(request);

        Assert.False(reply.Line.FromModel);
        Assert.Single(reply.Plan!.Beats);
        Assert.Equal("neutral_1", reply.Plan.Beats[0].PoseId);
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

    [Theory]
    [InlineData("other-game", 2)]
    [InlineData("game-test", 1)]
    public async Task Mismatched_current_evidence_never_reaches_transport(
        string sessionId, int revision)
    {
        var handler = new CapturingHandler(ValidResponse("Unused."));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));
        var request = Request();
        request = request with
        {
            Observation = Observation(request.Canon),
            Evidence = new[]
            {
                new ZeroEvidenceFact(
                    "position_fact", ZeroEvidenceScope.CurrentPosition,
                    "This fact belongs to another position.", "test", sessionId, revision),
            },
        };

        var reply = await client.GenerateAsync(request);

        Assert.False(reply.FromModel);
        Assert.StartsWith("llm-invalid:evidence:", reply.Source);
        Assert.Null(handler.Body);
        Assert.Throws<ZeroContractException>(() => ZeroChatClient.RequestJson(request));
    }

    [Fact]
    public async Task Unexpected_model_evidence_id_is_rejected_even_without_a_pose()
    {
        var handler = new CapturingHandler(
            ValidResponse("I am considering it.", evidenceId: "ui-999"));
        using var client = new ZeroChatClient(
            new LlmOptions("http://127.0.0.1:8080", "test-model"),
            new HttpClient(handler));

        var reply = await client.GenerateAsync(Request());

        Assert.False(reply.FromModel);
        Assert.Equal("llm-invalid", reply.Source);
    }

    [Fact]
    public void Teaching_contracts_expand_each_level_without_escalation()
    {
        var none = ZeroTeachingDisclosure.Contract(ZeroAssistanceLevel.None);
        Assert.True(none.Allows(ZeroTeachingInformation.Observation));
        Assert.False(none.Allows(ZeroTeachingInformation.GuidingQuestion));
        Assert.False(none.Allows(ZeroTeachingInformation.NamedSquare));
        Assert.False(none.Allows(ZeroTeachingInformation.TacticName));

        var directional = ZeroTeachingDisclosure.Contract(ZeroAssistanceLevel.DirectionalHint);
        Assert.True(directional.Allows(ZeroTeachingInformation.NamedSquare));
        Assert.False(directional.Allows(ZeroTeachingInformation.TacticName));
        Assert.False(directional.Allows(ZeroTeachingInformation.LegalMove));

        var tactical = ZeroTeachingDisclosure.Contract(ZeroAssistanceLevel.TacticalExplanation);
        Assert.True(tactical.Allows(ZeroTeachingInformation.TacticName));
        Assert.True(tactical.Allows(ZeroTeachingInformation.EvaluationNumber));
        Assert.False(tactical.Allows(ZeroTeachingInformation.LegalMove));

        var recommended = ZeroTeachingDisclosure.Contract(ZeroAssistanceLevel.RecommendedMove);
        Assert.True(recommended.Allows(ZeroTeachingInformation.LegalMove));
        Assert.False(recommended.Allows(ZeroTeachingInformation.PrincipalVariation));

        var full = ZeroTeachingDisclosure.Contract(ZeroAssistanceLevel.FullSolution);
        Assert.True(full.Allows(ZeroTeachingInformation.PrincipalVariation));
        Assert.True(full.Allows(ZeroTeachingInformation.CompleteSolution));
    }

    [Fact]
    public void Teaching_filter_removes_analysis_moves_and_lines_at_the_wrong_level()
    {
        var request = Request();
        var snapshot = Observation(request.Canon);

        var hidden = ZeroTeachingDisclosure.Filter(snapshot, ZeroAssistanceLevel.None);
        Assert.Null(hidden.Analysis);
        Assert.Null(hidden.Board.LegalUciMoves);
        var evaluationFact = new ZeroEvidenceFact(
            "position_evaluation",
            ZeroEvidenceScope.CurrentPosition,
            "Stockfish at depth 18 rates the position at +0.24 pawns for you.",
            "Stockfish:current-position",
            "game-test",
            2);
        var hiddenRequest = request with
        {
            Observation = snapshot,
            Evidence = new[] { evaluationFact },
        };
        var hiddenPrompt = ZeroChatClient.RequestJson(hiddenRequest);
        Assert.DoesNotContain("\"analysis\"", hiddenPrompt);
        Assert.DoesNotContain("\"legal_uci_moves\"", hiddenPrompt);
        Assert.DoesNotContain("g1f3", hiddenPrompt);
        Assert.DoesNotContain("position_evaluation", hiddenPrompt);
        Assert.DoesNotContain("position_evaluation", hiddenRequest.AvailableEvidenceIds);

        var tactical = ZeroTeachingDisclosure.Filter(
            snapshot,
            ZeroAssistanceLevel.TacticalExplanation);
        Assert.NotNull(tactical.Analysis);
        Assert.Empty(tactical.Analysis!.Candidates);
        Assert.Null(tactical.Board.LegalUciMoves);

        var recommended = ZeroTeachingDisclosure.Filter(
            snapshot,
            ZeroAssistanceLevel.RecommendedMove);
        var candidate = Assert.Single(recommended.Analysis!.Candidates);
        Assert.Single(candidate.PvUci);
        Assert.Equal(new[] { "g1f3" }, recommended.Board.LegalUciMoves);

        var full = ZeroTeachingDisclosure.Filter(
            snapshot,
            ZeroAssistanceLevel.FullSolution);
        Assert.Equal(2, full.Board.LegalUciMoves!.Count);
        Assert.Equal(2, full.Analysis!.Candidates[0].PvUci.Count);
    }

    [Fact]
    public void Teaching_authored_guidance_respects_the_supplied_level()
    {
        var hidden = ZeroTeachingAuthoring.Compose(
            ZeroAssistanceLevel.None,
            "Nf3",
            "+0.24",
            null);
        Assert.DoesNotContain("Nf3", hidden.Speech);
        Assert.DoesNotContain("0.24", hidden.Speech);

        var recommended = ZeroTeachingAuthoring.Compose(
            ZeroAssistanceLevel.RecommendedMove,
            "Nf3",
            "+0.24",
            null);
        Assert.Contains("Nf3", recommended.Speech);
        Assert.DoesNotContain("0.24", recommended.Speech);

        var full = ZeroTeachingAuthoring.Compose(
            ZeroAssistanceLevel.FullSolution,
            "Nf3",
            "+0.24",
            null,
            new ZeroAnalysisFacts(
                "Stockfish",
                "test",
                2,
                10,
                12,
                1_000,
                null,
                new[]
                {
                    new ZeroAnalysisCandidate(
                        1,
                        new ZeroScore(ScoreKind.Cp, 24, ChessSide.White, 24, null),
                        new[] { "g1f3", "g8f6" },
                        new[] { "Nf3", "Nf6" }),
                },
                "normal",
                Array.Empty<string>()));
        Assert.Contains("Nf3 Nf6", full.Speech);
    }

    [Fact]
    public async Task Live_stockfish_assessment_is_included_fresh_and_omitted_when_stale()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_ENGINES") != "1")
        {
            return;
        }

        var request = Request() with { AssistanceLevel = ZeroAssistanceLevel.TacticalExplanation };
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

    internal static ObservationSnapshot Observation(
        ZeroCanonFacts canon,
        IReadOnlyList<ZeroPoseOption>? availablePoses = null)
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
                availablePoses ?? Array.Empty<ZeroPoseOption>(),
                0,
                false,
                HintMode.None,
                CommentaryFrequency.Normal,
                "What is happening?"));
    }

    [Fact]
    public void Snapshot_accepts_current_observations_and_rejects_stale_ones()
    {
        var observation = new ZeroObservation(
            "obs_move_quality_2",
            ZeroObservationKind.MoveQuality,
            "game-test",
            2,
            "g1f3",
            ZeroObservationActor.Player,
            ChessSide.White,
            new[] { "position_evaluation" },
            "compatible test analyses",
            null,
            ZeroObservationStatus.Verified,
            new[] { ZeroSkillDimension.TacticalRecognition },
            new[] { "move_quality.good" },
            "A verified test move.",
            Array.Empty<string>(),
            "move_quality_2",
            ZeroOpportunityOutcome.Successful,
            false,
            "Nf3",
            2);
        var assessment = ZeroAssessmentBuilder.Build("game-test", 2, new[] { observation });
        var snapshot = Observation(Request().Canon) with
        {
            VerifiedObservations = new[] { observation },
            PlayerAssessment = assessment,
        };

        Assert.Empty(snapshot.Validate());

        var stale = snapshot with
        {
            VerifiedObservations = new[] { observation with { BoardRevision = 3 } },
        };
        Assert.Contains(stale.Validate(), error =>
            error.Contains("cannot be newer"));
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
        Assert.StartsWith("llm-invalid:", line.Source);
        Assert.Contains("canon-phase", line.Source);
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

    [Fact]
    public void Audible_facts_exclude_information_zero_does_not_know()
    {
        var request = Request();
        var unknown = new ZeroLoreFact("unknown-fact", "Secret text", false, true);
        request = request with { Disclosure = request.Disclosure with { AudibleFacts = new[] { unknown } } };
        Assert.Empty(request.AudibleFacts);
        Assert.DoesNotContain("Secret text", ZeroChatClient.RequestJson(request));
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
                "Zero",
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

    private static string ValidResponse(
        string speech, string? poseId = "thinking", string evidenceId = "ui-none") =>
        Envelope(JsonSerializer.Serialize(new
        {
            beats = new[]
            {
                new { say = speech, pose_id = poseId },
            },
            evidence_ids = new[] { evidenceId },
            topic = "player_question",
            expression = "neutral",
            delivery = "calm",
        }));

    private static string Envelope(string content) =>
        JsonSerializer.Serialize(new
        {
            choices = new[]
            {
                new
                {
                    message = new { content },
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

    private sealed class SequenceHandler(params string[] responses) : HttpMessageHandler
    {
        private int _index;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responses[_index++]),
            });
    }
}
