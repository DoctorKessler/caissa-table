using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>
/// One possible teaching interaction. Opportunities are proposals produced by
/// the observation layer; they never start dialogue themselves and they never
/// grant credit. A stable id and exact board revision make duplicates and stale
/// callbacks detectable.
/// </summary>
public enum ZeroOpportunityCategory
{
    ExplicitRequest,
    Continuation,
    ImmediateSpecialRule,
    Reinforcement,
    DueRetentionReview,
    VerifiedMissedOpportunity,
    SuccessfulApplication,
    FirstExposure,
    StructuredExerciseRecommendation,
}

/// <summary>Why a candidate was not selected. Eligible-but-lower-priority is a defer, not a rejection.</summary>
public enum ZeroOpportunityStatus
{
    Eligible,
    Selected,
    Rejected,
    Deferred,
    Expired,
    Duplicate,
    Suppressed,
}

/// <summary>How often Zero may volunteer education. This is frequency, not assistance permission.</summary>
public enum ZeroCoachingMode
{
    Normal,
    Reduced,
    RequestedOnly,
}

/// <summary>
/// One scoped educational proposal. <see cref="Retrospective"/> means the move
/// it describes is already committed; it may remain useful after the position
/// changes. A prospective, position-dependent proposal expires with the revision.
/// </summary>
public sealed record ZeroEducationalOpportunity(
    string OpportunityId,
    string PlayerProfileId,
    string ConceptId,
    string SourceObservationId,
    string GameId,
    string SessionId,
    int Ply,
    int BoardRevision,
    string? PositionFen,
    ZeroOpportunityCategory Category,
    IReadOnlyList<string> EvidenceIds,
    ZeroAssistanceLevel RequiredAssistanceLevel = ZeroAssistanceLevel.None,
    bool PositionDependent = false,
    int? ExpiresAtRevision = null,
    bool Retrospective = false,
    bool CouldAssistUnresolvedDecision = false,
    int Severity = 0,
    bool ExplicitRequest = false)
{
    /// <summary>True only when the proposed content is still about the current decision.</summary>
    public bool IsCurrentFor(string sessionId, int boardRevision, string? fen) =>
        !PositionDependent ||
        (string.Equals(SessionId, sessionId, StringComparison.Ordinal) &&
            BoardRevision == boardRevision &&
            (string.IsNullOrWhiteSpace(PositionFen) ||
                string.Equals(PositionFen, fen, StringComparison.Ordinal)));
}

/// <summary>
/// Everything the selector needs that the observation layer does not own.
/// Knowledge is a snapshot, never a live ledger reference.
/// </summary>
public sealed record ZeroCurriculumContext(
    string PlayerProfileId,
    string CurrentFen,
    int BoardRevision,
    int PlayerMoveNumber,
    DateTimeOffset Now,
    ZeroAssistanceLevel AssistanceLevel,
    bool StrictAssessmentOrCompetitive,
    bool ChannelAvailable,
    bool PromotionOpen,
    bool HigherPriorityInteractionActive,
    bool PlayerRecentlyDismissed,
    bool UnderTimePressure,
    bool SameConceptRecentlyExplained,
    int QueuedUnsolicited,
    ZeroCoachingSettings Settings,
    IReadOnlyDictionary<string, ZeroConceptRecord> Knowledge,
    IReadOnlySet<string> ConsumedOpportunityIds,
    IReadOnlyDictionary<string, ZeroConceptKnowledge>? KnowledgeEvidence = null);

/// <summary>One auditable candidate outcome. The trace is built from these records.</summary>
public sealed record ZeroCurriculumCandidate(
    ZeroEducationalOpportunity Opportunity,
    int Priority,
    ZeroOpportunityStatus Status,
    string Reason);

/// <summary>The one selected objective and every competing candidate's disposition.</summary>
public sealed record ZeroCurriculumDecision(
    ZeroEducationalOpportunity? Selected,
    ZeroCurriculumCandidate? SelectedCandidate,
    IReadOnlyList<ZeroCurriculumCandidate> Candidates,
    string Reason,
    string Trace);

