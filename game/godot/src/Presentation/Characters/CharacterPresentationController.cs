using System;
using System.Collections.Generic;
using System.Linq;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Translates application and dialogue events into <see cref="CharacterAnimationHost"/>
/// requests. It is the only production component that knows about selection
/// weights, hold windows, no-repeat policy and the semantic pose registry.
/// </summary>
/// <remarks>
/// <para>
/// The controller never reads dialogue text and never exposes textures, node
/// paths, timers or renderer properties to a model. Callers pass validated
/// semantic cues (<see cref="PresentationCue"/>) or a registered pose id.
/// Unknown ids and tags cannot reach the renderer: they relax to a registered
/// pose and record the fallback in <see cref="LastResolution"/>.
/// </para>
/// <para>
/// Audio playback is authoritative for <see cref="PresentationState.Speaking"/>:
/// bind the production <see cref="AudioStreamPlayer"/> with <see cref="BindVoice"/>
/// and a finished stream moves the character to Settling. A text-only or
/// simulated event must call <see cref="EndSpeaking"/> itself.
/// </para>
/// <para>
/// Selection is deterministic for a fixed seed and call sequence. The host is
/// still responsible for presenting, fading and bounding queued requests; this
/// controller only chooses which registered pose is requested.
/// </para>
/// </remarks>
[GlobalClass]
public partial class CharacterPresentationController : Node, IPresentationLifecycle, IInteractionPresentation
{
    private const string ThinkingPoseId = "thinking";

    /// <summary>Cross-fade duration forwarded to the animation host.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public double TransitionSeconds { get; set; } = 0.22;

    /// <summary>Quiet hold after speech ends before returning to idle.</summary>
    [Export(PropertyHint.Range, "0,5,0.01")]
    public double SettleSeconds { get; set; } = 0.35;

    /// <summary>
    /// Deterministic selection seed. Zero means "use the registry's seed"; a
    /// non-zero value lets a test or scene reproduce a different sequence.
    /// </summary>
    [Export] public int SelectionSeed { get; set; }

    /// <summary>When true, the bound audio player's finished signal settles speech.</summary>
    [Export] public bool AudioAuthoritative { get; set; } = true;

    private readonly RandomNumberGenerator _random = new();
    private CharacterAnimationHost? _host;
    private CharacterPoseRegistry? _registry;
    private AudioStreamPlayer? _voice;
    private Func<bool>? _isCurrentAudioOwner;
    private PresentationCue _cue = PresentationCue.Empty;
    private string _activePoseId = string.Empty;
    private string _lastPoseId = string.Empty;
    private string _lastRequest = string.Empty;
    private string _lastResolution = string.Empty;
    private double _holdRemaining;
    private double _settleRemaining;
    private double _stateElapsed;
    private bool _paused;
    private bool _inspecting;
    private bool _initialized;

    /// <summary>Current lifecycle state; starts at Idle.</summary>
    public PresentationState State { get; private set; } = PresentationState.Idle;

    /// <summary>The registered pose currently requested, or an empty string.</summary>
    public string ActivePoseId => _activePoseId;

    /// <summary>The pose requested before the current one, for diagnostics.</summary>
    public string LastPoseId => _lastPoseId;

    /// <summary>The last semantic cue applied.</summary>
    public PresentationCue Cue => _cue;

    /// <summary>Human-readable description of the last request.</summary>
    public string LastRequest => _lastRequest;

    /// <summary>Why the current pose was chosen, including any fallback level.</summary>
    public string LastResolution => _lastResolution;

    /// <summary>Seconds left in the current pose's hold window.</summary>
    public double HoldRemaining => _holdRemaining;

    /// <summary>Seconds spent in the current state.</summary>
    public double StateElapsed => _stateElapsed;

    /// <summary>True while automatic hold-expiry cycling is paused.</summary>
    public bool IsPaused => _paused;

    /// <summary>True while a direct pose inspection holds the current frame.</summary>
    public bool IsInspecting => _inspecting;

    /// <summary>True after a valid host and registry were accepted.</summary>
    public bool IsInitialized => _initialized;

    /// <summary>True when a production audio player is bound.</summary>
    public bool HasVoice => _voice is not null;

