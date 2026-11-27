using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>Where instructional content reached the player.</summary>
public enum ZeroAssistanceChannel
{
    Authored,
    Scripted,
    Model,
    UiHint,
    EngineOverlay,
    Other,
}

/// <summary>
/// Content lifecycle. Exposure means the authorized content was made available,
/// not that the player read or heard it. An uncertain crash window must remain
/// conservative and cannot later award independent credit.
/// </summary>
public enum ZeroAssistanceLifecycle
{
    Requested,
    Validated,
    Offered,
    Delivered,
    Exposed,
    Rejected,
    Cancelled,
    Deferred,
}

/// <summary>One idempotent assistance disclosure event.</summary>
public sealed record ZeroAssistanceEvent(
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("game_id")] string GameId,
    [property: JsonPropertyName("position_ply")] int PositionPly,
    [property: JsonPropertyName("decision_id")] string? DecisionId,
    [property: JsonPropertyName("concept_id")] string? ConceptId,
    [property: JsonPropertyName("exercise_id")] string? ExerciseId,
    [property: JsonPropertyName("intended_level")] ZeroAssistanceLevel IntendedLevel,
    [property: JsonPropertyName("actual_level")] ZeroAssistanceLevel ActualLevel,
    [property: JsonPropertyName("evidence_id")] string? EvidenceId,
    [property: JsonPropertyName("channel")] ZeroAssistanceChannel Channel,
    [property: JsonPropertyName("lifecycle")] ZeroAssistanceLifecycle Lifecycle,
    [property: JsonPropertyName("interaction_id")] string? InteractionId = null,
    [property: JsonPropertyName("created_at_utc")] string? CreatedAtUtc = null,
    [property: JsonPropertyName("exposed_at_utc")] string? ExposedAtUtc = null);

/// <summary>Durable per-profile assistance history. Decision state is derived, never reset globally.</summary>
public sealed record ZeroAssistanceJournalState(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("player_profile_id")] string PlayerProfileId,
    [property: JsonPropertyName("events")] IReadOnlyList<ZeroAssistanceEvent>? Events = null,
    [property: JsonPropertyName("updated_at_utc")] string? UpdatedAtUtc = null);

/// <summary>
/// File-backed assistance ledger. It records factual exposure and computes the
/// maximum relevant assistance for one decision. Correctness in the assessment
/// ledger is separate; this journal only answers whether a decision was helped.
/// </summary>
public sealed class ZeroAssistanceJournal
{
    public const string Schema = "caissa/zero-assistance/v1";
    public const int Version = 1;

    private readonly string _path;
    private readonly string _profileId;
    private readonly Func<DateTimeOffset> _clock;
    private ZeroAssistanceJournalState _state;

