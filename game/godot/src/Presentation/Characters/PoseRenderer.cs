using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Receives resolved pose textures from <see cref="CharacterAnimationHost"/>.
/// The host depends on this contract rather than a concrete sprite or tween
/// implementation, so a later animation descriptor can replace the renderer
/// without changing selection or dialogue code.
/// </summary>
/// <remarks>
/// Calls arrive on Godot's main thread. Implementations must not read game
/// state, timeline data or dialogue text; they only present the supplied
/// texture and report whether a short transition is still in flight.
/// </remarks>
public interface IPoseRenderer
{
    /// <summary>
    /// True while a fade or other bounded transition is running. The host
    /// pauses frame cycling until the renderer settles.
    /// </summary>
    bool IsBusy { get; }

    /// <summary>
    /// Present one texture. A non-positive fade must switch immediately.
    /// Implementations should keep at most one latest request queued while busy.
    /// </summary>
    /// <param name="texture">Frame texture chosen by the host.</param>
    /// <param name="fadeSeconds">Fade duration in seconds; zero means immediate.</param>
    void Present(Texture2D texture, double fadeSeconds);
}

/// <summary>
/// Base contract for a 2D sprite renderer. The host accepts this node through
/// <see cref="CharacterAnimationHost.Renderer"/>, so a 3D implementation can
/// share the same selection logic through <see cref="IPoseRenderer"/>.
/// </summary>
public abstract partial class PoseRenderer : Node, IPoseRenderer
{
    /// <inheritdoc />
    public abstract bool IsBusy { get; }

    /// <inheritdoc />
    public abstract void Present(Texture2D texture, double fadeSeconds);
}
