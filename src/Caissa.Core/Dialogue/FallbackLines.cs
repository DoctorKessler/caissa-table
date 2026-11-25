namespace Caissa.Core.Dialogue;

/// <summary>
/// Fact-safe lines used when the LLM is absent, slow or malformed. They never claim a
/// tactic, a rating or a move quality, so the game stays truthful without the model.
/// </summary>
public static class FallbackLines
{
    private static readonly string[] Capture =
    {
        "There goes another one. [chuckle] Mine, obviously.",
        "Material is such a comforting thing to own.",
        "I did need that piece more than you did.",
    };

    private static readonly string[] Check =
    {
        "Mind your king. [chuckle]",
        "That is not a suggestion.",
        "You may want to deal with that.",
    };

    private static readonly string[] Losing =
    {
        "Enjoy it while it lasts.",
        "A temporary arrangement.",
        "I have been worse. Not often.",
    };

    private static readonly string[] Winning =
    {
        "Do keep trying.",
        "You are making this easy.",
        "I expected more resistance.",
    };

    private static readonly string[] Neutral =
    {
        "Mm. Noted.",
        "We shall see.",
        "An interesting choice.",
        "Your move.",
    };

    private static readonly string[] Victory =
    {
        "As expected. [chuckle]",
        "Good game. Mostly.",
        "That was never really in doubt.",
    };

    private static readonly string[] Defeat =
    {
        "Fine. You earned that one.",
        "Well. That was unpleasant.",
        "I will remember this.",
    };

    private static readonly string[] Draw =
    {
        "A draw. How diplomatic.",
        "Neither of us deserved more.",
        "We will call that unfinished business.",
    };

    /// <summary>Pick a line appropriate to <paramref name="facts"/> and the given reason.</summary>
    public static DialogueLine For(DialogueFacts facts, string source)
    {
        if (facts.Result is not null)
        {
            if (facts.Result == "1/2-1/2")
            {
                return Line(Draw, "neutral", "dry", source);
            }

            // Result is written from White's side; the caller states whether the bot lost
            // by sending a negative material trend only for real events. Use the phase:
            // "gameover-win"/"gameover-loss" is set by the director.
            if (facts.Phase == "gameover-win")
            {
                return Line(Victory, "pleased", "smug", source);
            }

            return Line(Defeat, "frustrated", "quiet", source);
        }

        if (facts.BotInCheck)
        {
            return Line(Check, "annoyed", "heated", source);
        }

        if (facts.CapturedPiece is not null)
        {
            return Line(Capture, "pleased", "smug", source);
        }

        if (facts.MaterialBalanceBotMinusPlayerPawns <= -3)
        {
            return Line(Losing, "frustrated", "dry", source);
        }

        if (facts.MaterialBalanceBotMinusPlayerPawns >= 3)
        {
            return Line(Winning, "confident", "smug", source);
        }

        if (facts.Ply <= 1)
        {
            return new DialogueLine(
                "Let us begin. Try to make it interesting.",
                "confident",
                "calm",
                source,
                false);
        }

        return Line(Neutral, "neutral", "dry", source);
    }

    private static DialogueLine Line(string[] pool, string expression, string delivery, string source)
    {
        var speech = pool[Random.Shared.Next(pool.Length)];
        return new DialogueLine(speech, expression, delivery, source, false);
    }
}
