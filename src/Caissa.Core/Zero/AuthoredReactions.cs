using System;
using System.Collections.Generic;
using System.Linq;

namespace Caissa.Core.Zero;

/// <summary>One short authored reaction. Its gate is data, never a model choice.</summary>
public sealed class AuthoredReaction
{
    public string ReactionId { get; init; } = string.Empty;
    public string Trigger { get; init; } = string.Empty;
    public string FactKey { get; init; } = string.Empty;
    public string Activation { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public string Emotion { get; init; } = string.Empty;
    public string Intent { get; init; } = string.Empty;
    public string? PoseId { get; init; }
    public string? ClipId { get; init; }
    public int Priority { get; init; }
    public long CooldownMs { get; init; }
    public double Weight { get; init; } = 1.0;
    public string RepeatPolicy { get; init; } = "repeatable";
    public int MaxPerSession { get; init; }
    public List<string> ProhibitedWhen { get; init; } = new();
    public bool RequireCurrentRevision { get; init; } = true;
}

/// <summary>
/// Deterministic selector for authored reactions. Selection is priority, then
/// weight, then stable id; it never consults a model. Cooldowns, repeat policy
/// and the current board revision are enforced here.
/// </summary>
public sealed class AuthoredReactionRegistry
{
    /// <summary>
    /// The only facts a reaction may use for one event. A reaction is dormant
    /// unless its fact is present; a prohibited condition suppresses it entirely.
    /// </summary>
    private sealed record ReactionQuery(
        string EventKey,
        IReadOnlySet<string> VerifiedFactKeys,
        IReadOnlySet<string> ActiveConditions,
        string SessionId,
        int BoardRevision);

    private sealed class DeliveryState
    {
        public long LastDeliveredMs { get; set; }
        public int Count { get; set; }
    }

    private static readonly HashSet<string> Activations = new(StringComparer.Ordinal)
    {
        "requires-verified-fact",
        "player-request",
        "session-event",
        "service-event",
    };

    private static readonly HashSet<string> RepeatPolicies = new(StringComparer.Ordinal)
    {
        "repeatable",
        "cooldown",
        "once_per_session",
    };

    private readonly IReadOnlyList<AuthoredReaction> _reactions;
    private readonly Dictionary<string, DeliveryState> _delivered = new(StringComparer.Ordinal);
    private string _sessionId = string.Empty;
    private int _boardRevision = -1;

