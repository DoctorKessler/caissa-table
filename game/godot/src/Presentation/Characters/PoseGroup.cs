using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// One inspector-authored set of compatible, transparent pose frames for a
/// character. A group is selected by its semantic selectors; the individual
/// textures are presentation data and never enter a dialogue or LLM schema.
/// </summary>
/// <remarks>
/// <para>
/// Selectors are case-insensitive. <c>*</c> matches any value. An empty cue is
/// a generic group; a non-empty cue must match the requested cue exactly. At
/// least one group must match every selector and be the non-empty wildcard
/// fallback, otherwise <see cref="CharacterAnimationHost"/> refuses to start.
/// </para>
/// <para>
/// Frames must share canvas size, scale, camera, lighting and pivot. Use an
/// ordered sequence of compatible poses, not tightly cropped images; adjacent
/// frames should not make large posture jumps.
/// </para>
/// </remarks>
[GlobalClass]
public partial class PoseGroup : Resource
{
    /// <summary>Stable, case-insensitive identifier shown in diagnostics.</summary>
    [Export] public string Id { get; set; } = "";

    /// <summary>Semantic emotion selector, or <c>*</c> for any emotion.</summary>
    [Export] public string Emotion { get; set; } = "*";

    /// <summary>Semantic dialogue-type selector, or <c>*</c> for any type.</summary>
    [Export] public string DialogueType { get; set; } = "*";

    /// <summary>Speech phase selector, or <c>*</c> for any phase.</summary>
    [Export] public string Phase { get; set; } = "*";

    /// <summary>Optional semantic cue selector; empty means generic.</summary>
    [Export] public string Cue { get; set; } = "";

    /// <summary>Ordered texture frames. Null entries are ignored.</summary>
    [Export] public Godot.Collections.Array<Texture2D> Frames { get; set; } = new();

    /// <summary>Seconds each frame stays visible; zero disables cycling.</summary>
    [Export(PropertyHint.Range, "0,30,0.1,or_greater")]
    public double HoldSeconds { get; set; } = 2.5;

    /// <summary>Whether the frame sequence loops; otherwise it holds the last frame.</summary>
    [Export] public bool Loop { get; set; } = true;
}
