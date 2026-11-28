using System;
using System.Collections.Generic;
using Caissa.Core.Chess;
using CaissaGame.Presentation.Characters;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>
/// The playable 3D stage. It reuses the existing blockout room and its
/// environment-owned <c>ZeroAnchor</c>, displays the blockout's own
/// <see cref="SubViewport"/> through a <see cref="TextureRect"/>, and mirrors the
/// authoritative <see cref="GameSession"/> board into the 3D blockout pieces.
/// </summary>
/// <remarks>
/// The blockout already owns a dedicated 3D world, camera and viewport. Wrapping
/// it in a second <see cref="SubViewportContainer"/> would either create a second
/// world or display an empty outer viewport, so this control consumes the
/// existing viewport texture directly. It has no chess rules or independent game
/// state; square input is translated to the existing host handler and
/// <see cref="SyncBoard"/> only copies referee occupancy into model meshes.
/// </remarks>
public partial class GameStageView : Control
{
    private Blockout? _stage;
    private TextureRect _view = null!;
    private Label _message = null!;
    private Label _previewHint = null!;
    private Label _navigationHint = null!;
    private bool _syncedOnce;
    private GameSession? _previewSession;
    private int? _hoverSquare;

    /// <summary>Emits a picked square index; the game host remains the input/rules authority.</summary>
    public event Action<int>? SquarePressed;

    /// <summary>Signals that the player wants to return to the board.</summary>
    public event Action? BoardRequested;

    /// <summary>Signals that the player selected Zero to start a conversation.</summary>
    public event Action? ConversationRequested;

    /// <summary>The blockout stage, or null when the scene failed to load.</summary>
    public Blockout? Stage => _stage;

    /// <summary>Switch between the isometric board and seated trainer cameras.</summary>
    public void SetCameraPov(StagePov pov) => _stage?.SetPov(pov);

    /// <summary>Drive the visual-only processing accent without changing gameplay.</summary>
    public void SetProcessingVisual(bool processing) => _stage?.SetProcessingVisual(processing);

    /// <summary>Display the selection and legal targets supplied by the referee host.</summary>
    public void ShowSelection(int? selected, IReadOnlyCollection<int> targets) =>
        _stage?.ShowSelection(selected, targets);

    /// <summary>The production Zero projection mounted under the stage anchor.</summary>
    public ZeroProjection? Projection => _stage?.Projection;

