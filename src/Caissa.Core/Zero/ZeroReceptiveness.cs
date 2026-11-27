using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>
/// One explicit player dismissal of an unsolicited educational interaction.
/// This is a reception event, not an assessment result and not a mastery fact.
/// Callers must create it only from a deliberate player action.
/// </summary>
public sealed record ZeroDismissalEvent(
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("player_profile_id")] string PlayerProfileId,
    [property: JsonPropertyName("game_id")] string GameId,
    [property: JsonPropertyName("game_number")] int GameNumber,
    [property: JsonPropertyName("concept_id")] string ConceptId,
    [property: JsonPropertyName("interaction_id")] string? InteractionId,
    [property: JsonPropertyName("created_at_utc")] string CreatedAtUtc);

/// <summary>
/// Bounded adaptation policy. Recent repeated dismissals suppress unsolicited
/// teaching for a short recovery period; old events stop counting and no
/// permanent player trait is stored.
/// </summary>
public sealed record ZeroDismissalPolicy(
    int DismissalsToAdapt = 2,
    int RecentGamesWindow = 3,
    int RecoveryGames = 2,
    int MaxRetainedEvents = 32)
{
    /// <summary>Validate the bounded policy before use.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (DismissalsToAdapt < 1)
        {
            errors.Add("dismissals_to_adapt must be >= 1");
        }

        if (RecentGamesWindow < 1)
        {
            errors.Add("recent_games_window must be >= 1");
        }

        if (RecoveryGames < 1)
        {
            errors.Add("recovery_games must be >= 1");
        }

        if (MaxRetainedEvents < DismissalsToAdapt)
        {
            errors.Add("max_retained_events must be at least dismissals_to_adapt");
        }

        return errors;
    }
}

/// <summary>Whether the current game still asks the selector to withhold unsolicited teaching.</summary>
public sealed record ZeroDismissalAssessment(
    bool Suppressed,
    string Reason,
    int RecentDismissals,
    int? AdaptedUntilGame);

/// <summary>
/// Durable dismissal journal. It records only reception events and derives
/// adaptation from them. It never writes the coaching settings, concept
/// milestones, recall evidence, application evidence or competitive ratings.
/// </summary>
public sealed class ZeroReceptivenessStore
{
    public const string Schema = "caissa/zero-receptiveness/v1";
    public const int Version = 1;

    private readonly string _path;
    private readonly string _profileId;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ZeroDismissalPolicy _policy;
    private ZeroDismissalJournalState _state;