    /// <summary>
    /// Attach the host and registry. The host must already be initialized with
    /// the wildcard fallback and per-pose groups built by <see cref="ZeroProjection"/>.
    /// </summary>
    public bool Initialize(CharacterAnimationHost host, CharacterPoseRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(registry);

        if (!host.IsInitialized)
        {
            GD.PushError(
                "CharacterPresentationController requires an initialized animation host.");
            return false;
        }

        _host = host;
        _registry = registry;
        _random.Seed = (ulong)(SelectionSeed != 0
            ? SelectionSeed
            : registry.SelectionSeed);
        _host.FadeSeconds = ClampTransition(TransitionSeconds);
        _activePoseId = string.Empty;
        _lastPoseId = string.Empty;
        _lastResolution = string.Empty;
        _lastRequest = "initialize";
        _initialized = true;
        State = PresentationState.Idle;
        _cue = PresentationCue.Empty;
        _stateElapsed = 0;
        _holdRemaining = 0;
        _inspecting = false;
        // Start on the authored default instead of a weighted idle draw. The
        // first hold expires into normal weighted idle cycling.
        Present(registry.ResolveFallback(registry.DefaultPoseId), "initialize:default");
        return true;
    }

    /// <summary>
    /// Bind the authoritative audio source. Unbind by passing null. The
    /// controller listens only for <see cref="AudioStreamPlayer.Finished"/> and
    /// never starts, stops or reads audio data.
    /// </summary>
    public void BindVoice(AudioStreamPlayer? voice) => BindVoice(voice, null);

    /// <summary>
    /// Bind the authoritative audio source with an optional ownership gate. The
    /// gate is evaluated when the player finishes; a stale player whose
    /// interaction has been superseded or completed cannot settle the current
    /// presentation.
    /// </summary>
    public void BindVoice(AudioStreamPlayer? voice, Func<bool>? isCurrent)
    {
        if (_voice is not null && GodotObject.IsInstanceValid(_voice))
        {
            _voice.Finished -= OnVoiceFinished;
        }

        _voice = voice;
        _isCurrentAudioOwner = isCurrent;
        if (_voice is not null)
        {
            _voice.Finished += OnVoiceFinished;
        }
    }

    /// <summary>Enter Listening and resolve a pose compatible with listening.</summary>
    public void BeginListening(PresentationCue cue)
    {
        _lastRequest = $"listening:{Describe(cue.Normalized())}";
        EnterState(PresentationState.Listening, cue, "listening");
    }

    /// <summary>Enter Processing and prefer the approved thinking pose.</summary>
    public void BeginProcessing(PresentationCue cue)
    {
        _lastRequest = $"processing:{Describe(cue.Normalized())}";
        EnterState(PresentationState.Processing, cue, "processing");
    }

    /// <summary>
    /// Enter Speaking. A registered, speaking-compatible pose id is used
    /// unchanged; a missing or incompatible id falls back to semantic cue
    /// resolution. Call this when audio actually starts (or for the text-only
    /// simulator), and call <see cref="EndSpeaking"/> when the line ends.
    /// </summary>
    public void BeginSpeaking(PresentationCue cue, string? poseId = null)
    {
        if (!_initialized || _registry is null || _host is null)
        {
            return;
        }

        cue = cue.Normalized();
        _lastRequest = string.IsNullOrWhiteSpace(poseId)
            ? $"speaking:{Describe(cue)}"
            : $"speaking:{Describe(cue)}:pose={poseId.Trim()}";
        _cue = cue;
        State = PresentationState.Speaking;
        _stateElapsed = 0;
        _settleRemaining = 0;
        _inspecting = false;

        var reason = "speaking";
        if (!string.IsNullOrWhiteSpace(poseId) &&
            _registry.TryGet(poseId, out var requested))
        {
            if (requested.SpeakingCompatible)
            {
                Present(requested, $"speaking:pose:{requested.PoseId}");
                return;
            }

            reason = $"speaking:incompatible-pose:{requested.PoseId}";
        }
        else if (!string.IsNullOrWhiteSpace(poseId))
        {
            reason = $"speaking:unregistered-pose:{poseId.Trim()}";
        }

        ResolveAndPresent(_cue, reason);
    }

    /// <summary>
    /// End the current spoken line. The character holds its current pose for
    /// <see cref="SettleSeconds"/>, then returns to Idle. Safe to call when not
    /// speaking.
    /// </summary>
    public void EndSpeaking(bool interrupted = false)
    {
        if (State != PresentationState.Speaking)
        {
            return;
        }

        EnterState(
            PresentationState.Settling,
            _cue,
            interrupted ? "interrupted" : "speech-ended");
    }

