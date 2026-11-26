using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>How the player earns the next layer of Zero's disclosure.</summary>
public enum ZeroDisclosureTaskKind
{
    /// <summary>The player tells Zero something about their play or experience.</summary>
    Reflection,

    /// <summary>The player asks Zero for a post-game insight.</summary>
    Insight,
}

/// <summary>
/// One authored, game-owned task in the training arc. Tasks are scheduling and
/// disclosure policy, not canon: the task text is not a lore fact and never
/// changes the ledger.
/// </summary>
/// <param name="RequiredGamesCompleted">
/// The minimum completed-game count before this task can be completed. A game is
/// recorded only after the match archive exists.
/// </param>
public sealed record ZeroDisclosureTask(
    string TaskId,
    int Order,
    NarrativePhase Phase,
    ZeroDisclosureTaskKind Kind,
    int RequiredGamesCompleted,
    string Title,
    string Instruction);

/// <summary>
/// The fixed task track for the 30-game iteration. The player must complete each
/// task in order. A completed task unlocks the lore whose player gate is at or
/// before that task's phase; the next task is then shown and remains locked until
/// its game threshold is reached.
/// </summary>
public static class ZeroDisclosureTrack
{
    private static readonly ZeroDisclosureTask[] TaskList =
    {
        new(
            "contact-confide",
            0,
            NarrativePhase.Contact,
            ZeroDisclosureTaskKind.Reflection,
            0,
            "Tell me why you play",
            "Tell me in a sentence or two why chess matters to you."),
        new(
            "baseline-notice",
            1,
            NarrativePhase.Baseline,
            ZeroDisclosureTaskKind.Reflection,
            2,
            "Finish another game",
            "Finish one more game, then tell me one thing you noticed about your play."),
        new(
            "coaching-insight",
            2,
            NarrativePhase.Coaching,
            ZeroDisclosureTaskKind.Insight,
            7,
            "Ask for a lesson",
            "Finish one more game, then ask me for one insight about it."),
        new(
            "pressure-notice",
            3,
            NarrativePhase.Pressure,
            ZeroDisclosureTaskKind.Reflection,
            22,
            "Hold the line",
            "Finish one more game, then tell me what you noticed under pressure."),
        new(
            "final-assessment",
            4,
            NarrativePhase.FinalAssessment,
            ZeroDisclosureTaskKind.Insight,
            30,
            "Ask for the assessment",
            "Ask me for your final assessment and what I can tell you about the world."),
    };

    /// <summary>Every task in order.</summary>
    public static IReadOnlyList<ZeroDisclosureTask> Tasks { get; } =
        Array.AsReadOnly(TaskList);

    /// <summary>The number of tasks in the iteration.</summary>
    public static int TotalTasks => TaskList.Length;

    /// <summary>
    /// The next pending task, or null when all five are complete. The caller
    /// checks <see cref="ZeroDisclosureState.TaskAvailable"/> before expecting it.
    /// </summary>
    public static ZeroDisclosureTask? ForIndex(int completedTasks) =>
        completedTasks >= 0 && completedTasks < TaskList.Length
            ? TaskList[completedTasks]
            : null;

    /// <summary>
    /// The last phase whose lore is unlocked by <paramref name="completedTasks"/>
    /// completed tasks. Null means no lore tier is open yet.
    /// </summary>
    public static NarrativePhase? UnlockedPhase(int completedTasks)
    {
        if (completedTasks <= 0)
        {
            return null;
        }

        var index = Math.Min(completedTasks, TaskList.Length) - 1;
        return TaskList[index].Phase;
    }

    /// <summary>
    /// How many tasks are reachable at a given game count. A save cannot have
    /// completed more tasks than this, even if its counters were corrupted.
    /// </summary>
    public static int EligibleTaskCount(int gamesCompleted) =>
        TaskList.Count(task => task.RequiredGamesCompleted <= gamesCompleted);
}

/// <summary>How the player's request is classified for interaction tracking.</summary>
public enum ZeroChatIntent
{
    Other,
    Lore,
    Insight,
}

/// <summary>
/// Deterministic keyword classification for interaction counters. It never
/// decides what lore is safe to reveal; it only labels a request so the backend
/// can track lore questions, insight requests and task progress.
/// </summary>
public static class ZeroChatIntentClassifier
{
    private static readonly HashSet<string> LoreWords = new(StringComparer.Ordinal)
    {
        "zero", "coty", "chich", "accord", "cosmic", "weave", "world", "worlds",
        "future", "timeline", "universe", "reality", "realities",
        "tournament", "story", "lore", "secret", "mission", "chosen", "past",
        "architect", "prophylaxis", "sacrifice", "endings",
    };

    private static readonly HashSet<string> InsightWords = new(StringComparer.Ordinal)
    {
        "move", "moves", "position", "advice", "insight", "improve", "improvement",
        "mistake", "tactic", "strategy", "play", "progress", "skill", "feedback",
        "material", "check", "opening", "middlegame", "endgame", "blunder",
        "analysis", "win", "loss", "draw", "game", "games", "rating",
        "doing", "better", "weakness", "strength", "focus", "practice",
        "training", "assessment",
    };

    private static readonly HashSet<string> Interrogatives = new(StringComparer.Ordinal)
    {
        "what", "why", "how", "who", "whom", "whose", "when", "where", "which",
        "can", "could", "do", "does", "did", "is", "are", "was", "were", "will",
        "would", "should", "tell", "explain", "show",
    };

    private static readonly Regex WordPattern = new(
        "[a-z']+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Classify one question for tracking only.</summary>
    public static ZeroChatIntent Classify(string? question)
    {
        var words = Words(question);

        // An insight request often addresses Zero by name. Let the gameplay
        // words decide first; lore words decide only when no insight term exists.
        if (words.Any(InsightWords.Contains))
        {
            return ZeroChatIntent.Insight;
        }

        if (words.Any(LoreWords.Contains))
        {
            return ZeroChatIntent.Lore;
        }

        return ZeroChatIntent.Other;
    }

    /// <summary>
    /// True when a player message reads as a reflection rather than a question or
    /// a terse command. This is intentionally conservative: 20+ characters, at
    /// least four words, no terminal question mark, no interrogative opener.
    /// </summary>
    public static bool LooksLikeReflection(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Length < 20 || trimmed.EndsWith('?'))
        {
            return false;
        }

        var words = Words(trimmed);
        if (words.Length < 4 || Interrogatives.Contains(words[0]))
        {
            return false;
        }

        return true;
    }

    private static string[] Words(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        return WordPattern
            .Matches(text.ToLowerInvariant())
            .Select(match => match.Value)
            .ToArray();
    }
}

/// <summary>
/// One read-only disclosure view for the chat and UI. It contains only audible
/// facts, never locked fact text or forbidden ids.
/// </summary>
public sealed record ZeroDisclosureState(
    ZeroDisclosureTask? Task,
    bool TaskAvailable,
    int TaskProgress,
    int TaskTarget,
    int CompletedTasks,
    int TotalTasks,
    NarrativePhase? UnlockedPhase,
    IReadOnlyList<ZeroLoreFact> AudibleFacts,
    int QuestionsAsked,
    int LoreRequests,
    int InsightRequests,
    int Reflections,
    int Wins,
    int Draws,
    int Losses,
    ZeroPlayerResult LastResult);

/// <summary>Player result from the referee's point of view.</summary>
public enum ZeroPlayerResult
{
    Unknown,
    Win,
    Draw,
    Loss,
}
