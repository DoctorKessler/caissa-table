namespace Caissa.Core.Dialogue;

/// <summary>
/// Everything a character is allowed to know when it speaks. These are referee facts
/// only: no engine evaluation, no Stockfish oracle, no hidden rating, no invented tactic.
/// </summary>
/// <param name="MaterialBalanceBotMinusPlayerPawns">
/// Material count from the bot's point of view, in pawns. Positive means the bot is ahead.
/// </param>
public sealed record DialogueFacts(
    string OpponentName,
    string OpponentStyle,
    string Phase,
    string? PlayerMove,
    string? BotMove,
    string? CapturedPiece,
    int MaterialBalanceBotMinusPlayerPawns,
    bool BotInCheck,
    bool PlayerInCheck,
    string? Result,
    string? PlayerMessage,
    int Ply);

/// <summary>
/// A validated, short reply plus the animation enums Godot may apply. <see cref="Source"/>
/// is <c>llm</c> when the model produced it, otherwise the fallback reason.
/// <see cref="PoseId"/> is set only for Zero replies whose model-selected
/// semantic pose matched the registry-backed available set.
/// </summary>
public sealed record DialogueLine(
    string Speech,
    string Expression,
    string Delivery,
    string Source,
    bool FromModel,
    string? PoseId = null);

/// <summary>Client options for a llama.cpp OpenAI-compatible server on loopback.</summary>
public sealed record LlmOptions(
    string BaseUrl,
    string Model,
    int MaxTokens = 80,
    double Temperature = 0.8,
    int TimeoutSeconds = 25)
{
    public static LlmOptions Default { get; } =
        new("http://127.0.0.1:8080", "qwen3.5-4b");
}