    /// <summary>Stop automatic cycling without changing the current pose.</summary>
    public void PauseCycling(bool paused)
    {
        _paused = paused;
    }

    /// <summary>
    /// Notify that the spoken line's audio ended. The bound player calls this
    /// automatically through <see cref="BindVoice"/>; a text-only or simulated
    /// source can call it when its audible lifetime ends. It is ignored unless
    /// the character is Speaking.
    /// </summary>
    public void NotifyAudioFinished()
    {
        if (State != PresentationState.Speaking)
        {
            return;
        }

        EnterState(PresentationState.Settling, _cue, "audio-finished");
    }

    /// <summary>
    /// Apply a semantic cue to the current state. Repeating the current cue is a
    /// no-op, so a model cannot force pose churn by repeating itself. The cue
    /// never changes the state; audio and application events own that.
    /// </summary>
    public void RequestCue(PresentationCue cue)
    {
        if (!_initialized || _registry is null || _host is null)
        {
            return;
        }

        cue = cue.Normalized();
        if (!_inspecting && cue == _cue)
        {
            return;
        }

        _cue = cue;
        _lastRequest = $"cue:{Describe(cue)}";
        _inspecting = false;
        if (State is PresentationState.Idle or
            PresentationState.Listening or
            PresentationState.Processing or
            PresentationState.Speaking)
        {
            ResolveAndPresent(_cue, "cue");
        }
    }

    /// <summary>
    /// Present a registered pose directly for development inspection. The pose
    /// is held until the next state or cue change. Returns false when the id was
    /// unknown and the registry fallback was shown instead.
    /// </summary>
    public bool InspectPose(string poseId)
    {
        if (!_initialized || _registry is null || _host is null)
        {
            return false;
        }

        _inspecting = true;
        _lastRequest = $"inspect:{poseId}";
        if (_registry.TryGet(poseId, out var definition))
        {
            Present(definition, "inspect");
            return true;
        }

        var fallback = _registry.ResolveFallback(poseId);
        Present(fallback, $"inspect:fallback:{poseId}");
        return false;
    }

    /// <summary>
    /// Re-request the current registered pose. Used after switching renderers so
    /// the new renderer receives the established texture without a selection
    /// change.
    /// </summary>
    public void RefreshPose()
    {
        if (!_initialized || _registry is null || _host is null)
        {
            return;
        }

        var definition = _registry.TryGet(_activePoseId, out var current)
            ? current
            : _registry.ResolveFallback(null);
        Present(definition, "refresh");
    }

    /// <summary>Return to Idle and clear the cue.</summary>
    public void ResetToIdle()
    {
        _cue = PresentationCue.Empty;
        _lastRequest = "reset:idle";
        _inspecting = false;
        EnterState(PresentationState.Idle, PresentationCue.Empty, "reset");
    }

    /// <summary>Restore a valid non-speaking presentation after cancellation or failure.</summary>
    public void RestoreIdle() => ResetToIdle();

    /// <summary>Change the fade duration at runtime (dev panel and tests).</summary>
    public void SetTransitionSeconds(double seconds)
    {
        TransitionSeconds = ClampTransition(seconds);
        if (_host is not null)
        {
            _host.FadeSeconds = TransitionSeconds;
        }
    }

    public override void _Process(double delta)
    {
        if (!_initialized || _host is null || _registry is null)
        {
            return;
        }

        _stateElapsed += delta;

        if (State == PresentationState.Settling)
        {
            _settleRemaining -= delta;
            if (_settleRemaining <= 0)
            {
                EnterState(PresentationState.Idle, PresentationCue.Empty, "settled");
            }

            return;
        }

        if (_paused || _inspecting || State == PresentationState.Processing)
        {
            return;
        }

        if (!double.IsFinite(_holdRemaining) || _holdRemaining <= 0)
        {
            return;
        }

        _holdRemaining -= delta;
        if (_holdRemaining > 0)
        {
            return;
        }

        ResolveAndPresent(_cue, "hold-expired");
    }

    public override void _ExitTree()
    {
        if (_voice is not null && GodotObject.IsInstanceValid(_voice))
        {
            _voice.Finished -= OnVoiceFinished;
        }

        _voice = null;
        _isCurrentAudioOwner = null;
        _host = null;
        _registry = null;
        _initialized = false;
    }

