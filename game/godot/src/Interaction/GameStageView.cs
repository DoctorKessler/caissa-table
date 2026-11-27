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
/// existing viewport texture directly. It has no chess rules, no input handling
/// and no independent game state; <see cref="SyncBoard"/> only copies referee
/// occupancy into proxy meshes.
/// </remarks>
public partial class GameStageView : Control
{
    private Blockout? _stage;
    private TextureRect _view = null!;
    private Label _message = null!;
    private bool _syncedOnce;

    /// <summary>The blockout stage, or null when the scene failed to load.</summary>
    public Blockout? Stage => _stage;

    /// <summary>The production Zero projection mounted under the stage anchor.</summary>
    public ZeroProjection? Projection => _stage?.Projection;

    /// <summary>Empty when the stage loaded; otherwise a diagnostic.</summary>
    public string Error { get; private set; } = string.Empty;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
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

        BuildStage();
    }

    /// <summary>
    /// Copy the referee's occupancy into the 3D blockout. The call performs no
    /// legality checks and never changes the session.
    /// </summary>
    public void SyncBoard(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_stage is null)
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
        stage.InitialPov = StagePov.SeatedTrainer;
        AddChild(stage);
        _stage = stage;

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
        GD.Print(
            $"playable-stage: viewport={stage.ShotViewport.Size} " +
            $"pov={stage.CurrentPov} " +
            $"zero={stage.Projection?.GetPath() ?? "missing"} " +
            $"anchor={stage.ZeroAnchor.Position}");
    }

    private void Fail(string error)
    {
        Error = error;
        GD.PushError($"playable-stage: {error}");
        _message.Text = $"3D stage unavailable\n{error}";
        _message.Visible = true;
    }
}
