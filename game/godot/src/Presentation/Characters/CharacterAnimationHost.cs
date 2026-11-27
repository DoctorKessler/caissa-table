using System;
using System.Collections.Generic;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Selects one inspector-authored <see cref="PoseGroup"/> from validated
/// presentation values, then cycles its static frames with the configured hold.
/// The host never chooses moves, reads dialogue text, invents a pose id or
/// changes game state; the dialogue/audio controller owns the speech lifecycle.
/// </summary>
/// <remarks>
/// <para>
/// Call <see cref="SetPresentation"/> only on Godot's main thread. The engine
/// should validate emotion, dialogue type and cue before calling; unknown cues
/// intentionally fall through to a generic matching group, and unknown
/// emotions/types should be mapped to safe defaults by the caller. The speech
/// phase stays out of the LLM schema and is supplied by the engine.
/// </para>
/// <para>
/// A missing renderer or missing wildcard fallback is a configuration error:
/// the host logs it, disables processing and remains inert rather than showing
/// an invisible or unpredictable character. A group change starts at frame
/// zero; repeating the resolved group does not reset its timer. Hold timing
/// starts after the renderer's fade settles, and a frame hitch does not trigger
/// catch-up bursts.
/// </para>
/// <para>
/// No randomness, clock reads or file/network reads occur during selection or
/// cycling. Textures are inspector references loaded by Godot.
/// </para>
/// </remarks>
[GlobalClass]
public partial class CharacterAnimationHost : Node2D
{
    /// <summary>
    /// Renderer responsible for the bounded pose transition. It must implement
    /// <see cref="IPoseRenderer"/> and live in the same scene tree; this accepts
    /// both the 2D sprite renderer and the 3D Sprite3D renderer. In a 3D scene it
    /// should be a sibling under the character root, not a child of this Node2D,
    /// because a CanvasItem breaks Node3D transform inheritance.
    /// </summary>
    [Export] public Node Renderer { get; set; } = null!;

    /// <summary>Inspector-authored groups; ties resolve in array order.</summary>
    [Export] public Godot.Collections.Array<PoseGroup> PoseGroups { get; set; } = new();

    /// <summary>Cross-fade duration in seconds; zero switches immediately.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public double FadeSeconds { get; set; } = 0.22;

    private readonly List<PoseSet> _sets = new();
    private IPoseRenderer? _renderer;
    private int _active = -1;
    private int _frame;
    private double _elapsed;
    private bool _initialized;

    /// <summary>Selected group id, or an empty string before initialization.</summary>
    public string ActiveGroupId => _active < 0 ? "" : _sets[_active].Group.Id.Trim();

    /// <summary>Current frame index in the selected group.</summary>
    public int ActiveFrame => _active < 0 ? -1 : _frame;

    /// <summary>True after a valid renderer and fallback group were accepted.</summary>
    public bool IsInitialized => _initialized;

