using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Displays a selected static pose with a short cross-fade. Two runtime
/// <see cref="Sprite2D"/> children are created by this node; do not add manual
/// pose sprites. The front sprite is the visible pose and the back sprite is
/// used only during a transition.
/// </summary>
/// <remarks>
/// A fade keeps at most one latest request queued. If a request arrives while
/// a fade is running, the current fade finishes and then the latest texture is
/// presented; intermediate requests are discarded. This bounds backlog and
/// prevents a rapid sequence of dialogue beats from replaying stale poses.
/// </remarks>
[GlobalClass]
public partial class StaticPoseRenderer : PoseRenderer
{
    private Sprite2D _front = null!;
    private Sprite2D _back = null!;
    private Texture2D? _queued;
    private double _queuedFade;
    private Tween? _tween;
    private bool _busy;

    /// <inheritdoc />
    public override bool IsBusy => _busy;

    /// <summary>The texture on the visible sprite, or null before _Ready.</summary>
    public Texture2D? CurrentTexture => _front is null ? null : _front.Texture;

    /// <summary>Number of sprite children currently visible; one when settled.</summary>
    public int VisibleSpriteCount =>
        (_front is not null && _front.Visible ? 1 : 0) +
        (_back is not null && _back.Visible ? 1 : 0);

    public override void _Ready()
    {
        _front = new Sprite2D { Name = "PoseA", Centered = true };
        _back = new Sprite2D { Name = "PoseB", Centered = true, Visible = false };
        AddChild(_front);
        AddChild(_back);
    }

    /// <inheritdoc />
    public override void Present(Texture2D texture, double fadeSeconds)
    {
        if (_front is null || _back is null)
        {
            GD.PushError("StaticPoseRenderer.Present requires _Ready to run first.");
            return;
        }

        if (_busy)
        {
            _queued = texture;
            _queuedFade = fadeSeconds;
            return;
        }

        if (_front.Texture == texture)
        {
            return;
        }

        if (_front.Texture is null || !double.IsFinite(fadeSeconds) || fadeSeconds <= 0)
        {
            _front.Texture = texture;
            _front.Modulate = Colors.White;
            _front.Show();
            return;
        }

        _busy = true;
        _back.Texture = texture;
        _back.Modulate = new Color(1, 1, 1, 0);
        _back.Show();
        // The incoming pose must draw over the outgoing pose regardless of
        // which child index the previous fade left behind.
        MoveChild(_back, GetChildCount() - 1);
        _tween = CreateTween().SetParallel(true)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        _tween.TweenProperty(_front, "modulate:a", 0.0f, fadeSeconds);
        _tween.TweenProperty(_back, "modulate:a", 1.0f, fadeSeconds);
        _tween.Finished += FinishFade;
    }

    private void FinishFade()
    {
        _front.Hide();
        _front.Texture = null;
        (_front, _back) = (_back, _front);
        _front.Modulate = Colors.White;
        _busy = false;
        _tween = null;

        var next = _queued;
        var fade = _queuedFade;
        _queued = null;
        if (next is not null)
        {
            Present(next, fade);
        }
    }

    public override void _ExitTree()
    {
        _tween?.Kill();
        _tween = null;
        _queued = null;
        _busy = false;
    }
}
