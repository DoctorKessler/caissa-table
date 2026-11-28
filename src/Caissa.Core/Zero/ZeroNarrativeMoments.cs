namespace Caissa.Core.Zero;

/// <summary>Chooses short authored story moments from persisted training progress.</summary>
public static class ZeroNarrativeMoments
{
    /// <summary>Choose a return greeting from the current story phase and elapsed absence; negative durations are treated as brief.</summary>
    public static string ReturnGreeting(NarrativePhase phase, TimeSpan absence, bool resumingMatch = true)
    {
        var longBreak = absence >= TimeSpan.FromDays(7);
        if (!resumingMatch)
        {
            return phase switch
            {
                NarrativePhase.Contact or NarrativePhase.Baseline => longBreak
                    ? "Uncle Rad! It's good to see you again. Ready for another game?"
                    : "Welcome back, Uncle Rad. Shall we play another?",
                NarrativePhase.Coaching => longBreak
                    ? "Welcome back. We've had time to think; let's see what we can learn next."
                    : "There you are, Uncle Rad. Ready to continue our work?",
                NarrativePhase.Pressure => longBreak
                    ? "I'm glad you came back, Uncle Rad. Whatever comes next, we'll face it together."
                    : "Welcome back. I'm still here, Uncle Rad. Let's take the next step.",
                _ => "Welcome back, Uncle Rad. There's still more for us to discuss.",
            };
        }
        return phase switch
        {
            NarrativePhase.Contact or NarrativePhase.Baseline => longBreak
                ? "Uncle Rad! It's good to see you again. Our game is just where we left it."
                : "There you are, Uncle Rad. Shall we pick up where we left off?",
            NarrativePhase.Coaching => longBreak
                ? "Welcome back, Uncle Rad. We've both had time to think; let's see where we were."
                : "Welcome back. I kept our place; let's take another look together.",
            NarrativePhase.Pressure => longBreak
                ? "I wasn't sure when you'd return. I'm glad you did, Uncle Rad. We'll face the next move together."
                : "There you are. Take your time, Uncle Rad. I'm still here.",
            NarrativePhase.FinalAssessment => longBreak
                ? "You came back. Whatever comes after this, I'm glad we still have this table."
                : "Welcome back, Uncle Rad. There's still more for us to discuss.",
            _ => "Welcome back, Uncle Rad. Shall we continue?",
        };
    }

    /// <summary>
    /// Return a musing or conversation invitation after a newly recorded game.
    /// Returns null for unrecorded games and ordinary counts. Does not mutate state.
    /// </summary>
    public static string? AfterGame(ZeroNarrativeSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.Recorded) return null;
        bool Has(string id) => snapshot.Disclosure?.AudibleFacts.Any(
            fact => fact.FactId == id && fact.ZeroKnows && fact.PlayerMayHear) == true;
        var prompt = snapshot.Disclosure is { TaskAvailable: true, Task: { } task }
            ? $" {task.Instruction}" : string.Empty;
        return snapshot.Progress.GamesCompleted switch
        {
            1 => "One game in. A score can tell us what happened; it can't tell us everything you saw." + prompt,
            2 => "Two games give us a little more to talk about." + prompt,
            6 => "We've got a starting picture now. Let's see what happens when we build on it." + prompt,
            7 => "You've given me more to work with than a box score, Uncle Rad." + prompt,
            12 when Has("rad-002") => "I wonder if a good punk song and a good chess move have something in common: knowing exactly when to break the pattern.",
            18 when Has("rad-005") => "Batman does prepare for everything, doesn't he? I suspect you'd still find a way to surprise him.",
            21 => "The next stretch is about finding your footing when the easy answers aren't there. I'll be here." + prompt,
            22 => "We've reached the part where I want to hear how it felt from your side." + prompt,
            26 when Has("rad-006") => "Coty's your best friend. His trust in you means a great deal to me, too.",
            30 => null,
            _ => snapshot.Disclosure is { TaskAvailable: true, Task: { } available } &&
                 snapshot.Progress.GamesCompleted == available.RequiredGamesCompleted
                ? available.Instruction : null,
        };
    }

    /// <summary>Return a lore beat only when its specific fact is in the audible disclosure set.</summary>
    public static string? AfterDisclosure(ZeroDisclosureState disclosure)
    {
        ArgumentNullException.ThrowIfNull(disclosure);
        bool Has(string id) => disclosure.AudibleFacts.Any(fact => fact.FactId == id && fact.ZeroKnows && fact.PlayerMayHear);
        return disclosure.CompletedTasks switch
        {
            1 when Has("coty-001") => "Coty made me. I'm glad we're finally talking like this, Uncle Rad.",
            _ => null,
        };
    }

    /// <summary>
    /// Answer a recognizable lore topic using only matching audible facts. Returns
    /// null for unknown topics or locked facts; it never changes disclosure.
    /// </summary>
    public static string? AnswerLoreQuestion(string? question, IReadOnlyList<ZeroLoreFact> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var words = System.Text.RegularExpressions.Regex.Matches(
                question?.ToLowerInvariant() ?? string.Empty, "[a-z0-9]+")
            .Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
        bool Says(params string[] terms) => terms.Any(words.Contains);
        bool Has(string id) => facts.Any(fact => fact.FactId == id && fact.ZeroKnows && fact.PlayerMayHear);
        if (NicknameOriginAnswer(question, facts) is { } nickname) return nickname;
        if (Says("coty", "creator", "created") && Has("coty-001") && Has("chich-002"))
            return "Coty created me. You've known me through him for a while; I'm rather glad we can talk face to face.";
        return null;
    }

    /// <summary>Answer an explicit nickname-origin question only when its owner-supplied fact is audible.</summary>
    public static string? NicknameOriginAnswer(string? question, IReadOnlyList<ZeroLoreFact> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var words = System.Text.RegularExpressions.Regex.Matches(question?.ToLowerInvariant() ?? "", "[a-z0-9]+")
            .Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
        var asksOrigin = words.Contains("why") || words.Contains("origin") ||
            (words.Contains("where") && words.Contains("from")) ||
            (words.Contains("meaning") && words.Contains("nickname"));
        if (!words.Overlaps(new[] { "uncle", "nickname" }) || !asksOrigin ||
            !facts.Any(f => f.FactId == "rad-007" && f.ZeroKnows && f.PlayerMayHear)) return null;
        return "Coty passed a research question from you to me, and you sent a message saying you were proud of me. Uncle Rad felt right after that.";
    }
}