/// <summary>Frequency policy defaults. They are tuning values, not mastery rules.</summary>
public sealed record ZeroCoachingSettings(
    ZeroCoachingMode Mode = ZeroCoachingMode.Normal,
    int IntroductionsPerGame = 2,
    int RetentionQuizzesPerGame = 1,
    int MinPlayerMovesBetween = 3,
    int MinSecondsBetween = 45,
    int MaxQueuedUnsolicited = 3,
    int SameConceptCooldownMoves = 4)
{
    public TimeSpan MinSpacing => TimeSpan.FromSeconds(Math.Max(0, MinSecondsBetween));

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Mode)) errors.Add($"coaching mode '{Mode}' is unknown");
        if (IntroductionsPerGame < 0) errors.Add("introductions_per_game must be >= 0");
        if (RetentionQuizzesPerGame < 0) errors.Add("retention_quizzes_per_game must be >= 0");
        if (MinPlayerMovesBetween < 0) errors.Add("min_player_moves_between must be >= 0");
        if (MinSecondsBetween < 0) errors.Add("min_seconds_between must be >= 0");
        if (MaxQueuedUnsolicited < 1) errors.Add("max_queued_unsolicited must be >= 1");
        if (SameConceptCooldownMoves < 0) errors.Add("same_concept_cooldown_moves must be >= 0");
        return errors;
    }
}

/// <summary>Versioned player preference file. It never stores evidence or mastery.</summary>
public sealed record ZeroCoachingSettingsState(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("settings")] ZeroCoachingSettings? Settings);

/// <summary>Atomic settings store. Malformed files are reported, never silently trusted.</summary>
public sealed class ZeroCoachingSettingsStore
{
    public const string SchemaId = "caissa/zero-coaching-settings/v1";
    public const int Version = 1;

    private readonly string _path;

    public ZeroCoachingSettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    public string FilePath => _path;

    public ZeroCoachingSettings Load()
    {
        if (!File.Exists(_path)) return new ZeroCoachingSettings();
        var state = ZeroJson.Deserialize<ZeroCoachingSettingsState>(File.ReadAllText(_path));
        if (!string.Equals(state.Schema, SchemaId, StringComparison.Ordinal) ||
            state.SchemaVersion != Version ||
            state.Settings is null)
        {
            throw new InvalidDataException(
                $"coaching settings schema must be '{SchemaId}' version {Version}");
        }

        var errors = state.Settings.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join("; ", errors));
        }

        return state.Settings;
    }

    public void Save(ZeroCoachingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join("; ", errors), nameof(settings));
        }

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        File.WriteAllText(
            temporary,
            ZeroJson.Serialize(new ZeroCoachingSettingsState(SchemaId, Version, settings)));
        try
        {
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException && File.Exists(_path))
        {
            File.Replace(temporary, _path, null);
        }
    }
}

