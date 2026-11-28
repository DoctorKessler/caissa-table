using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>Current educational state for one concept, derived from durable facts.</summary>
public enum ZeroConceptRecallStatus
{
    Unseen,
    Introduced,
    ReviewDue,
    RecallDemonstrated,
    NeedsReinforcement,
}

/// <summary>The outcome of one quiz or exercise attempt.</summary>
public enum ZeroConceptAttemptResult
{
    Correct,
    Partial,
    Incorrect,
    Ambiguous,
    Skipped,
    Assisted,
    TechnicalFailure,
}

/// <summary>How much of the answer was graded deterministically versus extracted.</summary>
public enum ZeroConceptEvidenceMode
{
    Deterministic,
    StructuredExercise,
    SemanticExtraction,
    ObservedGameplay,
}

/// <summary>How a natural application arose. Intent is never inferred from a move.</summary>
public enum ZeroApplicationContext
{
    NaturalGameplay,
    PlayerRequested,
    ZeroRequested,
    StructuredExercise,
    ImmediateAfterExplanation,
    DelayedAfterExplanation,
}

/// <summary>Where a live answer actually came from.</summary>
public enum ZeroAnswerOrigin
{
    ProductionPlayer,
    DebugPlayer,
    AutomatedAcceptance,
    Replay,
}

/// <summary>
/// What kind of evidence an attempt establishes. These are not interchangeable:
/// recognition or application alone cannot establish delayed verbal recall.
/// </summary>
public enum ZeroConceptEvidenceKind
{
    VerbalRecall,
    Recognition,
    Application,
}

/// <summary>One durable educational record for a player profile and concept.</summary>
public sealed record ZeroConceptRecord(
    [property: JsonPropertyName("concept_id")] string ConceptId,
    [property: JsonPropertyName("concept_revision")] int ConceptRevision,
    [property: JsonPropertyName("recall_status")] ZeroConceptRecallStatus RecallStatus =
        ZeroConceptRecallStatus.Unseen,
    [property: JsonPropertyName("introduced_at_utc")] string? IntroducedAtUtc = null,
    [property: JsonPropertyName("introduced_game_id")] string? IntroducedGameId = null,
    [property: JsonPropertyName("introduced_event_id")] string? IntroducedEventId = null,
    [property: JsonPropertyName("introduced_game_number")] int IntroducedGameNumber = 0,
    [property: JsonPropertyName("last_qualified_recall_at_utc")] string? LastQualifiedRecallAtUtc = null,
    [property: JsonPropertyName("last_qualified_recall_game_id")] string? LastQualifiedRecallGameId = null,
    [property: JsonPropertyName("last_qualified_recall_game_number")] int? LastQualifiedRecallGameNumber = null,
    [property: JsonPropertyName("next_eligible_completed_games")] int NextEligibleCompletedGames = 0,
    [property: JsonPropertyName("reinforcement_count")] int ReinforcementCount = 0,
    [property: JsonPropertyName("attempt_ids")] IReadOnlyList<string>? AttemptIds = null);

