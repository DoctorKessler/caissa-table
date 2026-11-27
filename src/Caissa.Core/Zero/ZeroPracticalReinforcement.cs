using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Caissa.Core.Zero;

/// <summary>
/// Conservative thresholds for turning durable application failures into a
/// practical exercise recommendation. The policy is deliberately stricter than
/// a bare failure count: failures must be independent, graded application
/// evidence and must occur in distinct games. It never creates an introduction,
/// recall claim or exercise result.
/// </summary>
public sealed record ZeroPracticalReinforcementPolicy(
    int MinimumFailures = 2,
    int MinimumDistinctGames = 2,
    int MaximumFailuresExamined = 6)
{
    /// <summary>Validate the bounded policy before it is used by an adapter.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MinimumFailures < 2)
        {
            errors.Add("minimum_failures must be at least 2");
        }

        if (MinimumDistinctGames < 2)
        {
            errors.Add("minimum_distinct_games must be at least 2");
        }

        if (MaximumFailuresExamined < MinimumFailures)
        {
            errors.Add("maximum_failures_examined must be at least minimum_failures");
        }

        return errors;
    }
}

/// <summary>
/// One auditable practical-reinforcement decision. A null exercise means the
/// evidence did not identify a registered application exercise; the caller must
/// not substitute an unrelated exercise just to produce an interaction.
/// </summary>
public sealed record ZeroPracticalReinforcementAssessment(
    bool Eligible,
    string Reason,
    ZeroExerciseDefinition? Exercise,
    IReadOnlyList<ZeroConceptAttempt> QualifyingFailures)
{
    public string? ExerciseId => Exercise?.ExerciseId;

    /// <summary>
    /// Stable identity for the same evidence set. Repeated ticks, duplicate
    /// observations and a re-selection cannot create a second recommendation.
    /// </summary>
    public string? RecommendationId
    {
        get
        {
            if (Exercise is null || QualifyingFailures.Count == 0)
            {
                return null;
            }

            var identity = string.Join(
                "|",
                QualifyingFailures
                    .Select(item => item.AttemptId)
                    .OrderBy(item => item, StringComparer.Ordinal));
            var digest = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16]
                .ToLowerInvariant();
            return $"practical:{Exercise.ExerciseId}:{digest}";
        }
    }
}