/// <summary>
/// Per-game pacing state. The clock is injected, so tests do not depend on wall
/// time. A budget is consumed only by <see cref="RecordDelivered"/>, never by a
/// proposal that was queued, suppressed or cancelled.
/// </summary>
public sealed class ZeroEducationalPacing
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, int> _lastConceptDeliveredMove =
        new(StringComparer.Ordinal);
    private ZeroCoachingSettings _settings;
    private int _introductionsThisGame;
    private int _retentionThisGame;
    private int? _lastDeliveryMove;
    private DateTimeOffset? _lastDeliveryAt;
    private int _queued;

    public ZeroEducationalPacing(
        ZeroCoachingSettings? settings = null,
        Func<DateTimeOffset>? clock = null)
    {
        _settings = settings ?? new ZeroCoachingSettings();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public ZeroCoachingSettings Settings => _settings;
    public int IntroductionsThisGame => _introductionsThisGame;
    public int RetentionThisGame => _retentionThisGame;
    public int QueuedUnsolicited => _queued;
    public DateTimeOffset? LastDeliveryAt => _lastDeliveryAt;

    public void UpdateSettings(ZeroCoachingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors), nameof(settings));
        _settings = settings;
    }

    public void ResetGame()
    {
        _introductionsThisGame = 0;
        _retentionThisGame = 0;
        _lastDeliveryMove = null;
        _lastDeliveryAt = null;
        _queued = 0;
        _lastConceptDeliveredMove.Clear();
    }

    public bool TryEnqueue()
    {
        if (_queued >= _settings.MaxQueuedUnsolicited) return false;
        _queued++;
        return true;
    }

    public void RemoveQueued()
    {
        if (_queued > 0) _queued--;
    }

    /// <summary>Record content that actually reached the player, not a queued proposal.</summary>
    public void RecordDelivered(ZeroEducationalOpportunity opportunity, int playerMoveNumber)
    {
        ArgumentNullException.ThrowIfNull(opportunity);
        if (opportunity.ExplicitRequest || opportunity.Category == ZeroOpportunityCategory.ExplicitRequest)
        {
            _queued = Math.Max(0, _queued - 1);
            _lastConceptDeliveredMove[opportunity.ConceptId] = playerMoveNumber;
            return;
        }

        if (opportunity.Category is ZeroOpportunityCategory.FirstExposure or
            ZeroOpportunityCategory.ImmediateSpecialRule)
        {
            _introductionsThisGame++;
        }

        if (opportunity.Category is ZeroOpportunityCategory.DueRetentionReview or
            ZeroOpportunityCategory.Reinforcement)
        {
            _retentionThisGame++;
        }

        _lastDeliveryMove = playerMoveNumber;
        _lastDeliveryAt = _clock();
        _lastConceptDeliveredMove[opportunity.ConceptId] = playerMoveNumber;
        _queued = Math.Max(0, _queued - 1);
    }

    /// <summary>Pacing gate only. Eligibility and disclosure are checked separately.</summary>
    public (bool Allowed, ZeroOpportunityStatus Status, string Reason) Evaluate(
        ZeroEducationalOpportunity opportunity,
        ZeroCurriculumContext context)
    {
        if (opportunity.ExplicitRequest ||
            opportunity.Category == ZeroOpportunityCategory.ExplicitRequest)
        {
            return (true, ZeroOpportunityStatus.Eligible, "explicit-request");
        }

        if (_settings.Mode == ZeroCoachingMode.RequestedOnly)
        {
            return (false, ZeroOpportunityStatus.Suppressed, "requested-only-mode");
        }

        if (_settings.Mode == ZeroCoachingMode.Reduced &&
            opportunity.Category is ZeroOpportunityCategory.FirstExposure or
                ZeroOpportunityCategory.ImmediateSpecialRule or
                ZeroOpportunityCategory.SuccessfulApplication or
                ZeroOpportunityCategory.StructuredExerciseRecommendation)
        {
            return (false, ZeroOpportunityStatus.Suppressed, "reduced-coaching-mode");
        }

        if (context.QueuedUnsolicited >= _settings.MaxQueuedUnsolicited)
        {
            return (false, ZeroOpportunityStatus.Deferred, "unsolicited-queue-full");
        }

        if (opportunity.Category is ZeroOpportunityCategory.FirstExposure or
            ZeroOpportunityCategory.ImmediateSpecialRule &&
            _introductionsThisGame >= _settings.IntroductionsPerGame)
        {
            return (false, ZeroOpportunityStatus.Suppressed, "introduction-budget");
        }

        if (opportunity.Category is ZeroOpportunityCategory.DueRetentionReview or
            ZeroOpportunityCategory.Reinforcement &&
            _retentionThisGame >= _settings.RetentionQuizzesPerGame)
        {
            return (false, ZeroOpportunityStatus.Suppressed, "retention-budget");
        }

        if (_lastDeliveryMove is { } previousMove &&
            context.PlayerMoveNumber - previousMove < _settings.MinPlayerMovesBetween)
        {
            return (false, ZeroOpportunityStatus.Deferred, "move-cooldown");
        }

        if (_lastDeliveryAt is { } previousAt &&
            context.Now - previousAt < _settings.MinSpacing)
        {
            return (false, ZeroOpportunityStatus.Deferred, "time-cooldown");
        }

        if (_lastConceptDeliveredMove.TryGetValue(opportunity.ConceptId, out var conceptMove) &&
            context.PlayerMoveNumber - conceptMove < _settings.SameConceptCooldownMoves)
        {
            return (false, ZeroOpportunityStatus.Suppressed, "same-concept-cooldown");
        }

        return (true, ZeroOpportunityStatus.Eligible, "pacing-eligible");
    }
}