/// <summary>One attempt, with enough evidence to audit whether credit was independent.</summary>
public sealed record ZeroConceptAttempt(
    [property: JsonPropertyName("attempt_id")] string AttemptId,
    [property: JsonPropertyName("concept_id")] string ConceptId,
    [property: JsonPropertyName("concept_revision")] int ConceptRevision,
    [property: JsonPropertyName("rubric_version")] string RubricVersion,
    [property: JsonPropertyName("game_id")] string GameId,
    [property: JsonPropertyName("game_number")] int GameNumber,
    [property: JsonPropertyName("question_id")] string? QuestionId,
    [property: JsonPropertyName("result")] ZeroConceptAttemptResult Result,
    [property: JsonPropertyName("evidence_mode")] ZeroConceptEvidenceMode EvidenceMode =
        ZeroConceptEvidenceMode.Deterministic,
    [property: JsonPropertyName("assisted")] bool Assisted = false,
    [property: JsonPropertyName("assistance_event_ids")]
    IReadOnlyList<string>? AssistanceEventIds = null,
    [property: JsonPropertyName("answer_reference")] string? AnswerReference = null,
    [property: JsonPropertyName("created_at_utc")] string? CreatedAtUtc = null,
    [property: JsonPropertyName("completed_at_utc")] string? CompletedAtUtc = null,
    [property: JsonPropertyName("player_profile_id")] string? PlayerProfileId = null,
    [property: JsonPropertyName("session_id")] string? SessionId = null,
    [property: JsonPropertyName("lesson_id")] string? LessonId = null,
    // Null on historical attempts written before provenance existed. Never
    // retroactively label an old attempt as a production-player answer.
    [property: JsonPropertyName("input_origin")] ZeroAnswerOrigin? InputOrigin = null,
    [property: JsonPropertyName("evidence_kind")] ZeroConceptEvidenceKind EvidenceKind =
        ZeroConceptEvidenceKind.VerbalRecall,
    [property: JsonPropertyName("submitted_answer")] string? SubmittedAnswer = null,
    [property: JsonPropertyName("lesson_transition")] string? LessonTransition = null,
    [property: JsonPropertyName("satisfied_criteria")]
    IReadOnlyList<string>? SatisfiedCriteria = null,
    [property: JsonPropertyName("missing_criteria")]
    IReadOnlyList<string>? MissingCriteria = null,
    [property: JsonPropertyName("contradictions")]
    IReadOnlyList<string>? Contradictions = null,
    [property: JsonPropertyName("application_context")]
    ZeroApplicationContext? ApplicationContext = null,
    [property: JsonPropertyName("evidence_delay_plies")]
    int? EvidenceDelayPlies = null,
    [property: JsonPropertyName("independent_recall_eligible")]
    bool? IndependentRecallEligible = null);

/// <summary>The persisted per-profile concept ledger. It contains no match state.</summary>
public sealed record ZeroConceptLedgerState(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("player_profile_id")] string PlayerProfileId,
    [property: JsonPropertyName("completed_games")] int CompletedGames,
    [property: JsonPropertyName("last_completed_game_id")] string? LastCompletedGameId,
    [property: JsonPropertyName("updated_at_utc")] string? UpdatedAtUtc,
    [property: JsonPropertyName("concepts")] IReadOnlyList<ZeroConceptRecord>? Concepts = null,
    [property: JsonPropertyName("attempts")] IReadOnlyList<ZeroConceptAttempt>? Attempts = null);

/// <summary>
/// File-backed educational ledger. Introductions and recall are facts with
/// evidence; the current status is derived from those facts. It is deliberately
/// separate from Elo, match archives and the narrative training counter.
/// </summary>
public sealed class ZeroConceptLedger
{
    public const string Schema = "caissa/zero-concepts/v1";
    public const int Version = 1;

    private readonly string _path;
    private readonly string _profileId;
    private readonly Func<DateTimeOffset> _clock;
    private ZeroConceptLedgerState _state;