/// <summary>
/// Pure production rule for practical reinforcement. It consumes the durable
/// concept record and attempts, uses only qualifying structured application
/// failures, and selects the registered application exercise that the player
/// actually failed. Geometric observations and unverified opportunities are
/// never inputs to this class.
/// </summary>
public static class ZeroPracticalReinforcement
{
    /// <summary>
    /// Evaluate one concept. The caller owns persistence and opportunity
    /// creation; this method only answers whether a recommendation is supported.
    /// </summary>
    public static ZeroPracticalReinforcementAssessment Evaluate(
        ZeroConceptDefinition concept,
        ZeroConceptRecord record,
        IEnumerable<ZeroConceptAttempt> attempts,
        ZeroPracticalReinforcementPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(concept);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(attempts);
        policy ??= new ZeroPracticalReinforcementPolicy();
        var policyErrors = policy.Validate();
        if (policyErrors.Count > 0)
        {
            return Assessment(false, string.Join("; ", policyErrors));
        }

        if (!string.Equals(concept.ConceptId, record.ConceptId, StringComparison.Ordinal))
        {
            return Assessment(false, "concept-record-mismatch");
        }

        if (record.IntroducedAtUtc is null)
        {
            return Assessment(false, "concept-not-introduced");
        }

        if (record.LastQualifiedRecallAtUtc is null)
        {
            return Assessment(false, "verbal-recall-not-demonstrated");
        }

        var ordered = (attempts ?? Array.Empty<ZeroConceptAttempt>())
            .Where(item => string.Equals(
                item.ConceptId,
                concept.ConceptId,
                StringComparison.Ordinal))
            .ToArray();
        var failures = ordered
            .Where(IsQualifyingApplicationFailure)
            .ToArray();
        if (failures.Length == 0)
        {
            return Assessment(false, "no-qualifying-application-failures");
        }

        // A later independent application success is direct evidence that the
        // demonstrated difficulty has been addressed. Do not keep recommending
        // practice simply because old failures remain in the ledger.
        var lastSuccess = ordered
            .Select((item, index) => (item, index))
            .Where(item => IsQualifyingApplicationSuccess(item.item))
            .Select(item => (int?)item.index)
            .LastOrDefault();
        var lastFailure = ordered
            .Select((item, index) => (item, index))
            .Where(item => IsQualifyingApplicationFailure(item.item))
            .Select(item => (int?)item.index)
            .LastOrDefault();
        if (lastSuccess is int successIndex &&
            (lastFailure is null || successIndex > lastFailure.Value))
        {
            return Assessment(false, "subsequent-application-success");
        }

        var window = failures
            .TakeLast(Math.Min(policy.MaximumFailuresExamined, failures.Length))
            .ToArray();
        if (window.Length < policy.MinimumFailures)
        {
            return Assessment(false, "insufficient-application-failures", window);
        }

        var distinctGames = window
            .Select(item => item.GameId)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (distinctGames < policy.MinimumDistinctGames)
        {
            return Assessment(false, "insufficient-distinct-games", window);
        }

        // Re-select the most recent registered exercise that itself has the
        // required failures across distinct games. Requiring failures on the
        // exact exercise prevents an unrelated drill (or two failures on two
        // different drills) from being presented as targeted reinforcement.
        var registered = (concept.Exercises ?? Array.Empty<ZeroExerciseDefinition>())
            .Where(item => item.IsActive &&
                item.EvidenceKind == ZeroConceptEvidenceKind.Application)
            .ToDictionary(item => item.ExerciseId, StringComparer.Ordinal);
        var exerciseGroups = window
            .Select((attempt, index) => (attempt, index))
            .Where(item => item.attempt.QuestionId is { } id &&
                registered.ContainsKey(id))
            .GroupBy(item => item.attempt.QuestionId!, StringComparer.Ordinal)
            .Select(group => (ExerciseId: group.Key, Items: group.ToArray()))
            .Where(group =>
                group.Items.Length >= policy.MinimumFailures &&
                group.Items
                    .Select(item => item.attempt.GameId)
                    .Distinct(StringComparer.Ordinal)
                    .Count() >= policy.MinimumDistinctGames)
            .OrderByDescending(group => group.Items.Max(item => item.index))
            .FirstOrDefault();
        if (exerciseGroups.ExerciseId is null ||
            !registered.TryGetValue(exerciseGroups.ExerciseId, out var exercise))
        {
            return Assessment(false, "no-addressing-application-exercise", window);
        }

        var qualifying = exerciseGroups.Items
            .OrderBy(item => item.index)
            .Select(item => item.attempt)
            .ToArray();
        return new ZeroPracticalReinforcementAssessment(
            true,
            "qualified-application-difficulty",
            exercise,
            qualifying);
    }

    /// <summary>
    /// Only independent, incorrect application attempts with live provenance
    /// qualify. Partial, ambiguous, assisted, replay and recognition attempts do
    /// not establish practical difficulty.
    /// </summary>
    public static bool IsQualifyingApplicationFailure(ZeroConceptAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return attempt.EvidenceKind == ZeroConceptEvidenceKind.Application &&
            attempt.Result == ZeroConceptAttemptResult.Incorrect &&
            !attempt.Assisted &&
            (attempt.AssistanceEventIds?.Count ?? 0) == 0 &&
            attempt.InputOrigin is not null &&
            attempt.InputOrigin != ZeroAnswerOrigin.Replay &&
            attempt.EvidenceMode is
                ZeroConceptEvidenceMode.StructuredExercise or
                ZeroConceptEvidenceMode.ObservedGameplay &&
            !string.IsNullOrWhiteSpace(attempt.GameId) &&
            !string.IsNullOrWhiteSpace(attempt.QuestionId);
    }

    /// <summary>A later independent application success clears practical need.</summary>
    public static bool IsQualifyingApplicationSuccess(ZeroConceptAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return attempt.EvidenceKind == ZeroConceptEvidenceKind.Application &&
            attempt.Result == ZeroConceptAttemptResult.Correct &&
            !attempt.Assisted &&
            (attempt.AssistanceEventIds?.Count ?? 0) == 0 &&
            attempt.InputOrigin is not null &&
            attempt.InputOrigin != ZeroAnswerOrigin.Replay &&
            attempt.EvidenceMode is
                ZeroConceptEvidenceMode.StructuredExercise or
                ZeroConceptEvidenceMode.ObservedGameplay;
    }

    private static ZeroPracticalReinforcementAssessment Assessment(
        bool eligible,
        string reason,
        IReadOnlyList<ZeroConceptAttempt>? failures = null) =>
        new(
            eligible,
            reason,
            null,
            failures ?? Array.Empty<ZeroConceptAttempt>());
}
