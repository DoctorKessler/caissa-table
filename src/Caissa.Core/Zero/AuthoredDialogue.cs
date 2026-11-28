using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Caissa.Core.Zero;

/// <summary>One authored, separately playable beat of a sequence.</summary>
public sealed class AuthoredBeat
{
    public string BeatId { get; init; } = string.Empty;
    public string ClipId { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public string Emotion { get; init; } = string.Empty;
    public string Intent { get; init; } = string.Empty;
    public string? PoseId { get; init; }
    public int PauseAfterMs { get; init; }
    /// <summary>When true, this line is displayed without synthesizing or loading a voice clip.</summary>
    public bool TextOnly { get; init; }
}

/// <summary>An ordered authored sequence loaded from data, never rewritten at runtime.</summary>
public sealed class AuthoredSequence
{
    public string SequenceId { get; init; } = string.Empty;
    public string Character { get; init; } = string.Empty;
    public string ClipDirectory { get; init; } = string.Empty;
    public List<AuthoredBeat> Beats { get; init; } = new();

    public IReadOnlyList<string> Validate(IReadOnlySet<string>? allowedPoseIds = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SequenceId))
        {
            errors.Add("sequence_id is required");
        }

        if (string.IsNullOrWhiteSpace(Character))
        {
            errors.Add("character is required");
        }

        if (string.IsNullOrWhiteSpace(ClipDirectory))
        {
            errors.Add("clip_directory is required");
        }

        if (Beats is null || Beats.Count == 0)
        {
            errors.Add("sequence has no beats");
            return errors;
        }

        var beatIds = new HashSet<string>(StringComparer.Ordinal);
        var clipIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < Beats.Count; index++)
        {
            var beat = Beats[index];
            if (beat is null)
            {
                errors.Add($"beat {index} is null");
                continue;
            }

            if (string.IsNullOrWhiteSpace(beat.BeatId) || !beatIds.Add(beat.BeatId))
            {
                errors.Add($"beat {index}: beat_id is missing or duplicated");
            }

            if (string.IsNullOrWhiteSpace(beat.ClipId) || !clipIds.Add(beat.ClipId))
            {
                errors.Add($"{beat.BeatId}: clip_id is missing or duplicated");
            }

            if (string.IsNullOrWhiteSpace(beat.Text))
            {
                errors.Add($"{beat.BeatId}: text is required");
            }

            if (string.IsNullOrWhiteSpace(beat.Emotion) ||
                string.IsNullOrWhiteSpace(beat.Intent))
            {
                errors.Add($"{beat.BeatId}: emotion and intent are required");
            }

            if (string.IsNullOrWhiteSpace(beat.PoseId))
            {
                errors.Add($"{beat.BeatId}: pose_id is required");
            }
            else if (allowedPoseIds is { Count: > 0 } && !allowedPoseIds.Contains(beat.PoseId!))
            {
                errors.Add($"{beat.BeatId}: pose_id '{beat.PoseId}' is not registered");
            }

            if (beat.PauseAfterMs is < 0 or > 10_000)
            {
                errors.Add($"{beat.BeatId}: pause_after_ms must be 0-10000");
            }
        }

        return errors;
    }
}

/// <summary>Terminal outcome of one played beat.</summary>
public enum AuthoredBeatOutcome
{
    Completed,
    Cancelled,
    Failed,
}

/// <summary>Why a sequence run stopped.</summary>
public enum AuthoredSequenceOutcome
{
    Completed,
    Skipped,
    Interrupted,
    Cancelled,
    Failed,
}

/// <summary>
/// Deterministic runner for an authored sequence. It does not speak or touch the
/// scene: the caller supplies one beat player and one pauser, so the same runner
/// is used by the coordinator in game and by the offline tests. Pauses live in
/// the runner, not in a concatenated audio file.
/// </summary>
public sealed class AuthoredSequenceSession
{
    private readonly AuthoredSequence _sequence;
    private readonly Func<AuthoredBeat, CancellationToken, Task<AuthoredBeatOutcome>> _playBeat;
    private readonly Func<int, CancellationToken, Task> _pause;
    private CancellationTokenSource? _beatCancellation;
    private bool _skipRequested;
    private bool _cancelRequested;
    private int _nextIndex;
    private AuthoredSequenceOutcome? _outcome;