    public ZeroAssistanceJournal(
        string path,
        string playerProfileId,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(playerProfileId);
        _path = Path.GetFullPath(path);
        _profileId = playerProfileId.Trim();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _state = Load();
        var errors = Audit(_state, _profileId);
        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(ZeroAssistanceJournalState), errors);
        }
    }

    public string PlayerProfileId => _profileId;
    public IReadOnlyList<ZeroAssistanceEvent> Events =>
        _state.Events ?? Array.Empty<ZeroAssistanceEvent>();

    /// <summary>
    /// Record or advance one event. A later duplicate cannot rewrite an exposure
    /// timestamp, and duplicate delivery callbacks cannot create a second event.
    /// </summary>
    public ZeroAssistanceEvent Record(ZeroAssistanceEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value.EventId) ||
            string.IsNullOrWhiteSpace(value.GameId) ||
            value.PositionPly < 0)
        {
            throw new ArgumentException("invalid assistance event identity", nameof(value));
        }

        var existing = Events.FirstOrDefault(item =>
            string.Equals(item.EventId, value.EventId, StringComparison.Ordinal));
        if (existing is not null)
        {
            if (existing.Lifecycle == ZeroAssistanceLifecycle.Exposed ||
                Rank(value.Lifecycle) <= Rank(existing.Lifecycle))
            {
                return existing;
            }

            value = value with
            {
                CreatedAtUtc = existing.CreatedAtUtc ?? value.CreatedAtUtc,
                ExposedAtUtc = existing.ExposedAtUtc ?? value.ExposedAtUtc,
            };
        }

        var now = _clock().ToString("O");
        var record = value with
        {
            CreatedAtUtc = value.CreatedAtUtc ?? now,
            ExposedAtUtc = value.Lifecycle == ZeroAssistanceLifecycle.Exposed
                ? value.ExposedAtUtc ?? now
                : value.ExposedAtUtc,
        };
        var next = _state with
        {
            Schema = Schema,
            SchemaVersion = Version,
            Events = Events
                .Where(item => item.EventId != record.EventId)
                .Append(record)
                .OrderBy(item => item.EventId, StringComparer.Ordinal)
                .ToArray(),
            UpdatedAtUtc = now,
        };
        Save(next);
        _state = next;
        return record;
    }

    /// <summary>Mark the moment authorized content becomes available to the player.</summary>
    public ZeroAssistanceEvent Expose(
        string eventId,
        string gameId,
        int positionPly,
        ZeroAssistanceLevel actualLevel,
        ZeroAssistanceChannel channel,
        string? interactionId = null,
        string? conceptId = null,
        string? evidenceId = null,
        string? decisionId = null)
    {
        var current = Events.FirstOrDefault(item =>
            string.Equals(item.EventId, eventId, StringComparison.Ordinal));
        return Record(new ZeroAssistanceEvent(
            eventId,
            gameId,
            positionPly,
            decisionId ?? current?.DecisionId,
            conceptId ?? current?.ConceptId,
            current?.ExerciseId,
            current?.IntendedLevel ?? actualLevel,
            actualLevel,
            evidenceId ?? current?.EvidenceId,
            channel,
            ZeroAssistanceLifecycle.Exposed,
            interactionId ?? current?.InteractionId,
            current?.CreatedAtUtc));
    }

    /// <summary>
    /// Highest exposed assistance for a decision position. A greeting or an
    /// unrelated earlier decision has no effect because the position and decision
    /// scope must match.
    /// </summary>
    public ZeroAssistanceLevel AssistanceFor(
        string gameId,
        int positionPly,
        string? decisionId = null) =>
        Events
            .Where(item =>
                string.Equals(item.GameId, gameId, StringComparison.Ordinal) &&
                item.PositionPly == positionPly &&
                item.Lifecycle == ZeroAssistanceLifecycle.Exposed &&
                (decisionId is null || string.Equals(
                    item.DecisionId,
                    decisionId,
                    StringComparison.Ordinal)))
            .Select(item => item.ActualLevel)
            .DefaultIfEmpty(ZeroAssistanceLevel.None)
            .Max();

    public bool IsAssisted(string gameId, int positionPly, string? decisionId = null) =>
        AssistanceFor(gameId, positionPly, decisionId) != ZeroAssistanceLevel.None;

    public IReadOnlyList<string> Audit() => Audit(_state, _profileId);

    private static int Rank(ZeroAssistanceLifecycle lifecycle) => lifecycle switch
    {
        ZeroAssistanceLifecycle.Requested => 0,
        ZeroAssistanceLifecycle.Validated => 1,
        ZeroAssistanceLifecycle.Offered => 2,
        ZeroAssistanceLifecycle.Delivered => 3,
        ZeroAssistanceLifecycle.Exposed => 4,
        _ => 2,
    };

    private ZeroAssistanceJournalState Load()
    {
        if (!File.Exists(_path))
        {
            return new ZeroAssistanceJournalState(
                Schema,
                Version,
                _profileId,
                Array.Empty<ZeroAssistanceEvent>(),
                null);
        }

        var loaded = ZeroJson.Deserialize<ZeroAssistanceJournalState>(
            File.ReadAllText(_path));
        if (!string.Equals(loaded.PlayerProfileId, _profileId, StringComparison.Ordinal))
        {
            throw new ZeroContractException(
                nameof(ZeroAssistanceJournalState),
                new[]
                {
                    $"player_profile_id '{loaded.PlayerProfileId}' does not match journal profile '{_profileId}'",
                });
        }

        return loaded;
    }

    private void Save(ZeroAssistanceJournalState state)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, ZeroJson.Serialize(state));
        File.Move(temporary, _path, overwrite: true);
    }

    private static IReadOnlyList<string> Audit(
        ZeroAssistanceJournalState state,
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
        foreach (var item in state.Events ?? Array.Empty<ZeroAssistanceEvent>())
        {
            if (string.IsNullOrWhiteSpace(item.EventId) || !ids.Add(item.EventId))
            {
                errors.Add($"event id '{item.EventId}' is missing or duplicated");
            }

            if (string.IsNullOrWhiteSpace(item.GameId) || item.PositionPly < 0)
            {
                errors.Add($"{item.EventId}: game id and non-negative position are required");
            }

            if (item.Lifecycle == ZeroAssistanceLifecycle.Exposed &&
                item.ExposedAtUtc is null)
            {
                errors.Add($"{item.EventId}: exposed events require exposed_at_utc");
            }

            if (item.ActualLevel < item.IntendedLevel)
            {
                errors.Add($"{item.EventId}: actual level cannot be lower than intended level");
            }
        }

        return errors;
    }
}
