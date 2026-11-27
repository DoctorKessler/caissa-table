using System;
using System.Collections.Generic;
using System.Linq;

namespace CaissaGame.Runtime;

/// <summary>The standardized lifecycle exposed by the game's runtime services.</summary>
public enum RuntimeServiceState
{
    Offline,
    Starting,
    Loading,
    WarmingUp,
    Ready,
    Busy,
    Degraded,
    Failed,
    Stopping,
}

/// <summary>One immutable service-readiness observation for UI and diagnostics.</summary>
public sealed record RuntimeServiceSnapshot(
    string Service,
    RuntimeServiceState State,
    string Detail,
    bool Owned,
    DateTimeOffset UpdatedAtUtc)
{
    public bool Ready => State == RuntimeServiceState.Ready;
}

/// <summary>
/// Small, dependency-free readiness registry. The game owns the transitions; a
/// provider never discovers or starts anything. It is intentionally not a
/// process manager and never terminates a service.
/// </summary>
public sealed class RuntimeReadiness
{
    private static readonly string[] DisplayOrder = { "llm", "tts", "chess" };
    private readonly Dictionary<string, RuntimeServiceSnapshot> _services =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Record one transition. Detail must not contain secrets.</summary>
    public void Mark(
        string service,
        RuntimeServiceState state,
        string detail = "",
        bool owned = false)
    {
        if (string.IsNullOrWhiteSpace(service))
        {
            throw new ArgumentException("service is required", nameof(service));
        }

        _services[service.Trim()] = new RuntimeServiceSnapshot(
            service.Trim(),
            state,
            detail ?? string.Empty,
            owned,
            DateTimeOffset.UtcNow);
    }

    /// <summary>Read one service, or null when it has not been observed yet.</summary>
    public RuntimeServiceSnapshot? Get(string service) =>
        _services.TryGetValue(service, out var snapshot) ? snapshot : null;

    public bool IsReady(string service) => Get(service)?.Ready == true;

    /// <summary>Stable one-line summary for the player-facing services label.</summary>
    public string Summary
    {
        get
        {
            if (_services.Count == 0)
            {
                return "services: starting";
            }

            var ordered = DisplayOrder
                .Select(Get)
                .Where(snapshot => snapshot is not null)
                .Cast<RuntimeServiceSnapshot>()
                .Concat(_services.Values
                    .Where(snapshot => !DisplayOrder.Contains(snapshot.Service, StringComparer.OrdinalIgnoreCase))
                    .OrderBy(snapshot => snapshot.Service, StringComparer.Ordinal));
            return "services: " + string.Join(
                " · ",
                ordered.Select(snapshot =>
                    $"{snapshot.Service} {Label(snapshot.State)}" +
                    (string.IsNullOrWhiteSpace(snapshot.Detail) ? string.Empty : $" ({snapshot.Detail})")));
        }
    }

    /// <summary>Compact diagnostic block with ownership and transition time.</summary>
    public string Describe()
    {
        if (_services.Count == 0)
        {
            return "runtime: unobserved";
        }

        return string.Join(
            "\n",
            _services.Values
                .OrderBy(snapshot => Array.IndexOf(DisplayOrder, snapshot.Service) is var index && index >= 0
                    ? index
                    : int.MaxValue)
                .ThenBy(snapshot => snapshot.Service, StringComparer.Ordinal)
                .Select(snapshot =>
                    $"runtime {snapshot.Service}: {Label(snapshot.State)} · " +
                    $"owned {snapshot.Owned} · {snapshot.Detail} · " +
                    $"{snapshot.UpdatedAtUtc:HH:mm:ss}Z"));
    }

    public static string Label(RuntimeServiceState state) => state switch
    {
        RuntimeServiceState.Offline => "offline",
        RuntimeServiceState.Starting => "starting",
        RuntimeServiceState.Loading => "loading",
        RuntimeServiceState.WarmingUp => "warming",
        RuntimeServiceState.Ready => "ready",
        RuntimeServiceState.Busy => "busy",
        RuntimeServiceState.Degraded => "degraded",
        RuntimeServiceState.Failed => "failed",
        RuntimeServiceState.Stopping => "stopping",
        _ => "unknown",
    };
}
