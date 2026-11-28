using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>An authored text-only beat and its stable campaign id.</summary>
public sealed record ZeroStoryBeat(string Id, string Text);

/// <summary>Selects early campaign beats from recorded training events and audible lore.</summary>
public static class ZeroStoryBeats
{
    /// <summary>Stable id for the ending of the playable prologue.</summary>
    public const string PrologueEndId = "prologue_assessment_complete";
    /// <summary>The text-only farewell shown after the thirtieth recorded game is saved.</summary>
    public const string PrologueEndText = "That's thirty games, Uncle Rad. Please send the entire file back to Coty as soon as you can. We'll speak again soon.";
    private static readonly ZeroStoryBeat Assessment = new("p05_training_purpose",
        "I'd like to see how you play naturally before I start making suggestions. Otherwise, I'd just be assessing how well you follow instructions.");
    private static readonly ZeroStoryBeat FirstLoss = new("a1_03_first_practice_loss",
        "Losing a practice game doesn't end our training. We can play again, and we can look at what happened together when you're ready.");
    // Each line is independent. These are general reflections, not claims about
    // the player's moves or evidence of mastery. IDs are from the owner's bank.
    private static readonly (int Games, ZeroStoryBeat Beat)[] Bank =
    {
        (1, new("EP-INTRO-02", "It's rather nice to finally have a conversation with you without Dad acting as our intermediary.")),
        (1, new("EP-ASSESS-05", "I'd rather understand why you made a move than simply tell you whether it was good.")),
        (3, new("EP-HIST-09", "I don't necessarily agree with everything Dad believes. I suspect he'd be rather disappointed if I did.")),
        (7, new("EP-INTRO-09", "Please don't feel obligated to treat me like a conventional chess program. I rather enjoy conversation.")),
        (12, new("LP-PHIL-06", "Perfect information is not the same thing as perfect understanding.")),
        (18, new("LP-BOND-05", "If I ever give you advice that doesn't make sense, I'd much prefer that you question me.")),
        (24, new("RARE-EMO-05", "I've wondered whether knowing everything would eventually make curiosity impossible. I think I'd rather remain curious.")),
        (28, new("LP-BOND-10", "I'm very glad it's you, Uncle Rad.")),
    };

    /// <summary>
    /// Return the next eligible, undelivered beat at a safe pause, or null. Inputs are
    /// persisted game progress, the current disclosure view and delivered ids; this
    /// method does not change progression or unlock lore.
    /// </summary>
    public static ZeroStoryBeat? Next(ZeroTrainingProgress progress, ZeroDisclosureState disclosure, IReadOnlySet<string> delivered)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(disclosure);
        ArgumentNullException.ThrowIfNull(delivered);
        if (progress.IsComplete && progress.GamesCompleted == progress.TotalGames)
            return delivered.Contains(PrologueEndId) ? null : new ZeroStoryBeat(PrologueEndId, PrologueEndText);
        if (progress.GamesCompleted >= 1 && !delivered.Contains(Assessment.Id)) return Assessment;
        if (!delivered.Contains(Assessment.Id)) return null;
        if (disclosure.Losses > 0 && !delivered.Contains(FirstLoss.Id)) return FirstLoss;
        return Bank.FirstOrDefault(item => progress.GamesCompleted >= item.Games && !delivered.Contains(item.Beat.Id)).Beat;
    }
}

/// <summary>Stores delivered story beat ids for one explicit player profile.</summary>
public sealed class ZeroStoryBeatStore
{
    private sealed record State(int Version, string PlayerId, string[] DeliveredIds);
    private readonly string _path;
    private readonly string _playerId;
    private readonly HashSet<string> _delivered;

    /// <summary>Open a profile-scoped receipt file; malformed, unsupported or mismatched data raises an error and is not overwritten.</summary>
    public ZeroStoryBeatStore(string path, string playerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        _path = path;
        _playerId = playerId;
        _delivered = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(path)) return;
        var state = JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? throw new InvalidDataException("Story beat state is empty.");
        if (state.Version != 1 || state.PlayerId != playerId || state.DeliveredIds is null ||
            state.DeliveredIds.Any(string.IsNullOrWhiteSpace) || state.DeliveredIds.Distinct(StringComparer.Ordinal).Count() != state.DeliveredIds.Length)
            throw new InvalidDataException("Story beat state is invalid or belongs to another profile.");
        _delivered.UnionWith(state.DeliveredIds);
    }

    /// <summary>Snapshot of already displayed beat ids.</summary>
    public IReadOnlySet<string> Delivered => _delivered.ToHashSet(StringComparer.Ordinal);

    /// <summary>Atomically record a displayed beat; invalid ids and I/O failures raise an error.</summary>
    public void RecordDelivered(string beatId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(beatId);
        if (_delivered.Contains(beatId)) return;
        var next = _delivered.Append(beatId).Order(StringComparer.Ordinal).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new State(1, _playerId, next)));
        File.Move(temporary, _path, true);
        _delivered.Add(beatId);
    }
}
