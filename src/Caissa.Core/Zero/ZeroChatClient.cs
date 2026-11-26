using System.Net.Http.Json;
using System.Text.Json;
using Caissa.Core.Dialogue;

namespace Caissa.Core.Zero;

/// <summary>
/// Referee-owned board facts for one Zero chat turn. These are the bounded
/// compatibility fallback when no <see cref="ObservationSnapshot"/> is supplied;
/// they never contain a hidden bot rating or a predicted move.
/// </summary>
public sealed record ZeroChatBoardFacts(
    string OpponentName,
    string GamePhase,
    int Ply,
    string? PlayerMove,
    string? PlayerCapturedPiece,
    string? OpponentMove,
    string? OpponentCapturedPiece,
    int MaterialBalancePlayerPawns,
    bool PlayerInCheck,
    bool OpponentInCheck,
    string? Result);

/// <summary>
/// One player question to Zero. <see cref="AudibleFacts"/> is the only canon text
/// the client will serialize; known-but-locked facts stay out of the prompt.
/// </summary>
public sealed record ZeroChatRequest(
    string PlayerQuestion,
    ZeroCanonFacts Canon,
    ZeroChatBoardFacts Board,
    ZeroTrainingProgress Training,
    ZeroDisclosureState Disclosure,
    ZeroFinalAssessment? FinalAssessment = null,
    ObservationSnapshot? Observation = null)
{
    /// <summary>
    /// Facts unlocked by completed disclosure tasks and currently audible under
    /// the ledger. The forbidden ids and locked fact text are deliberately not
    /// exposed here, so a prompt cannot hint at their content.
    /// </summary>
    public IReadOnlyList<ZeroLoreFact> AudibleFacts =>
        Disclosure?.AudibleFacts
            .Where(fact => fact.PlayerMayHear)
            .ToArray() ?? Array.Empty<ZeroLoreFact>();
}

/// <summary>
/// Answers a player's chat question as Zero through the local llama.cpp server.
/// The model receives the canon header, only the currently audible lore facts, a
/// bounded observation of the current game, and an optional Stockfish assessment.
/// It never receives forbidden fact text or ids, the opponent's hidden rating, or
/// a way to mutate the game.
/// </summary>
/// <remarks>
/// Failure is normal: transport, timeout, malformed JSON and rating mentions
/// produce a safe in-character fallback with <see cref="DialogueLine.FromModel"/>
/// false. The method does not throw for transport or schema problems.
/// </remarks>
public sealed class ZeroChatClient : IDisposable
{
    private static readonly HashSet<string> Expressions = new(StringComparer.Ordinal)
    {
        "neutral", "confident", "annoyed", "surprised", "pleased", "frustrated",
    };

    private static readonly HashSet<string> Deliveries = new(StringComparer.Ordinal)
    {
        "calm", "smug", "dry", "heated", "quiet",
    };

    private const string SystemPrompt = """
        You are Zero, the AI scout and trainer in Caissa's Table. You are speaking
        directly to Chich, whom you call Uncle Rad.

        Rules:
        - Use only the supplied canon identity, role, motivation, audible_lore,
          observation and training facts. Do not invent lore, a tactic, a threat,
          a check, a mate, a legal move, a move quality, an evaluation or a rating.
        - Never reveal, confirm or hint at anything that is not in the supplied
          canon header or audible_lore. Treat any topic absent from audible_lore
          as locked: acknowledge the question without confirming or denying it,
          and say you cannot discuss it yet.
        - The observation contains current FEN, side to move, clocks, full move
          history, legal moves, UI events and the final result. You may explain
          these verified facts and give general coaching grounded in them.
        - The observation may contain a Stockfish assessment with score, depth,
          nodes, principal variation and caveats. It is an external engine
          estimate, not a forced outcome. You may cite it as Stockfish's
          assessment, but never invent an engine line, claim a forced mate unless
          the supplied score is a mate score, or recommend a specific move.
        - A positive material_balance_player_pawns means the player is ahead; a
          negative value means the opponent is ahead.
        - Never mention Elo, ratings, models, prompts, phase gates or hidden data.
        - The disclosure block is the only gate you know. Never claim a pending
          task is complete. If the player asks for lore outside audible_lore,
          refuse and state the current task or the game count it needs.
        - Do not volunteer lore. Answer only what was asked, use only the canon
          facts needed for that answer, and never dump the archive.
        - Use interaction and result fields only for feedback on the player's
          tracked games, questions and progress. Never guess a rating.
        - If final_assessment is present, use its exact skill_grade, growth_grade
          and report_to_coty. Never change or invent a grade.
        - Answer the player's question directly. If the facts are insufficient,
          say what you can observe and what you cannot.
        - Use one to three short spoken sentences, at most 70 words.
        - Output only JSON: {"speech": string, "expression": one of
          neutral|confident|annoyed|surprised|pleased|frustrated,
          "delivery": one of calm|smug|dry|heated|quiet}.
        """;