    public override void _Ready()
    {
        _active = -1;
        _frame = 0;
        _elapsed = 0;
        _initialized = false;
        _sets.Clear();
        _renderer = null;
        if (Renderer is null ||
            ReferenceEquals(Renderer, this) ||
            !GodotObject.IsInstanceValid(Renderer) ||
            Renderer.GetTree() != GetTree())
        {
            GD.PushError(
                "CharacterAnimationHost requires a renderer node in the same scene tree.");
            SetProcess(false);
            return;
        }

        if (Renderer is not IPoseRenderer renderer)
        {
            GD.PushError(
                "CharacterAnimationHost renderer must implement IPoseRenderer.");
            SetProcess(false);
            return;
        }

        _renderer = renderer;

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in PoseGroups ?? new Godot.Collections.Array<PoseGroup>())
        {
            if (group is null)
            {
                GD.PushWarning("Skipping null pose group.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(group.Id))
            {
                GD.PushWarning("Skipping pose group with an empty id.");
                continue;
            }

            var frames = new List<Texture2D>();
            foreach (var frame in group.Frames ?? new Godot.Collections.Array<Texture2D>())
            {
                if (frame is not null)
                {
                    frames.Add(frame);
                }
            }

            if (frames.Count == 0 || !ids.Add(group.Id.Trim()))
            {
                GD.PushWarning($"Skipping empty or duplicate pose group: {group.Id}");
                continue;
            }

            _sets.Add(new PoseSet(group, frames));
        }

        if (!_sets.Exists(set => IsWildcard(set.Group.Emotion) &&
            IsWildcard(set.Group.DialogueType) &&
            IsWildcard(set.Group.Phase) &&
            Norm(set.Group.Cue).Length == 0))
        {
            GD.PushError(
                "CharacterAnimationHost requires a nonempty wildcard fallback " +
                "(all selectors '*', cue empty).");
            SetProcess(false);
            return;
        }

        _initialized = true;
        SetPresentation("neutral", "none", "idle");
    }

    /// <summary>
    /// Select and present the best matching group. This is main-thread only and
    /// is safe to call before <c>_Ready</c>: an uninitialized host is a no-op.
    /// </summary>
    /// <param name="emotion">Validated semantic emotion.</param>
    /// <param name="dialogueType">Validated dialogue type.</param>
    /// <param name="phase">Engine-owned speech phase.</param>
    /// <param name="cue">Optional semantic cue; empty means generic.</param>
    public void SetPresentation(
        string emotion,
        string dialogueType,
        string phase,
        string cue = "")
    {
        if (!_initialized ||
            _renderer is null ||
            Renderer is null ||
            !GodotObject.IsInstanceValid(Renderer))
        {
            return;
        }

        var next = Resolve(emotion, dialogueType, phase, cue);
        if (next < 0 || next == _active)
        {
            return;
        }

        _active = next;
        _frame = 0;
        _elapsed = 0;
        _renderer.Present(_sets[_active].Frames[0], FadeSeconds);
    }

    /// <summary>Return to the neutral idle group.</summary>
    public void SetIdle() => SetPresentation("neutral", "none", "idle");

    /// <summary>
    /// Replace the renderer at runtime, for example to compare the two-layer
    /// sprite fade with the single-plane mask prototype. The new renderer must
    /// be in the same scene tree and implement <see cref="IPoseRenderer"/>.
    /// Selection state is reset so the caller can re-present the current texture
    /// without a fade from a stale layer.
    /// </summary>
    public bool TryRebindRenderer(Node renderer)
    {
        if (!_initialized || renderer is null)
        {
            return false;
        }

        if (renderer is not IPoseRenderer next)
        {
            GD.PushError(
                "CharacterAnimationHost replacement renderer must implement IPoseRenderer.");
            return false;
        }

        if (ReferenceEquals(renderer, this) ||
            !GodotObject.IsInstanceValid(renderer) ||
            renderer.GetTree() != GetTree())
        {
            GD.PushError(
                "CharacterAnimationHost replacement renderer must be in the same scene tree.");
            return false;
        }

        _renderer = next;
        Renderer = renderer;
        _active = -1;
        _frame = 0;
        _elapsed = 0;
        return true;
    }

    public override void _Process(double delta)
    {
        if (!_initialized ||
            _active < 0 ||
            _renderer is null ||
            Renderer is null ||
            !GodotObject.IsInstanceValid(Renderer) ||
            _renderer.IsBusy)
        {
            return;
        }

        var set = _sets[_active];
        if (set.Frames.Count < 2 ||
            !double.IsFinite(set.Group.HoldSeconds) ||
            set.Group.HoldSeconds <= 0)
        {
            return;
        }

        if (!set.Group.Loop && _frame == set.Frames.Count - 1)
        {
            return;
        }

        _elapsed += delta;
        if (_elapsed < set.Group.HoldSeconds)
        {
            return;
        }

        // Reset rather than subtracting elapsed time so one long frame cannot
        // produce a burst of catch-up pose changes.
        _elapsed = 0;
        _frame = (_frame + 1) % set.Frames.Count;
        _renderer.Present(set.Frames[_frame], FadeSeconds);
    }

    private int Resolve(string emotion, string dialogue, string phase, string cue)
    {
        emotion = Norm(emotion);
        dialogue = Norm(dialogue);
        phase = Norm(phase);
        cue = Norm(cue);

        var best = -1;
        var bestScore = -1;
        for (var i = 0; i < _sets.Count; i++)
        {
            var group = _sets[i].Group;
            if (!Match(group.Emotion, emotion) ||
                !Match(group.DialogueType, dialogue) ||
                !Match(group.Phase, phase))
            {
                continue;
            }

            var groupCue = Norm(group.Cue);
            if (groupCue.Length > 0 && groupCue != cue)
            {
                continue;
            }

            // Cue > phase > emotion > dialogue type. Every non-wildcard
            // selector must match; ties use inspector order.
            var score = (groupCue.Length > 0 ? 8 : 0) +
                (!IsWildcard(group.Phase) ? 4 : 0) +
                (!IsWildcard(group.Emotion) ? 2 : 0) +
                (!IsWildcard(group.DialogueType) ? 1 : 0);
            if (score > bestScore)
            {
                best = i;
                bestScore = score;
            }
        }

        return best;
    }

    private static string Norm(string? value) => (value ?? "").Trim().ToLowerInvariant();

    private static bool IsWildcard(string? value) => Norm(value) == "*";

    private static bool Match(string? selector, string value) =>
        IsWildcard(selector) || Norm(selector) == value;

    private sealed record PoseSet(PoseGroup Group, List<Texture2D> Frames);
}