    public ZeroReceptivenessStore(
        string path,
        string playerProfileId,
        ZeroDismissalPolicy? policy = null,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(playerProfileId);
        _path = Path.GetFullPath(path);
        _profileId = playerProfileId.Trim();
        _policy = policy ?? new ZeroDismissalPolicy();
        var errors = _policy.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join("; ", errors), nameof(policy));
        }

        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _state = Load();
        var audit = Audit(_state, _profileId);
        if (audit.Count > 0)
        {
            throw new ZeroContractException(nameof(ZeroDismissalJournalState), audit);
        }
    }

    public string FilePath => _path;
    public string PlayerProfileId => _profileId;
    public ZeroDismissalPolicy Policy => _policy;
    public IReadOnlyList<ZeroDismissalEvent> Events =>
        _state.Events ?? Array.Empty<ZeroDismissalEvent>();

    /// <summary>
    /// Record one deliberate dismissal. Event ids are stable and idempotent:
    /// a retry or double click cannot count twice.
    /// </summary>
    public ZeroDismissalEvent RecordIntentionalDismissal(ZeroDismissalEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value.EventId) ||
            string.IsNullOrWhiteSpace(value.GameId) ||
            string.IsNullOrWhiteSpace(value.ConceptId) ||
            value.GameNumber < 1)
        {
            throw new ArgumentException(
                "dismissal event needs event, game, concept and positive game number",
                nameof(value));
        }

        if (!string.Equals(value.PlayerProfileId, _profileId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "dismissal event profile does not match the journal profile",
                nameof(value));
        }

        var existing = Events.FirstOrDefault(item =>
            string.Equals(item.EventId, value.EventId, StringComparison.Ordinal));
        if (existing is not null)
        {
            return existing;
        }

        var now = _clock().ToString("O");
        var record = value with
        {
            CreatedAtUtc = string.IsNullOrWhiteSpace(value.CreatedAtUtc)
                ? now
                : value.CreatedAtUtc,
        };
        var retained = Events
            .Append(record)
            .OrderBy(item => item.GameNumber)
            .ThenBy(item => item.CreatedAtUtc, StringComparer.Ordinal)
            .TakeLast(_policy.MaxRetainedEvents)
            .ToArray();
        var next = _state with
        {
            Schema = Schema,
            SchemaVersion = Version,
            Events = retained,
            UpdatedAtUtc = now,
        };
        Save(next);
        _state = next;
        return record;
    }

    /// <summary>
    /// Derive the current adaptation. <paramref name="completedGames"/> is the
    /// ledger's completed-game count; the current game is the next one.
    /// </summary>
    public ZeroDismissalAssessment Assess(int completedGames)
    {
        if (completedGames < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(completedGames));
        }

        var currentGame = completedGames + 1;
        var recent = Events
            .Where(item =>
                item.GameNumber > currentGame - _policy.RecentGamesWindow &&
                item.GameNumber <= currentGame)
            .GroupBy(item => item.EventId, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
        if (recent.Length < _policy.DismissalsToAdapt)
        {
            var latestOverall = Events
                .Select(item => (int?)item.GameNumber)
                .LastOrDefault();
            if (latestOverall is int latestOverallGame &&
                currentGame > latestOverallGame + _policy.RecoveryGames)
            {
                return new ZeroDismissalAssessment(
                    false,
                    "dismissal-recovery-complete",
                    recent.Length,
                    latestOverallGame + _policy.RecoveryGames);
            }

            return new ZeroDismissalAssessment(
                false,
                "insufficient-recent-dismissals",
                recent.Length,
                null);
        }

        var latestGame = recent.Max(item => item.GameNumber);
        var adaptedUntil = latestGame + _policy.RecoveryGames;
        if (currentGame > adaptedUntil)
        {
            return new ZeroDismissalAssessment(
                false,
                "dismissal-recovery-complete",
                recent.Length,
                adaptedUntil);
        }

        return new ZeroDismissalAssessment(
            true,
            "recent-repeated-dismissals",
            recent.Length,
            adaptedUntil);
    }

    /// <summary>True while unsolicited teaching should be withheld.</summary>
    public bool SuppressesUnsolicited(int completedGames) =>
        Assess(completedGames).Suppressed;

    private ZeroDismissalJournalState Load()
    {
        if (!File.Exists(_path))
        {
            return new ZeroDismissalJournalState(
                Schema,
                Version,
                _profileId,
                Array.Empty<ZeroDismissalEvent>(),
                null);
        }

        var loaded = ZeroJson.Deserialize<ZeroDismissalJournalState>(
            File.ReadAllText(_path));
        if (!string.Equals(loaded.PlayerProfileId, _profileId, StringComparison.Ordinal))
        {
            throw new ZeroContractException(
                nameof(ZeroDismissalJournalState),
                new[]
                {
                    $"player_profile_id '{loaded.PlayerProfileId}' does not match " +
                    $"journal profile '{_profileId}'",
                });
        }

        return loaded;
    }

    private void Save(ZeroDismissalJournalState state)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, ZeroJson.Serialize(state));
        File.Move(temporary, _path, overwrite: true);
    }

    private static IReadOnlyList<string> Audit(
        ZeroDismissalJournalState state,
        string profileId)
    {
        var errors = new List<string>();
        if (!string.Equals(state.Schema, Schema, StringComparison.Ordinal))
        {
            errors.Add($"schema must be '{Schema}', not '{state.Schema ?? "<null>"}'");
        }

        if (state.SchemaVersion != Version)
        {
            errors.Add($"schema_version must be {Version}");
        }

        if (!string.Equals(state.PlayerProfileId, profileId, StringComparison.Ordinal))
        {
            errors.Add("player_profile_id does not match the loaded journal");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in state.Events ?? Array.Empty<ZeroDismissalEvent>())
        {
            if (string.IsNullOrWhiteSpace(item.EventId) || !ids.Add(item.EventId))
            {
                errors.Add($"event id '{item.EventId}' is missing or duplicated");
            }

            if (string.IsNullOrWhiteSpace(item.GameId) ||
                string.IsNullOrWhiteSpace(item.ConceptId) ||
                item.GameNumber < 1)
            {
                errors.Add($"{item.EventId}: game, concept and positive game number are required");
            }

            if (string.IsNullOrWhiteSpace(item.CreatedAtUtc))
            {
                errors.Add($"{item.EventId}: created_at_utc is required");
            }
        }

        return errors;
    }
}

/// <summary>Versioned per-profile dismissal state. It contains no mastery data.</summary>
public sealed record ZeroDismissalJournalState(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("player_profile_id")] string PlayerProfileId,
    [property: JsonPropertyName("events")] IReadOnlyList<ZeroDismissalEvent>? Events = null,
    [property: JsonPropertyName("updated_at_utc")] string? UpdatedAtUtc = null);