    private void EnterState(PresentationState state, PresentationCue cue, string reason)
    {
        if (!_initialized || _host is null || _registry is null)
        {
            return;
        }

        State = state;
        _cue = cue.Normalized();
        _stateElapsed = 0;
        _inspecting = false;

        if (state == PresentationState.Settling)
        {
            _holdRemaining = 0;
            _settleRemaining = Math.Max(0, SettleSeconds);
            if (_settleRemaining <= 0)
            {
                EnterState(PresentationState.Idle, PresentationCue.Empty, "settled");
            }

            return;
        }

        _settleRemaining = 0;
        if (state == PresentationState.Processing &&
            _registry.TryGet(ThinkingPoseId, out var thinking))
        {
            // Processing is externally driven and always reads as thinking. A
            // cue carried into the state must not turn it into a reaction pose;
            // the cue is still kept for the following speaking entry.
            Present(thinking, $"{reason}:processing");
            _holdRemaining = double.PositiveInfinity;
            return;
        }

        ResolveAndPresent(_cue, reason);
    }

    private void ResolveAndPresent(PresentationCue cue, string reason)
    {
        if (_host is null || _registry is null)
        {
            return;
        }

        var candidates = _registry.Candidates(State, cue, out var match);
        if (candidates.Count == 0)
        {
            _lastResolution = $"{reason}:no-compatible-pose";
            return;
        }

        IReadOnlyList<CharacterPoseDefinition> options = candidates;
        if (_activePoseId.Length > 0 && candidates.Count > 1)
        {
            var withoutCurrent = candidates
                .Where(pose => !string.Equals(
                    pose.PoseId, _activePoseId, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (withoutCurrent.Count > 0)
            {
                options = withoutCurrent;
            }
        }

        var selected = WeightedPick(options);
        Present(selected, $"{reason}:{match}");
    }

    private CharacterPoseDefinition WeightedPick(
        IReadOnlyList<CharacterPoseDefinition> candidates)
    {
        var total = candidates.Sum(pose => (double)Math.Max(0.0001f, pose.Weight));
        var roll = _random.Randf() * total;
        foreach (var candidate in candidates)
        {
            roll -= Math.Max(0.0001f, candidate.Weight);
            if (roll <= 0)
            {
                return candidate;
            }
        }

        return candidates[^1];
    }

    private void Present(CharacterPoseDefinition definition, string resolution)
    {
        if (_host is null || _registry is null)
        {
            return;
        }

        var target = definition;
        _host.FadeSeconds = ClampTransition(TransitionSeconds);
        _host.SetPresentation(string.Empty, string.Empty, string.Empty, target.PoseId);
        if (!string.Equals(
                _host.ActiveGroupId, target.PoseId, StringComparison.OrdinalIgnoreCase))
        {
            // The host requires a wildcard fallback; if a group was removed or
            // rejected, show the authored fallback rather than an invisible
            // character.
            target = _registry.ResolveFallback(target.PoseId);
            _host.SetPresentation(string.Empty, string.Empty, string.Empty, target.PoseId);
            resolution += $":host-fallback:{target.PoseId}";
        }

        _lastPoseId = _activePoseId;
        _activePoseId = target.PoseId;
        _holdRemaining = RollHold(target);
        _lastResolution = resolution;
    }

    private double RollHold(CharacterPoseDefinition definition)
    {
        var min = definition.HoldMinSeconds;
        var max = Math.Max(min, definition.HoldMaxSeconds);
        return min + _random.Randf() * (max - min);
    }

    private void OnVoiceFinished()
    {
        if (!AudioAuthoritative)
        {
            return;
        }

        if (_isCurrentAudioOwner is not null && !_isCurrentAudioOwner())
        {
            // A finished signal from a superseded or completed interaction is
            // not allowed to settle the current line.
            return;
        }

        NotifyAudioFinished();
    }

    private static double ClampTransition(double seconds) =>
        double.IsFinite(seconds) ? Math.Clamp(seconds, 0.0, 1.0) : 0.22;

    private static string Describe(PresentationCue cue)
    {
        var emotion = cue.Emotion.Length == 0 ? "any" : cue.Emotion;
        var intent = cue.Intent.Length == 0 ? "any" : cue.Intent;
        return $"{emotion}/{intent}";
    }
}
