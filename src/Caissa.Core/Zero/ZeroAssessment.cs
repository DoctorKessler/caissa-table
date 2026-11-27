using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Caissa.Core.Zero;

/// <summary>
/// One verified opportunity actually presented to the player. The opportunity
/// keeps the observations that support it so an aggregate can be inspected and
/// rebuilt rather than trusted as unexplainable prose.
/// </summary>
public sealed record ZeroAssessmentOpportunity(
    string OpportunityId,
    string SessionId,
    int BoardRevision,
    int Ply,
    string? MoveUci,
    string? MoveSan,
    ZeroSkillDimension Dimension,
    ZeroOpportunityOutcome Outcome,
    bool Assisted,
    ZeroAssistanceLevel AssistanceLevel,
    string Reason,
    IReadOnlyList<string> ObservationIds,
    string UnderlyingKey);

/// <summary>
/// One bounded behaviour pattern over verified opportunities. These are
/// descriptions of moves and sequences, never claims about courage, intent or
/// personality.
/// </summary>
public sealed record ZeroStrategicObservation(
    string Kind,
    string Summary,
    IReadOnlyList<string> ObservationIds,
    IReadOnlyList<string> Limitations);

/// <summary>Evidence counts for one skill dimension in the current session.</summary>
public sealed record ZeroSkillAssessment(
    ZeroSkillDimension Dimension,
    int Opportunities,
    int Successful,
    int SuccessfulAlternatives,
    int Missed,
    int Unsuccessful,
    int Ambiguous,
    int Insufficient,
    int Assisted,
    IReadOnlyList<string> ObservationIds,
    string Summary)
{
    /// <summary>False when no verified opportunity tested this dimension.</summary>
    public bool HasSufficientEvidence => Opportunities > 0 && Insufficient < Opportunities;
}

/// <summary>
/// The bounded assessment shown by the game and handed to Zero. It is derived
/// only from verified opportunities; it is not a competitive rating and it makes
/// no claim about personality, courage, intelligence or intention.
/// </summary>
public sealed record ZeroAssessmentSummary(
    string SessionId,
    int BoardRevision,
    IReadOnlyList<ZeroSkillAssessment> Skills,
    IReadOnlyList<string> ObservedStrengths,
    IReadOnlyList<string> ObservedWeaknesses,
    IReadOnlyList<string> RecurringMistakeCategories,
    IReadOnlyList<string> Examples,
    string RecommendedTrainingFocus,
    int OpportunityCount,
    int AssistedOpportunities,
    int IndependentOpportunities,
    IReadOnlyList<string> Limitations,
    bool SufficientEvidence,
    IReadOnlyList<ZeroStrategicObservation>? StrategicObservations = null)
{
    /// <summary>A concise deterministic explanation of the same data.</summary>
    public string ToSummaryText()
    {
        if (!SufficientEvidence)
        {
            return "Assessment: insufficient verified opportunities in this match. " +
                "No skill score has been invented.";
        }

        var strengths = ObservedStrengths.Count == 0
            ? "none established"
            : string.Join(", ", ObservedStrengths);
        var weaknesses = ObservedWeaknesses.Count == 0
            ? "none established"
            : string.Join(", ", ObservedWeaknesses);
        var assistance = $"Assistance: {IndependentOpportunities} independent and " +
            $"{AssistedOpportunities} assisted opportunit" +
            (IndependentOpportunities + AssistedOpportunities == 1 ? "y." : "ies.");
        return $"Assessment from {OpportunityCount} verified opportunit" +
            (OpportunityCount == 1 ? "y. " : "ies. ") +
            $"Observed strengths: {strengths}. Observed weaknesses: {weaknesses}. " +
            $"Recommended focus: {RecommendedTrainingFocus}. {assistance}";
    }
}

/// <summary>
/// Turns verified observation opportunities into skill evidence. Duplicate
/// opportunities are keyed by their underlying tactical/positional identity, not
/// by the board revision, so the same position cannot be counted again merely
/// because a ply changed.
/// </summary>
public static class ZeroAssessmentBuilder
{
    /// <summary>Build an aggregate for the observations supplied by the game.</summary>
    public static ZeroAssessmentSummary Build(
        string sessionId,
        int boardRevision,
        IEnumerable<ZeroObservation> observations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(observations);

        var all = observations
            .Where(observation => observation is not null)
            .OrderBy(observation => observation.BoardRevision)
            .ThenBy(observation => observation.ObservationId, StringComparer.Ordinal)
            .ToArray();
        var opportunities = new List<ZeroAssessmentOpportunity>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var observation in all)
        {
            if (observation.OpportunityOutcome is not { } outcome ||
                observation.Status is ZeroObservationStatus.Unsupported)
            {
                continue;
            }

            foreach (var dimension in observation.SkillCategories.Distinct())
            {
                var key = (observation.UnderlyingKey ?? observation.ObservationId) +
                    ":" + dimension;
                if (!seen.Add(key))
                {
                    continue;
                }

                opportunities.Add(new ZeroAssessmentOpportunity(
                    "opp_" + observation.ObservationId + "_" + Wire(dimension),
                    observation.SessionId,
                    observation.BoardRevision,
                    observation.Ply,
                    observation.MoveUci,
                    observation.MoveSan,
                    dimension,
                    outcome,
                    observation.Assisted,
                    observation.AssistanceLevel,
                    observation.Summary,
                    new[] { observation.ObservationId },
                    observation.UnderlyingKey ?? observation.ObservationId));
            }
        }