    public ZeroConceptLedger(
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
            throw new ZeroContractException(nameof(ZeroConceptLedgerState), errors);
        }
    }

    public string PlayerProfileId => _profileId;
    public int CompletedGames => _state.CompletedGames;
    public IReadOnlyList<ZeroConceptRecord> Concepts =>
        _state.Concepts ?? Array.Empty<ZeroConceptRecord>();
    public IReadOnlyList<ZeroConceptAttempt> Attempts =>
        _state.Attempts ?? Array.Empty<ZeroConceptAttempt>();

    public ZeroConceptRecord? Get(string conceptId) => Concepts
        .FirstOrDefault(record => string.Equals(
            record.ConceptId,
            conceptId,
            StringComparison.Ordinal));

    /// <summary>Add a catalog concept without changing an existing record.</summary>
    public ZeroConceptRecord EnsureConcept(ZeroConceptDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var existing = Get(definition.ConceptId);
        if (existing is not null)
        {
            if (existing.ConceptRevision > definition.Revision)
            {
                throw new ArgumentException(
                    $"concept '{definition.ConceptId}' is newer than the supplied catalog revision",
                    nameof(definition));
            }

            if (existing.ConceptRevision == definition.Revision)
            {
                return existing;
            }
        }

        var record = (existing ?? new ZeroConceptRecord(
            definition.ConceptId,
            definition.Revision)) with
        {
            ConceptRevision = definition.Revision,
        };
        var next = _state with
        {
            Schema = Schema,
            SchemaVersion = Version,
            Concepts = Concepts
                .Where(item => item.ConceptId != definition.ConceptId)
                .Append(record)
                .OrderBy(item => item.ConceptId, StringComparer.Ordinal)
                .ToArray(),
            UpdatedAtUtc = _clock().ToString("O"),
        };
        Save(next);
        _state = next;
        return record;
    }

    /// <summary>Record one completed game, idempotently by authoritative game id.</summary>
    public void RecordCompletedGame(string gameId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        if (string.Equals(_state.LastCompletedGameId, gameId, StringComparison.Ordinal))
        {
            return;
        }

        var next = _state with
        {
            Schema = Schema,
            SchemaVersion = Version,
            CompletedGames = _state.CompletedGames + 1,
            LastCompletedGameId = gameId,
            UpdatedAtUtc = _clock().ToString("O"),
        };
        Save(next);
        _state = next;
    }

    /// <summary>
    /// Mark the introduction milestone after the required authored content was
    /// delivered. Scheduling a lesson alone cannot satisfy this milestone.
    /// </summary>
    public ZeroConceptRecord RecordIntroduction(
        string conceptId,
        string gameId,
        string eventId,
        int gameNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        if (gameNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(gameNumber), "game number must be positive");
        }

        var record = Require(conceptId);
        if (string.Equals(record.IntroducedEventId, eventId, StringComparison.Ordinal))
        {
            return record;
        }

        // An introduction is historical once delivered. A repeated event may
        // reinforce it, but must not overwrite its original provenance.
        if (record.IntroducedAtUtc is not null)
        {
            return record;
        }

        var now = _clock().ToString("O");
        var next = record with
        {
            RecallStatus = ZeroConceptRecallStatus.Introduced,
            IntroducedAtUtc = now,
            IntroducedGameId = gameId,
            IntroducedEventId = eventId,
            IntroducedGameNumber = gameNumber,
            NextEligibleCompletedGames = gameNumber + 2,
        };
        Replace(next);
        return next;
    }

    /// <summary>Concepts whose review boundary has arrived, most urgent first.</summary>
    public IReadOnlyList<ZeroConceptRecord> DueConcepts(int maximum = 1)
    {
        if (maximum <= 0) return Array.Empty<ZeroConceptRecord>();
        return Concepts
            .Where(record => record.IntroducedAtUtc is not null)
            .Where(record => record.RecallStatus is
                ZeroConceptRecallStatus.Introduced or
                ZeroConceptRecallStatus.ReviewDue or
                ZeroConceptRecallStatus.NeedsReinforcement or
                ZeroConceptRecallStatus.RecallDemonstrated)
            .Where(record => record.NextEligibleCompletedGames <= _state.CompletedGames)
            .OrderBy(record => record.RecallStatus == ZeroConceptRecallStatus.NeedsReinforcement ? 0 : 1)
            .ThenBy(record => record.NextEligibleCompletedGames)
            .ThenBy(record => record.ConceptId, StringComparer.Ordinal)
            .Take(maximum)
            .ToArray();
    }

    /// <summary>
    /// Record a graded attempt and update only evidence-derived state. Assisted,
    /// early, skipped, ambiguous and technical attempts never award independent
    /// recall and never revoke a prior success.
    /// </summary>
    public ZeroConceptRecord RecordAttempt(
        ZeroConceptDefinition definition,
        ZeroConceptAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(attempt);
        if (!string.Equals(definition.ConceptId, attempt.ConceptId, StringComparison.Ordinal))
        {
            throw new ArgumentException("attempt concept does not match the catalog definition");
        }

        var record = Require(attempt.ConceptId);
        if (record.ConceptRevision != definition.Revision ||
            !string.Equals(attempt.RubricVersion, definition.RubricVersion, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "attempt rubric or concept revision is not current; revalidate before grading",
                nameof(attempt));
        }

        // Every durable attempt carries its full provenance. Text alone is never
        // sufficient evidence, and a replay cannot create a new attempt.
        if (!string.Equals(attempt.PlayerProfileId, _profileId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "attempt profile does not match the ledger profile",
                nameof(attempt));
        }

        if (string.IsNullOrWhiteSpace(attempt.SessionId) ||
            string.IsNullOrWhiteSpace(attempt.LessonId) ||
            string.IsNullOrWhiteSpace(attempt.QuestionId) ||
            string.IsNullOrWhiteSpace(attempt.SubmittedAnswer))
        {
            throw new ArgumentException(
                "attempt is missing session, lesson, question or answer provenance",
                nameof(attempt));
        }

        if (attempt.InputOrigin is not { } origin ||
            !Enum.IsDefined(origin) ||
            origin == ZeroAnswerOrigin.Replay)
        {
            throw new ArgumentException(
                "attempt input origin is not a live player or test origin",
                nameof(attempt));
        }

        if ((_state.Attempts ?? Array.Empty<ZeroConceptAttempt>()).Any(item =>
            string.Equals(item.AttemptId, attempt.AttemptId, StringComparison.Ordinal)))
        {
            return record;
        }

        if (attempt.GameNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attempt), "game number must be positive");
        }

        var eligible = record.IntroducedAtUtc is not null &&
            _state.CompletedGames >= record.NextEligibleCompletedGames;
        var independent = attempt.Result == ZeroConceptAttemptResult.Correct &&
            attempt.IndependentRecallEligible == true &&
            !attempt.Assisted &&
            (attempt.AssistanceEventIds?.Count ?? 0) == 0 &&
            attempt.EvidenceKind == ZeroConceptEvidenceKind.VerbalRecall;
        var now = attempt.CompletedAtUtc ?? _clock().ToString("O");
        var completed = attempt with
        {
            CreatedAtUtc = attempt.CreatedAtUtc ?? now,
            CompletedAtUtc = now,
        };
        var next = record with
        {
            AttemptIds = (record.AttemptIds ?? Array.Empty<string>())
                .Append(completed.AttemptId)
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
        };

        if (independent && eligible)
        {
            next = next with
            {
                RecallStatus = ZeroConceptRecallStatus.RecallDemonstrated,
                LastQualifiedRecallAtUtc = now,
                LastQualifiedRecallGameId = attempt.GameId,
                LastQualifiedRecallGameNumber = attempt.GameNumber,
                NextEligibleCompletedGames = _state.CompletedGames + 5,
            };
        }
        else if (attempt.Result == ZeroConceptAttemptResult.Incorrect &&
            attempt.IndependentRecallEligible == true &&
            !attempt.Assisted &&
            attempt.EvidenceKind == ZeroConceptEvidenceKind.VerbalRecall &&
            eligible)
        {
            next = next with
            {
                RecallStatus = ZeroConceptRecallStatus.NeedsReinforcement,
                ReinforcementCount = next.ReinforcementCount + 1,
                NextEligibleCompletedGames = _state.CompletedGames + 1,
            };
        }

        var state = _state with
        {
            Schema = Schema,
            SchemaVersion = Version,
            Attempts = (_state.Attempts ?? Array.Empty<ZeroConceptAttempt>())
                .Append(completed)
                .ToArray(),
            Concepts = Concepts
                .Where(item => item.ConceptId != next.ConceptId)
                .Append(next)
                .OrderBy(item => item.ConceptId, StringComparer.Ordinal)
                .ToArray(),
            UpdatedAtUtc = _clock().ToString("O"),
        };
        Save(state);
        _state = state;
        return next;
    }

    public IReadOnlyList<string> Audit() => Audit(_state, _profileId);

    private ZeroConceptRecord Require(string conceptId) => Get(conceptId) ??
        throw new ArgumentException(
            $"concept '{conceptId}' is not in the player ledger; call EnsureConcept first",
            nameof(conceptId));

    private void Replace(ZeroConceptRecord record)
    {
        var next = _state with
        {
            Schema = Schema,
            SchemaVersion = Version,
            Concepts = Concepts
                .Where(item => item.ConceptId != record.ConceptId)
                .Append(record)
                .OrderBy(item => item.ConceptId, StringComparer.Ordinal)
                .ToArray(),
            UpdatedAtUtc = _clock().ToString("O"),
        };
        Save(next);
        _state = next;
    }

    private ZeroConceptLedgerState Load()
    {
        if (!File.Exists(_path))
        {
            return new ZeroConceptLedgerState(
                Schema,
                Version,
                _profileId,
                0,
                null,
                null,
                Array.Empty<ZeroConceptRecord>(),
                Array.Empty<ZeroConceptAttempt>());
        }

        var loaded = ZeroJson.Deserialize<ZeroConceptLedgerState>(
            File.ReadAllText(_path));
        if (!string.Equals(loaded.PlayerProfileId, _profileId, StringComparison.Ordinal))
        {
            throw new ZeroContractException(
                nameof(ZeroConceptLedgerState),
                new[]
                {
                    $"player_profile_id '{loaded.PlayerProfileId}' does not match ledger profile '{_profileId}'",
                });
        }

        return loaded;
    }

    private void Save(ZeroConceptLedgerState state)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, ZeroJson.Serialize(state));
        try
        {
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException && File.Exists(_path))
        {
            // Some Windows file-system filters deny MoveFileEx's replace path
            // while allowing ReplaceFile. Both are atomic renames; keep the
            // temporary file as the recovery source if Replace also fails.
            File.Replace(temporary, _path, null);
        }
    }

    private static IReadOnlyList<string> Audit(
        ZeroConceptLedgerState state,
        string profileId)
    {
        var errors = new List<string>();
        if (!string.Equals(state.Schema, Schema, StringComparison.Ordinal))
        {
            errors.Add($"schema must be '{Schema}', not '{state.Schema ?? "<null>"}'");
        }

        if (state.SchemaVersion != Version)
        {
            errors.Add($"schema_version must be {Version}, not {state.SchemaVersion}");
        }

        if (!string.Equals(state.PlayerProfileId, profileId, StringComparison.Ordinal))
        {
            errors.Add("player_profile_id does not match the loaded ledger");
        }

        if (state.CompletedGames < 0)
        {
            errors.Add("completed_games must be >= 0");
        }

        var conceptIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in state.Concepts ?? Array.Empty<ZeroConceptRecord>())
        {
            if (string.IsNullOrWhiteSpace(record.ConceptId) ||
                !conceptIds.Add(record.ConceptId))
            {
                errors.Add($"concept id '{record.ConceptId}' is missing or duplicated");
            }

            if (record.ConceptRevision < 1)
            {
                errors.Add($"{record.ConceptId}: concept_revision must be positive");
            }

            if (record.NextEligibleCompletedGames < 0 ||
                record.ReinforcementCount < 0)
            {
                errors.Add($"{record.ConceptId}: counters must be >= 0");
            }

            if (record.RecallStatus == ZeroConceptRecallStatus.RecallDemonstrated &&
                record.LastQualifiedRecallAtUtc is null)
            {
                errors.Add($"{record.ConceptId}: recall_demonstrated requires recall evidence");
            }

            if (record.AttemptIds is { } ids && ids.Count != ids.Distinct(StringComparer.Ordinal).Count())
            {
                errors.Add($"{record.ConceptId}: duplicate attempt ids");
            }
        }

        var attemptIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attempt in state.Attempts ?? Array.Empty<ZeroConceptAttempt>())
        {
            if (string.IsNullOrWhiteSpace(attempt.AttemptId) ||
                !attemptIds.Add(attempt.AttemptId))
            {
                errors.Add($"attempt id '{attempt.AttemptId}' is missing or duplicated");
            }

            if (!conceptIds.Contains(attempt.ConceptId))
            {
                errors.Add($"{attempt.AttemptId}: unknown concept '{attempt.ConceptId}'");
            }

            if (attempt.GameNumber < 1)
            {
                errors.Add($"{attempt.AttemptId}: game_number must be positive");
            }
        }

        return errors;
    }
}
