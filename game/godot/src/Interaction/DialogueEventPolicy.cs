using System;
using System.Collections.Generic;

namespace CaissaGame.Interaction;

/// <summary>
/// Configurable timing and interruption rules. Durations are milliseconds so the
/// policy is deterministic and testable with an injected clock.
/// </summary>
public sealed record DialoguePolicySettings(
    long PlayerMoveCooldownMs = 12_000,
    long InactivityIdleMs = 30_000,
    long InactivityCooldownMs = 60_000,
    bool InactivityEnabled = false,
    int InterruptMargin = 5,
    int MaxQueueDepth = 2);

/// <summary>
/// Deterministic gate between gameplay events and dialogue generation. It never
/// reads the clock, game state or engine output; the caller supplies the time,
/// significance and current priority. Routine selection and UI events never
/// call it.
/// </summary>
public sealed class DialogueEventPolicy
{
    private readonly DialoguePolicySettings _settings;
    private readonly Dictionary<DialogueTrigger, long> _lastDeliveredMs = new();
    private string _sessionId = string.Empty;
    private bool _sessionStartDelivered;
    private bool _matchCompletionDelivered;
    private long _lastActivityMs;

    public DialogueEventPolicy(DialoguePolicySettings? settings = null)
    {
        _settings = settings ?? new DialoguePolicySettings();
        if (_settings.InterruptMargin < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings), "InterruptMargin must be non-negative");
        }

        if (_settings.MaxQueueDepth < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings), "MaxQueueDepth must be non-negative");
        }
    }

    public DialoguePolicySettings Settings => _settings;

    public int MaxQueueDepth => _settings.MaxQueueDepth;
    public long PlayerMoveCooldownMs => _settings.PlayerMoveCooldownMs;
    public long InactivityIdleMs => _settings.InactivityIdleMs;
    public long InactivityCooldownMs => _settings.InactivityCooldownMs;
    public bool InactivityEnabled => _settings.InactivityEnabled;

    /// <summary>Reset per-session state. A stale request from an older session is denied.</summary>
    public void BeginSession(string sessionId, long nowMs)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("sessionId is required", nameof(sessionId));
        }

        _sessionId = sessionId;
        _lastDeliveredMs.Clear();
        _sessionStartDelivered = false;
        _matchCompletionDelivered = false;
        _lastActivityMs = nowMs;
    }

    /// <summary>Record genuine player interaction; inactivity is measured from here.</summary>
    public void MarkActivity(long nowMs)
    {
        _lastActivityMs = nowMs;
    }

    /// <summary>
    /// Decide whether a request may run. <paramref name="activePriority"/> is zero
    /// when no transaction is active. A direct question and a new session/match
    /// event may interrupt lower-priority work; ordinary commentary queues.
    /// </summary>
    public InteractionPolicyDecision Evaluate(
        CharacterDialogueRequest request,
        int activePriority,
        long nowMs)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(request.SessionId, _sessionId, StringComparison.Ordinal))
        {
            return Denied("session-mismatch", request);
        }

        var priority = request.Priority;
        switch (request.Trigger)
        {
            case DialogueTrigger.SessionStart:
                if (_sessionStartDelivered)
                {
                    return Denied("session-start-already-delivered", request);
                }

                break;
            case DialogueTrigger.MatchCompletion:
                if (_matchCompletionDelivered)
                {
                    return Denied("match-completion-already-delivered", request);
                }

                break;
            case DialogueTrigger.PlayerMove:
                if (!request.Significant)
                {
                    return Denied("routine-move", request);
                }

                if (CooldownRemainingMs(DialogueTrigger.PlayerMove, nowMs) > 0)
                {
                    return Denied("player-move-cooldown", request);
                }

                break;
            case DialogueTrigger.Inactivity:
                if (!_settings.InactivityEnabled)
                {
                    return Denied("inactivity-disabled", request);
                }

                if (!string.IsNullOrWhiteSpace(request.Facts.Result))
                {
                    return Denied("game-over", request);
                }

                if (nowMs - _lastActivityMs < _settings.InactivityIdleMs)
                {
                    return Denied("player-still-active", request);
                }

                if (CooldownRemainingMs(DialogueTrigger.Inactivity, nowMs) > 0)
                {
                    return Denied("inactivity-cooldown", request);
                }

                break;
            case DialogueTrigger.DirectQuestion:
            case DialogueTrigger.AssistanceRequest:
            case DialogueTrigger.AuthoredSequence:
            case DialogueTrigger.AuthoredReaction:
                break;
            default:
                return Denied("unknown-trigger", request);
        }

        var interrupts = activePriority > 0 && ShouldInterrupt(activePriority, priority);
        return new InteractionPolicyDecision(
            true,
            "allowed",
            priority,
            CooldownRemainingMs(request.Trigger, nowMs),
            interrupts);
    }

    /// <summary>Record a delivered trigger so cooldowns and one-shot events apply.</summary>
    public void RecordDelivered(DialogueTrigger trigger, long nowMs)
    {
        _lastDeliveredMs[trigger] = nowMs;
        if (trigger == DialogueTrigger.SessionStart)
        {
            _sessionStartDelivered = true;
        }
        else if (trigger == DialogueTrigger.MatchCompletion)
        {
            _matchCompletionDelivered = true;
        }
    }

    /// <summary>Remaining cooldown for a trigger, or zero when it may fire.</summary>
    public long CooldownRemainingMs(DialogueTrigger trigger, long nowMs)
    {
        if (!_lastDeliveredMs.TryGetValue(trigger, out var last))
        {
            return 0;
        }

        var cooldown = trigger switch
        {
            DialogueTrigger.PlayerMove => _settings.PlayerMoveCooldownMs,
            DialogueTrigger.Inactivity => _settings.InactivityCooldownMs,
            _ => 0,
        };
        return Math.Max(0, cooldown - (nowMs - last));
    }

    private bool ShouldInterrupt(int activePriority, int newPriority)
    {
        if (newPriority <= activePriority)
        {
            return newPriority >= 100 && activePriority >= 100;
        }

        return newPriority >= 100 ||
            newPriority >= activePriority + _settings.InterruptMargin;
    }

    private static InteractionPolicyDecision Denied(
        string reason,
        CharacterDialogueRequest request) =>
        new(false, reason, request.Priority, 0, false);
}