    /// <summary>Empty when the stage loaded; otherwise a diagnostic.</summary>
    public string Error { get; private set; } = string.Empty;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Resized += OnResized;
        _view = new TextureRect
        {
            Name = "StageTexture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_view);

        _message = new Label
        {
            Name = "StageMessage",
            Text = "Loading stage…",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _message.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _message.AddThemeFontSizeOverride("font_size", 12);
        _message.AddThemeColorOverride("font_color", new Color("#9a8c7a"));
        AddChild(_message);

        _previewHint = new Label
        {
            Name = "MovePreviewHint",
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            AnchorLeft = 0.15f, AnchorRight = 0.85f,
            AnchorTop = 1f, AnchorBottom = 1f,
            OffsetTop = -36, OffsetBottom = -8,
            Visible = false,
        };
        _previewHint.AddThemeColorOverride("font_color", new Color("#e2edf5"));
        _previewHint.AddThemeColorOverride("font_outline_color", new Color("#101010"));
        _previewHint.AddThemeConstantOverride("outline_size", 4);
        _previewHint.AddThemeFontSizeOverride("font_size", 12);
        AddChild(_previewHint);

        _navigationHint = new Label { Name = "StageNavigationHint", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _navigationHint.AddThemeColorOverride("font_color", new Color("#e2edf5"));
        _navigationHint.AddThemeColorOverride("font_outline_color", new Color("#101010"));
        _navigationHint.AddThemeConstantOverride("outline_size", 5);
        _navigationHint.AddThemeFontSizeOverride("font_size", 15);
        AddChild(_navigationHint);

        BuildStage();
        Callable.From(SyncStageViewportSize).CallDeferred();
    }

    /// <summary>
    /// Copy the referee's occupancy into the 3D blockout. The call performs no
    /// legality checks and never changes the session.
    /// </summary>
    public void SyncBoard(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _previewSession = session;
        _hoverSquare = null;
        if (_stage is null || Error.Length > 0 || _stage.BoardAssetError.Length > 0)
        {
            return;
        }

        var pieces = new List<Blockout.StageBoardPiece>();
        for (var square = 0; square < 64; square++)
        {
            var piece = session.PieceAt(square);
            if (piece is not null)
            {
                pieces.Add(new Blockout.StageBoardPiece(
                    square,
                    char.ToUpperInvariant(piece.Value.Symbol),
                    piece.Value.IsWhite));
            }
        }

        _stage.SyncBoard(pieces);
        if (!_syncedOnce)
        {
            _syncedOnce = true;
            GD.Print($"playable-stage: mirrored {pieces.Count} pieces from the referee");
        }
    }

    public override void _Process(double delta)
    {
        if (_stage is null || _previewSession is null) return;
        var overControl = GetViewport().GuiGetHoveredControl();
        var local = GetGlobalTransformWithCanvas().AffineInverse() * GetViewport().GetMousePosition();
        int? picked = null;
        var hint = string.Empty;
        if (overControl is null && TryMapControlPointToViewport(local, out var position))
        {
            if (_stage.CurrentPov == StagePov.SeatedTrainer)
            {
                if (_stage.TryPickSquare(position, out _)) hint = "CLICK TO RETURN TO THE BOARD";
            }
            else if (_stage.TryPickPiece(position, out var square)) picked = square;
            else if (!_stage.TryPickSquare(position, out _) && _stage.TryPickZero(position)) hint = "CLICK TO TALK TO ZERO";
        }
        _navigationHint.Visible = hint.Length > 0;
        if (_navigationHint.Visible)
        {
            _navigationHint.Text = hint;
            _navigationHint.Position = new Vector2(Mathf.Clamp(local.X + 16, 0, Math.Max(0, Size.X - 230)),
                Mathf.Clamp(local.Y + 18, 0, Math.Max(0, Size.Y - 30)));
        }
        if (picked == _hoverSquare) return;
        _hoverSquare = picked;
        _previewHint.Visible = picked is not null;
        IReadOnlyCollection<int> targets = Array.Empty<int>();
        if (picked is int pieceSquare)
        {
            var piece = _previewSession.PieceAt(pieceSquare);
            _previewHint.Text = piece?.IsWhite == _previewSession.WhiteToMove
                ? "Legal moves in the current position"
                : "Preview assumes the position stays unchanged; en passant expires";
            try { targets = _previewSession.PreviewTargetsFrom(pieceSquare); }
            catch (Exception error) { GD.PushWarning($"move preview unavailable: {error.Message}"); }
        }
        _stage.SetHoveredPiece(picked, targets);
    }

    private void BuildStage()
    {
        var packed = GD.Load<PackedScene>("res://scenes/Blockout.tscn");
        if (packed?.Instantiate() is not Blockout stage)
        {
            Fail("Could not load res://scenes/Blockout.tscn");
            return;
        }

        stage.Name = "PlayableBlockout";
        stage.CaptureOnReady = false;
        stage.DisplayStage = false;
        stage.MountZero = true;
        stage.MirrorBoard = true;
        stage.InitialPov = StagePov.SeatedBoard;
        AddChild(stage);
        _stage = stage;

        if (stage.BoardAssetError.Length > 0)
        {
            Fail(stage.BoardAssetError);
            return;
        }

        if (stage.ShotViewport is null)
        {
            Fail("Blockout did not create its SubViewport.");
            return;
        }

        _view.Texture = stage.ShotViewport.GetTexture();
        if (stage.Projection is { } projection && projection.Error.Length > 0)
        {
            Fail($"ZeroProjection failed: {projection.Error}");
            return;
        }

        _message.Visible = false;
        SyncStageViewportSize();
        GD.Print(
            $"playable-stage: viewport={stage.ShotViewport.Size} " +
            $"pov={stage.CurrentPov} " +
            $"zero={stage.Projection?.GetPath() ?? "missing"} " +
            $"anchor={stage.ZeroAnchor.Position}");
    }

    /// <summary>
    /// Convert a point local to the stage texture control into its SubViewport
    /// pixel, respecting KeepAspectCentered letterboxing. Returns false for bars
    /// or a control that has not received a non-zero layout size.
    /// </summary>
    public bool TryMapControlPointToViewport(Vector2 controlPosition, out Vector2 viewportPosition)
    {
        viewportPosition = Vector2.Zero;
        if (_stage?.ShotViewport is not { } viewport || _view.Size.X <= 0f || _view.Size.Y <= 0f)
        {
            return false;
        }

        var textureSize = new Vector2(viewport.Size.X, viewport.Size.Y);
        var scale = Mathf.Min(_view.Size.X / textureSize.X, _view.Size.Y / textureSize.Y);
        if (scale <= 0f)
        {
            return false;
        }

        var renderedSize = textureSize * scale;
        var offset = (_view.Size - renderedSize) / 2f;
        if (!new Rect2(offset, renderedSize).HasPoint(controlPosition))
        {
            return false;
        }

        viewportPosition = (controlPosition - offset) / scale;
        return true;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton mouse ||
            mouse.ButtonIndex != MouseButton.Left ||
            !mouse.Pressed)
        {
            return;
        }

        if (_stage is null)
        {
            return;
        }

        var localPosition = GetGlobalTransformWithCanvas().AffineInverse() * mouse.Position;
        if (!TryMapControlPointToViewport(localPosition, out var viewportPosition))
        {
            return;
        }

        if (_stage.CurrentPov == StagePov.SeatedTrainer)
        {
            // Switching views never also moves a piece.
            if (!_stage.TryPickSquare(viewportPosition, out _)) return;
            BoardRequested?.Invoke();
            _stage.SetPov(StagePov.SeatedBoard);
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_stage.TryPickSquare(viewportPosition, out var square))
        {
            GetViewport().SetInputAsHandled();
            BoardRequested?.Invoke();
            SquarePressed?.Invoke(square);
        }
        else if (_stage.TryPickZero(viewportPosition))
        {
            GetViewport().SetInputAsHandled();
            ConversationRequested?.Invoke();
            _stage.SetPov(StagePov.SeatedTrainer);
        }
    }

    private void OnResized() => SyncStageViewportSize();

    private void SyncStageViewportSize()
    {
        if (_stage is null)
        {
            return;
        }

        _stage.ResizeShotViewport(Size);
    }

    private void Fail(string error)
    {
        Error = error;
        GD.PushError($"playable-stage: {error}");
        _message.Text = $"3D stage unavailable\n{error}";
        _message.Visible = true;
    }
}