    public AuthoredReactionRegistry(
        IEnumerable<AuthoredReaction> reactions,
        string clipDirectory = "",
        IReadOnlySet<string>? allowedPoseIds = null)
    {
        ArgumentNullException.ThrowIfNull(reactions);
        _reactions = reactions.ToArray();
        ClipDirectory = clipDirectory ?? string.Empty;
        var errors = Validate(_reactions, allowedPoseIds);
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                "invalid authored reaction registry: " + string.Join("; ", errors),
                nameof(reactions));
        }
    }

    public IReadOnlyList<AuthoredReaction> Reactions => _reactions;
    public string ClipDirectory { get; }

    public void BeginSession(string sessionId, int boardRevision)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("sessionId is required", nameof(sessionId));
        }

        _sessionId = sessionId;
        _boardRevision = boardRevision;
        _delivered.Clear();
    }

    public void UpdateBoardRevision(int boardRevision) => _boardRevision = boardRevision;

    public AuthoredReaction? Select(
        string eventKey,
        IEnumerable<string> verifiedFactKeys,
        IEnumerable<string>? activeConditions,
        string sessionId,
        int boardRevision,
        long nowMs)
    {
        var query = new ReactionQuery(
            eventKey,
            new HashSet<string>(verifiedFactKeys, StringComparer.Ordinal),
            new HashSet<string>(
                activeConditions ?? Array.Empty<string>(),
                StringComparer.Ordinal),
            sessionId,
            boardRevision);
        if (!string.Equals(query.SessionId, _sessionId, StringComparison.Ordinal))
        {
            return null;
        }

        return _reactions
            .Where(reaction => string.Equals(
                reaction.Trigger, query.EventKey, StringComparison.Ordinal))
            .Where(reaction => Eligible(reaction, query, nowMs))
            .OrderByDescending(reaction => reaction.Priority)
            .ThenByDescending(reaction => reaction.Weight)
            .ThenBy(reaction => reaction.ReactionId, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>Record delivery so cooldowns and once-per-session rules apply.</summary>
    public void RecordDelivered(AuthoredReaction reaction, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(reaction);
        if (!_delivered.TryGetValue(reaction.ReactionId, out var state))
        {
            state = new DeliveryState();
            _delivered[reaction.ReactionId] = state;
        }

        state.LastDeliveredMs = nowMs;
        state.Count++;
    }

    /// <summary>Validation used by the loader, tests and the smoke harness.</summary>
    public static IReadOnlyList<string> Validate(
        IEnumerable<AuthoredReaction>? reactions,
        IReadOnlySet<string>? allowedPoseIds = null)
    {
        var errors = new List<string>();
        if (reactions is null)
        {
            errors.Add("reaction list is null");
            return errors;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var reaction in reactions)
        {
            count++;
            if (reaction is null)
            {
                errors.Add("reaction list contains a null entry");
                continue;
            }

            if (string.IsNullOrWhiteSpace(reaction.ReactionId) ||
                !ids.Add(reaction.ReactionId))
            {
                errors.Add($"reaction {count}: reaction_id is missing or duplicated");
            }

            if (string.IsNullOrWhiteSpace(reaction.Trigger))
            {
                errors.Add($"{reaction.ReactionId}: trigger is required");
            }

            if (string.IsNullOrWhiteSpace(reaction.FactKey))
            {
                errors.Add($"{reaction.ReactionId}: fact_key is required");
            }

            if (!Activations.Contains(reaction.Activation))
            {
                errors.Add($"{reaction.ReactionId}: unknown activation '{reaction.Activation}'");
            }

            if (string.IsNullOrWhiteSpace(reaction.Text))
            {
                errors.Add($"{reaction.ReactionId}: text is required");
            }

            if (string.IsNullOrWhiteSpace(reaction.Emotion) ||
                string.IsNullOrWhiteSpace(reaction.Intent))
            {
                errors.Add($"{reaction.ReactionId}: emotion and intent are required");
            }

            if (string.IsNullOrWhiteSpace(reaction.PoseId))
            {
                errors.Add($"{reaction.ReactionId}: pose_id is required");
            }
            else if (allowedPoseIds is { Count: > 0 } &&
                !allowedPoseIds.Contains(reaction.PoseId!))
            {
                errors.Add(
                    $"{reaction.ReactionId}: pose_id '{reaction.PoseId}' is not registered");
            }

            if (reaction.CooldownMs < 0)
            {
                errors.Add($"{reaction.ReactionId}: cooldown_ms must be non-negative");
            }

            if (double.IsNaN(reaction.Weight) || reaction.Weight <= 0)
            {
                errors.Add($"{reaction.ReactionId}: weight must be positive");
            }

            if (reaction.MaxPerSession < 0)
            {
                errors.Add($"{reaction.ReactionId}: max_per_session must be non-negative");
            }

            if (!RepeatPolicies.Contains(reaction.RepeatPolicy))
            {
                errors.Add(
                    $"{reaction.ReactionId}: unknown repeat_policy '{reaction.RepeatPolicy}'");
            }
        }

        if (count == 0)
        {
            errors.Add("reaction registry is empty");
        }

        return errors;
    }

    private bool Eligible(
        AuthoredReaction reaction,
        ReactionQuery query,
        long nowMs)
    {
        // Every activation needs its fact. A session or service event is itself
        // the verified fact; it is not permission to improvise without one.
        if (!query.VerifiedFactKeys.Contains(reaction.FactKey))
        {
            return false;
        }

        if (reaction.ProhibitedWhen.Any(condition =>
            query.ActiveConditions.Contains(condition)))
        {
            return false;
        }

        if (reaction.RequireCurrentRevision && query.BoardRevision != _boardRevision)
        {
            return false;
        }

        _delivered.TryGetValue(reaction.ReactionId, out var delivered);
        if (reaction.RepeatPolicy == "once_per_session" && delivered is { Count: > 0 })
        {
            return false;
        }

        if (reaction.MaxPerSession > 0 &&
            delivered is not null &&
            delivered.Count >= reaction.MaxPerSession)
        {
            return false;
        }

        return delivered is null ||
            reaction.CooldownMs <= 0 ||
            nowMs - delivered.LastDeliveredMs >= reaction.CooldownMs;
    }
}