        var skills = Enum.GetValues<ZeroSkillDimension>()
            .Select(dimension => Summarize(dimension, opportunities))
            .ToArray();
        var observedStrengths = skills
            .Where(skill => skill.HasSufficientEvidence &&
                skill.Successful + skill.SuccessfulAlternatives > 0 &&
                skill.Missed + skill.Unsuccessful == 0)
            .Select(skill => Name(skill.Dimension))
            .ToArray();
        var observedWeaknesses = skills
            .Where(skill => skill.Missed + skill.Unsuccessful > 0)
            .OrderByDescending(skill => skill.Missed + skill.Unsuccessful)
            .Select(skill => Name(skill.Dimension))
            .ToArray();
        var recurring = all
            .Where(observation => observation.OpportunityOutcome is
                ZeroOpportunityOutcome.Missed or ZeroOpportunityOutcome.Unsuccessful)
            .GroupBy(observation => observation.MistakeCategory ?? Name(observation.Kind))
            .OrderByDescending(group => group.Count())
            .Select(group => $"{group.Key} ({(group.Count() == 1 ? "1 opportunity" : group.Count() + " opportunities")})")
            .ToArray();
        var examples = all
            .Where(observation => observation.OpportunityOutcome is not null)
            .Select(observation => observation.MoveSan is { Length: > 0 } san
                ? $"{san}: {observation.Summary}"
                : observation.Summary)
            .Distinct(StringComparer.Ordinal)
            .Take(3)
            .ToArray();
        var focus = skills
            .Where(skill => skill.Missed + skill.Unsuccessful > 0)
            .OrderByDescending(skill => skill.Missed + skill.Unsuccessful)
            .ThenBy(skill => skill.Dimension)
            .Select(skill => Name(skill.Dimension))
            .FirstOrDefault()
            ?? (skills.Any(skill => skill.Insufficient > 0)
                ? "Gather more verified opportunities before scoring a skill"
                : "Continue with the current training focus");
        var opportunityCount = opportunities.Count;
        var independent = opportunities.Count(item => !item.Assisted);
        var assisted = opportunities.Count(item => item.Assisted);
        var sufficient = opportunityCount > 0 &&
            opportunities.Any(item => item.Outcome is not ZeroOpportunityOutcome.Insufficient);
        var strategic = BuildStrategicObservations(opportunities);