/// <summary>
/// Deterministic curriculum selector. It answers one question: given the
/// candidates and current state, should Zero teach now, and what? Hard gates run
/// before priority and a high priority can never override a failed gate.
/// </summary>
public static class ZeroCurriculumSelector
{
    public static ZeroCurriculumDecision Select(
        IEnumerable<ZeroEducationalOpportunity> opportunities,
        ZeroCurriculumContext context,
        ZeroEducationalPacing pacing,
        Func<string, ZeroConceptDefinition?>? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(opportunities);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pacing);
        catalog ??= ZeroConceptCatalog.Get;
        var traces = new List<ZeroCurriculumCandidate>();
        var eligible = new List<ZeroCurriculumCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var opportunity in opportunities.OrderBy(item => item.OpportunityId, StringComparer.Ordinal))
        {
            var priority = AdjustedPriority(opportunity, context);
            if (!seen.Add(opportunity.OpportunityId))
            {
                traces.Add(new ZeroCurriculumCandidate(
                    opportunity,
                    priority,
                    ZeroOpportunityStatus.Duplicate,
                    "duplicate-opportunity"));
                continue;
            }

            var gate = Gate(opportunity, context, pacing, catalog);
            var candidate = new ZeroCurriculumCandidate(
                opportunity,
                priority,
                gate.Status,
                gate.Reason);
            traces.Add(candidate);
            if (gate.Status == ZeroOpportunityStatus.Eligible)
            {
                eligible.Add(candidate);
            }
        }

        if (eligible.Count == 0)
        {
            return new ZeroCurriculumDecision(
                null,
                null,
                traces,
                "no-eligible-opportunity",
                BuildTrace(null, traces));
        }

        var selected = eligible
            .OrderByDescending(item => item.Priority)
            .ThenByDescending(item => item.Opportunity.Severity)
            .ThenByDescending(item => WasIntroduced(item.Opportunity, context))
            .ThenBy(item => item.Opportunity.ConceptId, StringComparer.Ordinal)
            .ThenBy(item => item.Opportunity.OpportunityId, StringComparer.Ordinal)
            .First();

        var final = traces
            .Select(item => item == selected
                ? item with { Status = ZeroOpportunityStatus.Selected, Reason = "selected" }
                : item.Status == ZeroOpportunityStatus.Eligible
                    ? item with { Status = ZeroOpportunityStatus.Deferred, Reason = "lower-priority" }
                    : item)
            .ToArray();
        return new ZeroCurriculumDecision(
            selected.Opportunity,
            selected,
            final,
            "selected-by-priority",
            BuildTrace(selected.Opportunity, final));
    }

    /// <summary>Priority is fixed and inspectable; it is not a model or rating output.</summary>
    public static int Priority(ZeroOpportunityCategory category) => category switch
    {
        ZeroOpportunityCategory.ExplicitRequest => 100,
        ZeroOpportunityCategory.Continuation => 90,
        ZeroOpportunityCategory.ImmediateSpecialRule => 80,
        ZeroOpportunityCategory.Reinforcement => 70,
        ZeroOpportunityCategory.DueRetentionReview => 60,
        ZeroOpportunityCategory.VerifiedMissedOpportunity => 50,
        ZeroOpportunityCategory.SuccessfulApplication => 40,
        ZeroOpportunityCategory.StructuredExerciseRecommendation => 35,
        ZeroOpportunityCategory.FirstExposure => 30,
        _ => 0,
    };

    /// <summary>
    /// Application evidence adjusts only the unsolicited basic-instruction
    /// priority. It never creates a mastery claim or promotes an opportunity to
    /// a category the observation layer did not produce. Repeated independent
    /// application lowers the value of another basic explanation; verified
    /// application difficulty after demonstrated recall lowers it further so a
    /// practical recommendation can win when one is actually available.
    /// </summary>
    private static int AdjustedPriority(
        ZeroEducationalOpportunity opportunity,
        ZeroCurriculumContext context)
    {
        var priority = Priority(opportunity.Category);
        if (opportunity.Category is not (ZeroOpportunityCategory.FirstExposure or
                ZeroOpportunityCategory.ImmediateSpecialRule) ||
            context.KnowledgeEvidence is null ||
            !context.KnowledgeEvidence.TryGetValue(opportunity.ConceptId, out var evidence))
        {
            return priority;
        }

        if (evidence.IndependentApplicationSuccesses >= 2)
        {
            priority = Math.Max(1, priority - 20);
        }

        if (evidence.Retention && evidence.IndependentApplicationFailures >= 2)
        {
            priority = Math.Max(1, priority - 25);
        }

        return priority;
    }

    private static (ZeroOpportunityStatus Status, string Reason) Gate(
        ZeroEducationalOpportunity opportunity,
        ZeroCurriculumContext context,
        ZeroEducationalPacing pacing,
        Func<string, ZeroConceptDefinition?> catalog)
    {
        if (!string.Equals(opportunity.PlayerProfileId, context.PlayerProfileId, StringComparison.Ordinal))
        {
            return (ZeroOpportunityStatus.Rejected, "profile-mismatch");
        }

        var concept = catalog(opportunity.ConceptId);
        if (concept is null || !concept.IsActive)
        {
            return (ZeroOpportunityStatus.Rejected, "concept-not-registered-or-disabled");
        }

        if (string.IsNullOrWhiteSpace(opportunity.SourceObservationId) ||
            opportunity.EvidenceIds is null ||
            opportunity.EvidenceIds.Count == 0)
        {
            return (ZeroOpportunityStatus.Rejected, "evidence-missing");
        }

        // A first exposure is never a second introduction. The live lesson path
        // already drops a duplicate, but the selector must not advertise it as
        // an eligible teaching objective or consume its delivery budget.
        if (opportunity.Category is ZeroOpportunityCategory.FirstExposure or
                ZeroOpportunityCategory.ImmediateSpecialRule &&
            context.Knowledge.TryGetValue(opportunity.ConceptId, out var introducedRecord) &&
            introducedRecord.IntroducedAtUtc is not null)
        {
            return (ZeroOpportunityStatus.Rejected, "already-introduced");
        }

        if (context.ConsumedOpportunityIds.Contains(opportunity.OpportunityId))
        {
            return (ZeroOpportunityStatus.Duplicate, "duplicate-opportunity");
        }

        if (opportunity.ExpiresAtRevision is { } expiry &&
            context.BoardRevision > expiry)
        {
            return (ZeroOpportunityStatus.Expired, "revision-expired");
        }

        if (opportunity.PositionDependent &&
            !opportunity.IsCurrentFor(
                opportunity.SessionId,
                context.BoardRevision,
                context.CurrentFen))
        {
            return (ZeroOpportunityStatus.Expired, "position-changed");
        }

        foreach (var prerequisite in concept.Prerequisites ?? Array.Empty<string>())
        {
            if (!context.Knowledge.TryGetValue(prerequisite, out var record) ||
                record.IntroducedAtUtc is null)
            {
                return (ZeroOpportunityStatus.Rejected, $"prerequisite-not-introduced:{prerequisite}");
            }
        }

        if (context.StrictAssessmentOrCompetitive &&
            opportunity.CouldAssistUnresolvedDecision)
        {
            return (ZeroOpportunityStatus.Deferred, "strict-assessment-defers");
        }

        if (opportunity.RequiredAssistanceLevel > context.AssistanceLevel &&
            opportunity.CouldAssistUnresolvedDecision)
        {
            return (ZeroOpportunityStatus.Deferred, "assistance-level-insufficient");
        }

        if (!context.ChannelAvailable)
        {
            return (ZeroOpportunityStatus.Deferred, "interaction-channel-busy");
        }

        if (context.PromotionOpen)
        {
            return (ZeroOpportunityStatus.Deferred, "promotion-selection-open");
        }

        if (context.HigherPriorityInteractionActive)
        {
            return (ZeroOpportunityStatus.Deferred, "higher-priority-interaction");
        }

        if (context.UnderTimePressure)
        {
            return (ZeroOpportunityStatus.Suppressed, "time-pressure");
        }

        if (context.PlayerRecentlyDismissed &&
            !opportunity.ExplicitRequest &&
            opportunity.Category != ZeroOpportunityCategory.ExplicitRequest)
        {
            return (ZeroOpportunityStatus.Suppressed, "recently-dismissed");
        }

        if (context.SameConceptRecentlyExplained &&
            opportunity.Category is not (ZeroOpportunityCategory.ExplicitRequest or
                ZeroOpportunityCategory.Reinforcement))
        {
            return (ZeroOpportunityStatus.Suppressed, "same-concept-recently-explained");
        }

        var pace = pacing.Evaluate(opportunity, context);
        return (pace.Status, pace.Reason);
    }

    private static bool WasIntroduced(
        ZeroEducationalOpportunity opportunity,
        ZeroCurriculumContext context) =>
        context.Knowledge.TryGetValue(opportunity.ConceptId, out var record) &&
        record.IntroducedAtUtc is not null;

    private static string BuildTrace(
        ZeroEducationalOpportunity? selected,
        IReadOnlyList<ZeroCurriculumCandidate> candidates)
    {
        var lines = new List<string>
        {
            $"curriculum-evaluation selected={selected?.ConceptId ?? "none"} " +
                $"category={selected?.Category.ToString() ?? "-"}",
        };
        lines.AddRange(candidates.Select(candidate =>
            $"candidate={candidate.Opportunity.ConceptId} " +
            $"category={candidate.Opportunity.Category} priority={candidate.Priority} " +
            $"status={candidate.Status.ToString().ToLowerInvariant()} reason={candidate.Reason}"));
        return string.Join("\n", lines);
    }
}

