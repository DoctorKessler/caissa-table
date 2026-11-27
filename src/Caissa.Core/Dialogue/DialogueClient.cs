using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Caissa.Core.Dialogue;

/// <summary>
/// Generates one short in-character line from referee facts through a local
/// llama.cpp server. The model never chooses moves and never writes game state.
/// </summary>
/// <remarks>
/// Failure is normal: if the server is down, slow or returns unusable JSON, a
/// fact-safe fallback line is returned with <see cref="DialogueLine.FromModel"/> false.
/// No exception escapes for transport or schema problems.
/// </remarks>
public sealed class DialogueClient : IDisposable
{
    private static readonly HashSet<string> Expressions = new(StringComparer.Ordinal)
    {
        "neutral", "confident", "annoyed", "surprised", "pleased", "frustrated",
    };

    private static readonly HashSet<string> Deliveries = new(StringComparer.Ordinal)
    {
        "calm", "smug", "dry", "heated", "quiet",
    };

    private static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "[laugh]", "[chuckle]", "[sigh]", "[gasp]", "[cough]", "[sniff]",
    };

    private static readonly Regex TagPattern = new(@"\[[^\]]*\]", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    // Whole words only: "below" and "development" contain "elo" but reveal nothing.
    private static readonly Regex RatingReveal = new(
        @"\b(?:elo|ratings?)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly HttpClient _http;
    private readonly LlmOptions _options;

    public DialogueClient(LlmOptions options, HttpClient? http = null)
    {
        _options = options;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
    }

    /// <summary>
    /// True only when the llama.cpp server returns its JSON health status.
    /// A bare HTTP 200 without <c>status: ok</c> or <c>status: no slot available</c>
    /// is not ready. Transport and malformed-response errors return false.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// The caller canceled <paramref name="cancellationToken"/>.
    /// </exception>
    public Task<bool> IsReadyAsync(CancellationToken cancellationToken = default) =>
        LlamaHealth.IsHealthyAsync(_http, _options.BaseUrl, cancellationToken);

    /// <summary>
    /// Ask the character for one line. Always returns a usable <see cref="DialogueLine"/>;
    /// check <see cref="DialogueLine.FromModel"/> to know whether the model replied.
    /// </summary>
    public async Task<DialogueLine> GenerateAsync(
        DialogueFacts facts,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var line = await CallModelAsync(facts, cancellationToken).ConfigureAwait(false);
            if (line is not null)
            {
                return line;
            }

            return FallbackLines.For(facts, "llm-invalid");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return FallbackLines.For(facts, "llm-offline");
        }
    }

    private async Task<DialogueLine?> CallModelAsync(
        DialogueFacts facts,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            model = _options.Model,
            messages = new[]
            {
                new { role = "system", content = SystemPrompt(facts) },
                new { role = "user", content = FactsJson(facts) },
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
                    name = "chess_dialogue",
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

        var speech = Sanitise(speechElement.GetString());
        if (speech is null)
        {
            return null;
        }

        var expression = ReadEnum(root, "expression", Expressions, "neutral");
        var delivery = ReadEnum(root, "delivery", Deliveries, "dry");
        return new DialogueLine(speech, expression, delivery, "llm", true);
    }

    /// <summary>
    /// Normalise a model line: collapse whitespace, keep only approved paralinguistic
    /// tags, cap length and reject any rating reveal. Returns null when unusable.
    /// </summary>
    public static string? Sanitise(string? raw, int maxCharacters = 280)
    {
        if (maxCharacters <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCharacters));
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim().Trim('"', '\'', '*').Replace("**", string.Empty);
        text = TagPattern.Replace(text, match =>
            AllowedTags.Contains(match.Value.ToLowerInvariant()) ? match.Value.ToLowerInvariant() : string.Empty);
        text = text.Replace("*", string.Empty).Replace("`", string.Empty);
        text = Whitespace.Replace(text, " ").Trim();

        if (text.Length == 0 || text.Length > maxCharacters)
        {
            return null;
        }

        if (RatingReveal.IsMatch(text))
        {
            return null;
        }

        return text;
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

    private static string SystemPrompt(DialogueFacts facts) =>
        $$"""
        You are {{facts.OpponentName}}, a chess opponent in a private game.
        Manner: {{facts.OpponentStyle}}
        Rules:
        - Reply with one or two short spoken sentences, at most 30 words.
        - Use only the factual fields in the user message. Never invent a tactic,
          a threat, a checkmate, a move quality or a numeric rating.
        - Never mention Elo, ratings, engines, models or prompts.
        - You may use one of these tags if it fits: [laugh] [chuckle] [sigh] [gasp].
        - If the facts are thin, be vague and in character rather than specific.
        - Output only JSON: {"speech": string, "expression": one of
          neutral|confident|annoyed|surprised|pleased|frustrated,
          "delivery": one of calm|smug|dry|heated|quiet}.
        """;

    private static string FactsJson(DialogueFacts facts) =>
        JsonSerializer.Serialize(new
        {
            opponent = facts.OpponentName,
            phase = facts.Phase,
            player_move = facts.PlayerMove,
            your_move = facts.BotMove,
            captured_piece = facts.CapturedPiece,
            material_balance_bot_minus_player_pawns =
                facts.MaterialBalanceBotMinusPlayerPawns,
            your_king_in_check = facts.BotInCheck,
            player_king_in_check = facts.PlayerInCheck,
            result = facts.Result,
            player_said = facts.PlayerMessage,
            ply = facts.Ply,
        });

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

    public void Dispose() => _http.Dispose();
}