        return new ZeroAssessmentSummary(
            sessionId,
            boardRevision,
            skills,
            observedStrengths,
            observedWeaknesses,
            recurring,
            examples,
            focus,
            opportunityCount,
            assisted,
            independent,
            new[]
            {
                "Counts come only from verified opportunities in this match.",
                "Thresholds are configurable heuristics, not a universal centipawn-to-skill conversion.",
                "Geometric forks and pins are not counted as successful tactics.",
                "The assessment is separate from Glicko-2 competitive rating.",
                "Assisted opportunities are reported separately and are not independent proof.",
            },
            sufficient,
            strategic);
    }

    private static IReadOnlyList<ZeroStrategicObservation> BuildStrategicObservations(
        IReadOnlyList<ZeroAssessmentOpportunity> opportunities)
    {
        var ordered = opportunities
            .OrderBy(item => item.BoardRevision)
            .ThenBy(item => item.Dimension)
            .ToArray();
        var results = new List<ZeroStrategicObservation>();
        for (var index = 1; index < ordered.Length; index++)
        {
            var previous = ordered[index - 1];
            var current = ordered[index];
            if (previous.Outcome is not (ZeroOpportunityOutcome.Unsuccessful or
                    ZeroOpportunityOutcome.Missed) ||
                current.Outcome is not (ZeroOpportunityOutcome.Successful or
                    ZeroOpportunityOutcome.SuccessfulAlternative) ||
                current.BoardRevision > previous.BoardRevision + 2)
            {
                continue;
            }

            results.Add(new ZeroStrategicObservation(
                "recovery_after_error",
                "After an unsuccessful classified decision, a later classified decision " +
                "in the next two board revisions was successful.",
                previous.ObservationIds.Concat(current.ObservationIds)
                    .Distinct(StringComparer.Ordinal).ToArray(),
                new[]
                {
                    "This describes move outcomes, not resilience or intent.",
                    "A different position or an easier opportunity may explain the result.",
                }));
            break;
        }

        var alternative = opportunities.FirstOrDefault(item =>
            item.Outcome == ZeroOpportunityOutcome.SuccessfulAlternative);
        if (alternative is not null)
        {
            results.Add(new ZeroStrategicObservation(
                "effective_alternative",
                "At least one verified decision used a successful alternative to the " +
                "engine's first choice.",
                alternative.ObservationIds,
                new[] { "The engine's first choice is not the only reasonable move." }));
        }

        if (opportunities.Any(item => item.Assisted) &&
            opportunities.Any(item => !item.Assisted))
        {
            results.Add(new ZeroStrategicObservation(
                "assistance_mix",
                "This match contains both assisted and independent classified decisions.",
                opportunities.SelectMany(item => item.ObservationIds)
                    .Distinct(StringComparer.Ordinal).ToArray(),
                new[] { "Assisted outcomes are not independent proof of recognition." }));
        }

        return results;
    }

    private static ZeroSkillAssessment Summarize(
        ZeroSkillDimension dimension,
        IReadOnlyList<ZeroAssessmentOpportunity> opportunities)
    {
        var relevant = opportunities.Where(item => item.Dimension == dimension).ToArray();
        if (relevant.Length == 0)
        {
            return new ZeroSkillAssessment(
                dimension, 0, 0, 0, 0, 0, 0, 0, 0,
                Array.Empty<string>(),
                $"{Name(dimension)}: insufficient verified opportunities.");
        }

        var insufficient = relevant.Count(item => item.Outcome == ZeroOpportunityOutcome.Insufficient);
        var summary = insufficient == relevant.Length
            ? $"{Name(dimension)}: insufficient analysis, not a score."
            : $"{Name(dimension)}: {relevant.Length} verified opportunit" +
                (relevant.Length == 1 ? "y." : "ies.");
        return new ZeroSkillAssessment(
            dimension,
            relevant.Length,
            relevant.Count(item => item.Outcome == ZeroOpportunityOutcome.Successful),
            relevant.Count(item => item.Outcome == ZeroOpportunityOutcome.SuccessfulAlternative),
            relevant.Count(item => item.Outcome == ZeroOpportunityOutcome.Missed),
            relevant.Count(item => item.Outcome == ZeroOpportunityOutcome.Unsuccessful),
            relevant.Count(item => item.Outcome == ZeroOpportunityOutcome.Ambiguous),
            insufficient,
            relevant.Count(item => item.Assisted),
            relevant.SelectMany(item => item.ObservationIds).Distinct(StringComparer.Ordinal).ToArray(),
            summary);
    }

    /// <summary>Stable snake-case dimension name for evidence and UI.</summary>
    public static string Wire(ZeroSkillDimension dimension) => dimension switch
    {
        ZeroSkillDimension.OpeningFundamentals => "opening_fundamentals",
        ZeroSkillDimension.TacticalRecognition => "tactical_recognition",
        ZeroSkillDimension.ImmediateThreatAwareness => "immediate_threat_awareness",
        ZeroSkillDimension.KingSafety => "king_safety",
        ZeroSkillDimension.DefensiveDecisionMaking => "defensive_decision_making",
        ZeroSkillDimension.AdvantagePreservation => "advantage_preservation",
        ZeroSkillDimension.PositionalUnderstanding => "positional_understanding",
        ZeroSkillDimension.PieceCoordination => "piece_coordination",
        ZeroSkillDimension.AdvantageConversion => "advantage_conversion",
        ZeroSkillDimension.EndgameTechnique => "endgame_technique",
        ZeroSkillDimension.CalculationQuality => "calculation_quality",
        ZeroSkillDimension.Adaptability => "adaptability",
        _ => "unknown",
    };

    private static string Name(ZeroSkillDimension dimension) =>
        Wire(dimension).Replace('_', ' ');

    private static string Name(ZeroObservationKind kind) => kind switch
    {
        ZeroObservationKind.MoveQuality => "move quality",
        ZeroObservationKind.KnightForkGeometry => "knight fork geometry",
        ZeroObservationKind.AbsolutePinGeometry => "absolute pin geometry",
        ZeroObservationKind.ImmediateThreat => "immediate threats",
        _ => kind.ToString(),
    };
}

/// <summary>
/// In-memory, per-session assessment ledger. It is deliberately not persistent
/// relationship memory; a new match starts with no observations from the old one.
/// </summary>
public sealed class ZeroAssessmentTracker
{
    private readonly List<ZeroObservation> _observations = new();
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private string _sessionId;

    public ZeroAssessmentTracker(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        _sessionId = sessionId;
    }

    public string SessionId => _sessionId;

    public IReadOnlyList<ZeroObservation> Observations => _observations;

    public void BeginSession(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        _sessionId = sessionId;
        _observations.Clear();
        _ids.Clear();
    }

    /// <summary>Add one observation once; duplicate observations are ignored.</summary>
    public bool Record(ZeroObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (!string.Equals(observation.SessionId, _sessionId, StringComparison.Ordinal))
        {
            return false;
        }

        if (!_ids.Add(observation.ObservationId))
        {
            return false;
        }

        _observations.Add(observation);
        return true;
    }

    public ZeroAssessmentSummary Build(int boardRevision) =>
        ZeroAssessmentBuilder.Build(_sessionId, boardRevision, _observations);

    public void Reset() => BeginSession(_sessionId);
}