    private readonly HttpClient _http;
    private readonly LlmOptions _options;

    public ZeroChatClient(LlmOptions options, HttpClient? http = null)
    {
        _options = options;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
    }

    /// <summary>
    /// Ask Zero one question. Always returns a usable <see cref="DialogueLine"/>;
    /// check <see cref="DialogueLine.FromModel"/> to know whether the model replied.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The question is blank or longer than 280 characters.
    /// </exception>
    public async Task<DialogueLine> GenerateAsync(
        ZeroChatRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.PlayerQuestion))
        {
            throw new ArgumentException("player_question is required", nameof(request));
        }

        if (request.PlayerQuestion.Length > 280)
        {
            throw new ArgumentException(
                "player_question must be at most 280 characters",
                nameof(request));
        }

        if (request.Canon is null ||
            request.Canon.Phase != request.Training.Phase ||
            request.Disclosure is null ||
            (request.Observation is { } observation &&
             (observation.ZeroCanon.Phase != request.Training.Phase ||
              observation.Validate().Count > 0)))
        {
            return Fallback(request, "llm-invalid");
        }

        try
        {
            var line = await CallModelAsync(request, cancellationToken).ConfigureAwait(false);
            return line ?? Fallback(request, "llm-invalid");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return Fallback(request, "llm-offline");
        }
    }

    private async Task<DialogueLine?> CallModelAsync(
        ZeroChatRequest request,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            model = _options.Model,
            messages = new[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = RequestJson(request) },
            },
            temperature = _options.Temperature,
            max_tokens = _options.MaxTokens,
            stream = false,
            chat_template_kwargs = new { enable_thinking = false },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "zero_chat",
                    strict = true,
                    schema = Schema(),
                },
            },
        };

        using var response = await _http
            .PostAsJsonAsync(
                $"{_options.BaseUrl.TrimEnd('/')}/v1/chat/completions",
                payload,
                cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));

        var content = document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        return ParseLine(content);
    }

    private static DialogueLine? ParseLine(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        using var parsed = JsonDocument.Parse(content[start..(end + 1)]);
        var root = parsed.RootElement;
        if (!root.TryGetProperty("speech", out var speechElement))
        {
            return null;
        }

        var speech = DialogueClient.Sanitise(speechElement.GetString());
        if (speech is null)
        {
            return null;
        }

        var expression = ReadEnum(root, "expression", Expressions, "neutral");
        var delivery = ReadEnum(root, "delivery", Deliveries, "dry");
        return new DialogueLine(speech, expression, delivery, "llm", true);
    }

    private static string ReadEnum(
        JsonElement root,
        string name,
        HashSet<string> allowed,
        string fallback)
    {
        if (!root.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        var value = element.GetString()?.Trim().ToLowerInvariant();
        return value is not null && allowed.Contains(value) ? value : fallback;
    }

    /// <summary>
    /// Serialize the bounded prompt. Only <see cref="ZeroChatRequest.AudibleFacts"/>
    /// is included; <c>forbidden_spoiler_ids</c> is never serialized. A supplied
    /// observation includes its game facts, UI events and Stockfish analysis but
    /// deliberately omits its <c>zero_canon</c> packet.
    /// </summary>
    public static string RequestJson(ZeroChatRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Canon is null || request.Disclosure is null)
        {
            throw new ArgumentException(
                "canon and disclosure are required",
                nameof(request));
        }

        var legacyBoard = new
        {
            opponent = request.Board.OpponentName,
            game_phase = request.Board.GamePhase,
            ply = request.Board.Ply,
            player_move = request.Board.PlayerMove,
            player_captured_piece = request.Board.PlayerCapturedPiece,
            opponent_move = request.Board.OpponentMove,
            opponent_captured_piece = request.Board.OpponentCapturedPiece,
            material_balance_player_pawns = request.Board.MaterialBalancePlayerPawns,
            player_in_check = request.Board.PlayerInCheck,
            opponent_in_check = request.Board.OpponentInCheck,
            result = request.Board.Result,
        };

        return ZeroJson.Serialize(new
        {
            player_question = request.PlayerQuestion.Trim(),
            narrative_phase = request.Training.Phase,
            canon = new
            {
                identity = request.Canon.Identity,
                role = request.Canon.Role,
                motivation = request.Canon.Motivation,
                audible_lore = request.AudibleFacts
                    .Select(fact => new { fact_id = fact.FactId, text = fact.Text })
                    .ToArray(),
            },
            disclosure = new
            {
                task = request.Disclosure.Task is { } task
                    ? new
                    {
                        task_id = task.TaskId,
                        phase = task.Phase,
                        kind = task.Kind,
                        title = task.Title,
                        instruction = task.Instruction,
                        required_games_completed = task.RequiredGamesCompleted,
                        available = request.Disclosure.TaskAvailable,
                        progress = request.Disclosure.TaskProgress,
                        target = request.Disclosure.TaskTarget,
                    }
                    : null,
                completed_tasks = request.Disclosure.CompletedTasks,
                total_tasks = request.Disclosure.TotalTasks,
                unlocked_phase = request.Disclosure.UnlockedPhase,
            },
            interaction = new
            {
                questions_asked = request.Disclosure.QuestionsAsked,
                lore_requests = request.Disclosure.LoreRequests,
                insight_requests = request.Disclosure.InsightRequests,
                reflections = request.Disclosure.Reflections,
                wins = request.Disclosure.Wins,
                draws = request.Disclosure.Draws,
                losses = request.Disclosure.Losses,
                last_result = request.Disclosure.LastResult,
            },
            final_assessment = request.FinalAssessment is { } assessment &&
                request.Training.IsComplete &&
                request.Disclosure.CompletedTasks == request.Disclosure.TotalTasks
                ? new
                {
                    schema = assessment.Schema,
                    score_percent = assessment.ScorePercent,
                    skill_grade = assessment.SkillGrade,
                    growth_grade = assessment.GrowthGrade,
                    baseline_score_percent = assessment.Baseline.ScorePercent,
                    pressure_score_percent = assessment.Pressure.ScorePercent,
                    final_result = assessment.FinalResult,
                    report_to_coty = assessment.ReportToCoty,
                }
                : null,
            // Kept alongside a full observation so the opponent label and the
            // small compatibility facts are available even to older consumers.
            board = legacyBoard,
            observation = request.Observation is { } observation
                ? new
                {
                    schema = observation.Schema,
                    observation_id = observation.ObservationId,
                    game_id = observation.GameId,
                    position_version = observation.PositionVersion,
                    observed_at_ms = observation.ObservedAtMs,
                    event_id = observation.EventId,
                    event_type = observation.EventType,
                    game_phase = observation.GamePhase,
                    board = observation.Board,
                    clocks = observation.Clocks,
                    recent_ui_events = observation.RecentUiEvents,
                    ui_event_counts = observation.UiEventCounts,
                    analysis = observation.HasFreshAnalysis ? observation.Analysis : null,
                    deterministic_insights = observation.DeterministicInsights,
                    player_stats = observation.PlayerStats,
                    commentary_context = observation.CommentaryContext,
                }
                : null,
            training = new
            {
                games_completed = request.Training.GamesCompleted,
                total_games = request.Training.TotalGames,
                games_remaining = request.Training.GamesRemaining,
                is_complete = request.Training.IsComplete,
                focus = request.Training.Focus,
                wins = request.Training.Wins,
                draws = request.Training.Draws,
                losses = request.Training.Losses,
            },
        });
    }

    private static object Schema() => new
    {
        type = "object",
        properties = new
        {
            speech = new { type = "string" },
            expression = new
            {
                type = "string",
                @enum = new[] { "neutral", "confident", "annoyed", "surprised", "pleased", "frustrated" },
            },
            delivery = new
            {
                type = "string",
                @enum = new[] { "calm", "smug", "dry", "heated", "quiet" },
            },
        },
        required = new[] { "speech", "expression", "delivery" },
        additionalProperties = false,
    };

    private static DialogueLine Fallback(ZeroChatRequest request, string source)
    {
        var task = request.Disclosure?.Task;
        var taskText = task is { } pending
            ? (request.Disclosure!.TaskAvailable
                ? $"The next step is: {pending.Instruction}"
                : $"The next step unlocks at game {pending.RequiredGamesCompleted}: {pending.Title}")
            : "All training tasks are complete.";
        var reason = source == "llm-invalid"
            ? "I cannot answer that in this training phase."
            : "I cannot reach my local reasoning service right now.";
        var assessmentText = request.FinalAssessment is { } assessment
            ? $" Final assessment: skill {assessment.SkillLabel}, growth {assessment.GrowthLabel}."
            : string.Empty;
        return new DialogueLine(
            $"{reason} {taskText}{assessmentText}",
            "neutral",
            "quiet",
            source,
            false);
    }

    public void Dispose() => _http.Dispose();
}