    public AuthoredSequenceSession(
        AuthoredSequence sequence,
        Func<AuthoredBeat, CancellationToken, Task<AuthoredBeatOutcome>> playBeat,
        Func<int, CancellationToken, Task>? pause = null)
    {
        _sequence = sequence ?? throw new ArgumentNullException(nameof(sequence));
        _playBeat = playBeat ?? throw new ArgumentNullException(nameof(playBeat));
        _pause = pause ?? ((milliseconds, token) => DelayAsync(milliseconds, token));
    }

    public int TotalBeats => _sequence.Beats.Count;
    public int CompletedBeats => _nextIndex;

    /// <summary>An interrupted run can continue from the cut-off beat.</summary>
    public bool IsResumable =>
        _outcome == AuthoredSequenceOutcome.Interrupted &&
        _nextIndex < _sequence.Beats.Count &&
        !_skipRequested &&
        !_cancelRequested;

    /// <summary>Player skip: stop after the current callback unwinds.</summary>
    public void Skip()
    {
        if (_outcome is AuthoredSequenceOutcome.Completed or
            AuthoredSequenceOutcome.Failed or
            AuthoredSequenceOutcome.Cancelled)
        {
            return;
        }

        _skipRequested = true;
        _beatCancellation?.Cancel();
    }

    /// <summary>Session invalidation: the run must not resume.</summary>
    public void Cancel()
    {
        _cancelRequested = true;
        _beatCancellation?.Cancel();
    }

    public async Task<AuthoredSequenceOutcome> RunAsync(
        CancellationToken cancellationToken = default)
    {
        if (_outcome is { } terminal && terminal != AuthoredSequenceOutcome.Interrupted)
        {
            return terminal;
        }

        _outcome = null;
        try
        {
            while (_nextIndex < _sequence.Beats.Count)
            {
                if (RequestedOutcome(cancellationToken) is { } requested)
                {
                    return Finish(requested);
                }

                var beat = _sequence.Beats[_nextIndex];
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);
                _beatCancellation = linked;
                AuthoredBeatOutcome beatOutcome;
                try
                {
                    beatOutcome = await _playBeat(beat, linked.Token);
                }
                catch (OperationCanceledException)
                {
                    beatOutcome = AuthoredBeatOutcome.Cancelled;
                }
                catch (Exception)
                {
                    beatOutcome = AuthoredBeatOutcome.Failed;
                }
                finally
                {
                    _beatCancellation = null;
                }

                if (RequestedOutcome(cancellationToken) is { } stopped)
                {
                    return Finish(stopped);
                }

                if (beatOutcome == AuthoredBeatOutcome.Failed)
                {
                    return Finish(AuthoredSequenceOutcome.Failed);
                }

                if (beatOutcome == AuthoredBeatOutcome.Cancelled)
                {
                    return Finish(AuthoredSequenceOutcome.Interrupted);
                }

                _nextIndex++;
                if (beat.PauseAfterMs <= 0)
                {
                    continue;
                }

                try
                {
                    await _pause(beat.PauseAfterMs, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return Finish(
                        _skipRequested
                            ? AuthoredSequenceOutcome.Skipped
                            : AuthoredSequenceOutcome.Cancelled);
                }
            }

            return Finish(AuthoredSequenceOutcome.Completed);
        }
        catch (Exception)
        {
            return Finish(AuthoredSequenceOutcome.Failed);
        }
    }

    private AuthoredSequenceOutcome? RequestedOutcome(CancellationToken cancellationToken)
    {
        if (_skipRequested)
        {
            return AuthoredSequenceOutcome.Skipped;
        }

        return _cancelRequested || cancellationToken.IsCancellationRequested
            ? AuthoredSequenceOutcome.Cancelled
            : null;
    }

    private AuthoredSequenceOutcome Finish(AuthoredSequenceOutcome outcome)
    {
        _outcome = outcome;
        return outcome;
    }

    private static Task DelayAsync(int milliseconds, CancellationToken cancellationToken) =>
        Task.Delay(milliseconds, cancellationToken);
}
