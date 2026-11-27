namespace CaissaGame.Presentation.Characters;

/// <summary>
/// The presentation lifecycle for a speaking character. Audio playback is the
/// authority for <see cref="Speaking"/>; the other states are owned by the
/// application that consumes dialogue events.
/// </summary>
public enum PresentationState
{
    Idle,
    Listening,
    Processing,
    Speaking,
    Settling,
}

/// <summary>
/// A model-authored semantic presentation request. Only registered emotion and
/// intent tags resolve to a pose; this type never carries a texture, node path,
/// timer or renderer property.
/// </summary>
/// <param name="Emotion">Semantic emotion such as <c>annoyed</c> or <c>calm</c>.</param>
/// <param name="Intent">Conversational intent such as <c>explain</c> or <c>listen</c>.</param>
public sealed record PresentationCue(string Emotion = "", string Intent = "")
{
    public static PresentationCue Empty { get; } = new();

    /// <summary>Trim and lower-case both selectors for registry matching.</summary>
    public PresentationCue Normalized() =>
        new(Normalize(Emotion), Normalize(Intent));

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant();
}

/// <summary>
/// The application-owned dialogue/audio lifecycle seam for presentation.
/// Implementations translate events into semantic cues; they must not touch
/// scene nodes, texture paths, timers or renderer properties directly.
/// </summary>
public interface IPresentationLifecycle
{
    void BeginListening(PresentationCue cue);

    void BeginProcessing(PresentationCue cue);

    void BeginSpeaking(PresentationCue cue, string? poseId = null);

    void EndSpeaking(bool interrupted = false);

    void RequestCue(PresentationCue cue);
}