/// <summary>
/// Evidence dimensions are projections of durable facts, not a mastery score.
/// Recognition and application never become verbal recall.
/// </summary>
public sealed record ZeroConceptKnowledge(
    string ConceptId,
    bool Exposed,
    bool DeclarativeUnderstanding,
    bool Recognition,
    bool Application,
    bool Retention,
    bool ReinforcementNeeded,
    int ApplicationSuccesses,
    int ApplicationFailures,
    int AmbiguousVerbalAnswers,
    int IndependentApplicationSuccesses = 0,
    int IndependentApplicationFailures = 0)
{
    public static ZeroConceptKnowledge From(
        ZeroConceptRecord record,
        IEnumerable<ZeroConceptAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(record);
        var items = (attempts ?? Array.Empty<ZeroConceptAttempt>())
            .Where(item => string.Equals(item.ConceptId, record.ConceptId, StringComparison.Ordinal))
            .ToArray();
        return new ZeroConceptKnowledge(
            record.ConceptId,
            record.IntroducedAtUtc is not null,
            items.Any(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.VerbalRecall &&
                item.Result == ZeroConceptAttemptResult.Correct),
            items.Any(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.Recognition &&
                item.Result == ZeroConceptAttemptResult.Correct),
            items.Any(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.Application &&
                item.Result == ZeroConceptAttemptResult.Correct),
            record.LastQualifiedRecallAtUtc is not null,
            record.RecallStatus == ZeroConceptRecallStatus.NeedsReinforcement,
            items.Count(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.Application &&
                item.Result == ZeroConceptAttemptResult.Correct),
            items.Count(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.Application &&
                item.Result is ZeroConceptAttemptResult.Incorrect or ZeroConceptAttemptResult.Partial),
            items.Count(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.VerbalRecall &&
                item.Result == ZeroConceptAttemptResult.Ambiguous),
            items.Count(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.Application &&
                item.Result == ZeroConceptAttemptResult.Correct &&
                !item.Assisted &&
                (item.AssistanceEventIds is null || item.AssistanceEventIds.Count == 0)),
            items.Count(item =>
                item.EvidenceKind == ZeroConceptEvidenceKind.Application &&
                item.Result is ZeroConceptAttemptResult.Incorrect or ZeroConceptAttemptResult.Partial &&
                !item.Assisted &&
                (item.AssistanceEventIds is null || item.AssistanceEventIds.Count == 0)));
    }
}
