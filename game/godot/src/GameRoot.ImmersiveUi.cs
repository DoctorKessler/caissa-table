using System;
using System.Collections.Generic;
using Caissa.Core.Chess;
using Caissa.Core.Zero;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

/// <summary>
/// Builds the player-facing, 3D-first screen while leaving game rules and
/// backend state in <see cref="GameRoot"/> and <see cref="GameSession"/>.
/// </summary>
public partial class GameRoot
{
    private static readonly Color OverlayColor = new(0.055f, 0.045f, 0.038f, 0.93f);

    private Label? _recentMoveView;
    private RichTextLabel? _moveLedgerView;
    private PanelContainer? _moveLedgerPanel;
    private Button? _moveLedgerToggle;
    private bool _moveLedgerHasMoves;
    private Button? _nextGameButton;
    private Button? _retryMatchSaveButton;
    private Button? _loreArchiveToggle;
    private PanelContainer? _loreArchivePanel;
    private RichTextLabel? _loreArchiveText;
    private PanelContainer? _chatPanel;
    private PanelContainer? _settingsPanel;
    private VBoxContainer? _settingsContent;
    private Label? _dialogueSubtitle;
    private Label? _thinkingIndicator;
    private double _waitingSeconds;
    private double _subtitleHoldSeconds;

    /// <summary>
    /// Build the full-viewport stage and its small player HUD. The hidden
    /// backend controls preserve existing integration hooks without drawing
    /// the legacy board, training toolbar or service panels.
    /// </summary>
    private void BuildImmersiveUi()
    {
        // The full-screen root is only a layout host. Let unclaimed clicks
        // continue to GameStageView._UnhandledInput so they can pick squares.
        MouseFilter = MouseFilterEnum.Ignore;

        var screen = new Control
        {
            Name = "ImmersiveGameScreen",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(screen);
        BuildFullscreenStage(screen);

        var inset = new MarginContainer
        {
            Name = "GameHud",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        inset.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        inset.AddThemeConstantOverride("margin_left", 22);
        inset.AddThemeConstantOverride("margin_right", 22);
        inset.AddThemeConstantOverride("margin_top", 18);
        inset.AddThemeConstantOverride("margin_bottom", 18);
        screen.AddChild(inset);

        var columns = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        columns.AddThemeConstantOverride("separation", 14);
        inset.AddChild(columns);

        var leftColumn = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        leftColumn.AddThemeConstantOverride("separation", 8);
        columns.AddChild(leftColumn);
        BuildStatusCard(leftColumn);
        leftColumn.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ExpandFill });
        BuildRecentMoveCard(leftColumn);

        var rightColumn = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(320, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        rightColumn.AddThemeConstantOverride("separation", 8);
        columns.AddChild(rightColumn);
        BuildMoveLedger(rightColumn);
        rightColumn.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ExpandFill });
        BuildZeroChat(screen);
        BuildJournal(screen);

        BuildBackendControlState();
        if (_settingsContent is not null)
        {
            _voiceToggle.GetParent().RemoveChild(_voiceToggle);
            _settingsContent.AddChild(_voiceToggle);
        }
        BuildDialogueOverlay(screen);
        UpdateZeroPhaseLabel();
        if (_narrative is null)
        {
            AppendZeroNotice("Zero is unavailable because the lore ledger could not be loaded.");
        }
        else
        {
            AppendZeroLine("Zero", ZeroGreeting());
        }
    }

    private void BuildFullscreenStage(Control parent)
    {
        _stageView = new GameStageView
        {
            Name = "PlayableStageView",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _stageView.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        parent.AddChild(_stageView);
        _stageView.SquarePressed += OnSquarePressed;
        _stageView.BoardRequested += ReturnToBoard;
        _stageView.ConversationRequested += EnterConversationFromStage;
    }

    private void BuildStatusCard(Container parent)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        parent.AddChild(row);
        var panel = OverlayPanel("GameStatusCard");
        panel.CustomMinimumSize = new Vector2(330, 64);
        row.AddChild(panel);
        row.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 2);
        panel.AddChild(content);
        content.AddChild(Text("A PIECE BETWEEN WORLDS", 12, Gold));
        _status = Text("Your move.", 14, Ink);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(_status);
        _zeroPhaseLabel = Text(string.Empty, 11, Muted);
        _zeroPhaseLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(_zeroPhaseLabel);
        _zeroTaskLabel = Text(string.Empty, 11, Gold);
        _zeroTaskLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(_zeroTaskLabel);
        _nextGameButton = TextButton("Next game", new Color(Gold), new Color("#1a1613"));
        _nextGameButton.Visible = false;
        _nextGameButton.Pressed += StartNewGame;
        content.AddChild(_nextGameButton);
        _retryMatchSaveButton = TextButton("Retry saving game", new Color("#704931"), new Color(Ink));
        _retryMatchSaveButton.Visible = false;
        _retryMatchSaveButton.Pressed += RetryFinishedGameSave;
        content.AddChild(_retryMatchSaveButton);
        _exerciseBoardLabel = Text(string.Empty, 14, Gold);
        _exerciseBoardLabel.Visible = false;
        content.AddChild(_exerciseBoardLabel);
        _skipIntroButton = TextButton("Skip introduction", new Color("#2f2822"), new Color(Ink));
        _skipIntroButton.Visible = false;
        _skipIntroButton.Pressed += SkipZeroIntroduction;
        content.AddChild(_skipIntroButton);
        _dismissLessonButton = TextButton("Dismiss lesson", new Color("#2f2822"), new Color(Ink));
        _dismissLessonButton.Visible = false;
        _dismissLessonButton.Pressed += DismissActiveLesson;
        content.AddChild(_dismissLessonButton);
    }

    private void BuildRecentMoveCard(Container parent)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        parent.AddChild(row);
        var panel = OverlayPanel("RecentMoveCard");
        _recentMoveCard = panel;
        panel.Visible = false;
        panel.CustomMinimumSize = new Vector2(300, 112);
        row.AddChild(panel);
        row.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 6);
        panel.AddChild(content);
        content.AddChild(Text("RECENT MOVE", 10, Gold));
        _recentMoveView = Text("Opening position · White to move.", 14, Ink);
        _recentMoveView.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(_recentMoveView);
    }

    private void BuildMoveLedger(Container parent)
    {
        var group = new VBoxContainer();
        group.AddThemeConstantOverride("separation", 6);
        parent.AddChild(group);

        var toolbar = new HBoxContainer { Name = "HudToolbar" };
        toolbar.AddThemeConstantOverride("separation", 5);
        group.AddChild(toolbar);

        _moveLedgerToggle = TextButton("♜", new Color("#2f2822"), new Color(Ink));
        _moveLedgerToggle.TooltipText = "Move ledger";
        _moveLedgerToggle.CustomMinimumSize = new Vector2(42, 38);
        _moveLedgerToggle.AddThemeFontSizeOverride("font_size", 12);
        _moveLedgerToggle.Pressed += ToggleMoveLedger;
        toolbar.AddChild(_moveLedgerToggle);

        _loreArchiveToggle = TextButton("✦", new Color("#2f2822"), new Color(Ink));
        _loreArchiveToggle.TooltipText = "Journal";
        _loreArchiveToggle.CustomMinimumSize = new Vector2(42, 38);
        _loreArchiveToggle.AddThemeFontSizeOverride("font_size", 12);
        _loreArchiveToggle.Pressed += ToggleLoreArchive;
        toolbar.AddChild(_loreArchiveToggle);

        var chatToggle = TextButton("☰", new Color("#2f2822"), new Color(Ink));
        chatToggle.TooltipText = "Conversation history and message Zero";
        chatToggle.Pressed += () => { if (_chatPanel is not null) _chatPanel.Visible = !_chatPanel.Visible; };
        toolbar.AddChild(chatToggle);
        var settingsToggle = TextButton("⚙", new Color("#2f2822"), new Color(Ink));
        settingsToggle.TooltipText = "Settings";
        settingsToggle.Pressed += () => { if (_settingsPanel is not null) _settingsPanel.Visible = !_settingsPanel.Visible; };
        toolbar.AddChild(settingsToggle);
        var board = TextButton("♟", new Color("#2f2822"), new Color(Ink));
        board.TooltipText = "Return to the board and continue";
        board.Pressed += ReturnToBoard;
        toolbar.AddChild(board);
        toolbar.MoveChild(_loreArchiveToggle, 0);
        toolbar.MoveChild(chatToggle, 1);

        _settingsPanel = OverlayPanel("SettingsPanel");
        _settingsPanel.Visible = false;
        group.AddChild(_settingsPanel);
        _settingsContent = new VBoxContainer();
        _settingsPanel.AddChild(_settingsContent);
        _settingsContent.AddChild(Text("SETTINGS", 12, Gold));
        _settingsContent.AddChild(Text("Save: automatic", 12, Muted));
        foreach (var futureOption in new[] { "LLM settings", "TTS settings", "Debug / testing" })
        {
            var unavailable = TextButton(futureOption + " · coming later", new Color("#2f2822"), new Color(Ink));
            unavailable.Disabled = true;
            unavailable.TooltipText = "This settings section is not available yet.";
            _settingsContent.AddChild(unavailable);
        }

        _loreArchivePanel = OverlayPanel("LoreArchivePanel");
        _loreArchivePanel.CustomMinimumSize = new Vector2(0, 250);
        _loreArchivePanel.Visible = false;
        group.AddChild(_loreArchivePanel);
        _loreArchiveText = new RichTextLabel
        {
            Name = "LoreArchiveText",
            BbcodeEnabled = false,
            CustomMinimumSize = new Vector2(0, 226),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _loreArchiveText.AddThemeFontSizeOverride("normal_font_size", 13);
        _loreArchiveText.AddThemeColorOverride("default_color", new Color(Ink));
        _loreArchivePanel.AddChild(_loreArchiveText);

        _moveLedgerPanel = OverlayPanel("MoveLedgerPanel");
        _moveLedgerPanel.CustomMinimumSize = new Vector2(0, 250);
        _moveLedgerPanel.Visible = false;
        group.AddChild(_moveLedgerPanel);
        _moveLedgerView = new RichTextLabel
        {
            Name = "MoveLedgerText",
            BbcodeEnabled = true,
            ScrollFollowing = true,
            FitContent = false,
            CustomMinimumSize = new Vector2(0, 226),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _moveLedgerView.AddThemeFontSizeOverride("normal_font_size", 13);
        _moveLedgerView.AddThemeColorOverride("default_color", new Color(Ink));
        _moveLedgerView.Text = "No moves yet.";
        var ledgerContent = new VBoxContainer();
        _moveLedgerPanel.AddChild(ledgerContent);
        ledgerContent.AddChild(_moveLedgerView);
    }

    private void BuildZeroChat(Control parent)
    {
        var panel = OverlayPanel("ZeroChatPanel");
        _chatPanel = panel;
        panel.Visible = false;
        panel.CustomMinimumSize = new Vector2(320, 206);
        panel.AnchorLeft = 1f; panel.AnchorRight = 1f;
        panel.AnchorTop = 1f; panel.AnchorBottom = 1f;
        panel.OffsetLeft = -342; panel.OffsetRight = -22;
        panel.OffsetTop = -224; panel.OffsetBottom = -18;
        parent.AddChild(panel);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 7);
        panel.AddChild(content);
        content.AddChild(Text("ZERO", 11, Gold));

        _zeroLog = new RichTextLabel
        {
            Name = "ZeroConversation",
            BbcodeEnabled = true,
            ScrollFollowing = true,
            FitContent = false,
            CustomMinimumSize = new Vector2(0, 118),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _zeroLog.MetaClicked += meta => OpenJournalEntry(meta.AsString());
        _zeroLog.AddThemeFontSizeOverride("normal_font_size", 12);
        _zeroLog.AddThemeColorOverride("default_color", new Color(Ink));
        content.AddChild(_zeroLog);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 7);
        content.AddChild(row);
        _zeroInput = new LineEdit
        {
            Name = "ZeroMessageInput",
            PlaceholderText = "Message Zero…",
            MaxLength = 280,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Editable = _narrative is not null && _zeroChat is not null,
        };
        _zeroInput.AddThemeFontSizeOverride("font_size", 12);
        _zeroInput.AddThemeColorOverride("font_color", new Color(Ink));
        _zeroInput.AddThemeColorOverride("font_placeholder_color", new Color(Muted));
        _zeroInput.FocusEntered += OnZeroChatFocused;
        _zeroInput.TextSubmitted += _ => OnZeroChatSubmitted();
        row.AddChild(_zeroInput);

        _zeroSend = TextButton("Send", new Color(Gold), new Color("#1a1613"));
        _zeroSend.CustomMinimumSize = new Vector2(62, 34);
        _zeroSend.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _zeroSend.AddThemeFontSizeOverride("font_size", 12);
        _zeroSend.Disabled = _narrative is null || _zeroChat is null;
        _zeroSend.Pressed += OnZeroChatSubmitted;
        row.AddChild(_zeroSend);

        var boardButton = TextButton("Board", new Color(Gold), new Color("#1a1613"));
        boardButton.TooltipText = "Return to the board and continue the game.";
        boardButton.Pressed += ReturnToBoard;
        row.AddChild(boardButton);
    }

    private void OnZeroChatFocused() => _stageView?.SetCameraPov(StagePov.SeatedTrainer);

    /// <summary>Display and record a line only when its voice or text fallback begins.</summary>
    private void OnZeroPlaybackStarted(CharacterInteractionNotice notice)
    {
        StopJournalSpeech();
        RememberRecallAnswerExposure(notice);
        var text = StripTags(notice.Speech);
        if (notice.QuestionKind == CharacterQuestionKind.Hint &&
            notice.AssistanceLevel == ZeroAssistanceLevel.DirectionalHint && notice.SessionId == _matchId &&
            _session is not null && text.Contains("Would you like the specific move?", StringComparison.Ordinal))
        {
            _hintOfferMatch = _matchId;
            _hintOfferFen = _session.Fen;
        }
        else
        {
            _hintOfferMatch = null;
            _hintOfferFen = null;
        }
        AppendZeroLine("Zero", text);
        if (_dialogueSubtitle is not null)
        {
            _dialogueSubtitle.Text = text;
            _dialogueSubtitle.Visible = true;
            _subtitleHoldSeconds = 2.0;
        }
    }

    private void BuildDialogueOverlay(Control parent)
    {
        _dialogueSubtitle = new Label
        {
            Name = "ZeroSubtitle",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.52f,
            AnchorBottom = 0.52f,
            OffsetLeft = -280,
            OffsetRight = 280,
            OffsetBottom = 130,
        };
        _dialogueSubtitle.AddThemeFontSizeOverride("font_size", 19);
        _dialogueSubtitle.AddThemeColorOverride("font_color", new Color("#e6f4f7"));
        _dialogueSubtitle.AddThemeColorOverride("font_outline_color", new Color("#07101b"));
        _dialogueSubtitle.AddThemeConstantOverride("outline_size", 5);
        _dialogueSubtitle.AddThemeFontOverride("font", new SystemFont { FontNames = new[] { "Consolas", "Courier New" } });
        parent.AddChild(_dialogueSubtitle);

        _thinkingIndicator = new Label
        {
            Name = "ZeroThinkingIndicator",
            Text = "◌  THINKING",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.37f,
            AnchorBottom = 0.37f,
            OffsetLeft = -75,
            OffsetRight = 75,
            OffsetBottom = 28,
        };
        _thinkingIndicator.AddThemeFontSizeOverride("font_size", 12);
        _thinkingIndicator.AddThemeColorOverride("font_color", new Color("#d8eef5"));
        _thinkingIndicator.AddThemeColorOverride("font_outline_color", new Color("#07101b"));
        _thinkingIndicator.AddThemeConstantOverride("outline_size", 4);
        parent.AddChild(_thinkingIndicator);
    }

    private void UpdateDialogueOverlay(double delta)
    {
        UpdateConversationLayout();
        var phase = _interactions?.ActiveSnapshot?.Phase;
        var waiting = phase is InteractionPhase.Queued or InteractionPhase.Generating or InteractionPhase.PreparingVoice;
        _stageView?.SetProcessingVisual(waiting);
        _waitingSeconds = waiting ? _waitingSeconds + delta : 0;
        if (_thinkingIndicator is not null)
        {
            _thinkingIndicator.Visible = waiting && _waitingSeconds >= 0.8;
            _thinkingIndicator.Text = phase == InteractionPhase.PreparingVoice ? "◌  PREPARING VOICE" : "◌  THINKING";
        }
        if (_dialogueSubtitle is null) return;
        if (phase == InteractionPhase.Playing) _subtitleHoldSeconds = 2.0;
        else if (_subtitleHoldSeconds > 0) _subtitleHoldSeconds -= delta;
        else _dialogueSubtitle.Visible = false;
    }

    private void EnterConversationFromStage()
    {
        if (_chatPanel is not null) _chatPanel.Visible = true;
        _stageView?.SetCameraPov(StagePov.SeatedTrainer);
        _zeroInput?.GrabFocus();
    }

    private void ReturnToBoard()
    {
        _zeroInput?.ReleaseFocus();
        _stageView?.SetCameraPov(StagePov.SeatedBoard);
        TryCommitPendingBotMove();
    }

    private void BuildBackendControlState()
    {
        var state = new Control
        {
            Name = "HiddenBackendControlState",
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(state);

        _boardGrid = new GridContainer { Columns = 8 };
        state.AddChild(_boardGrid);
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                var square = (7 - row) * 8 + column;
                var button = new Button
                {
                    CustomMinimumSize = new Vector2(SquareSize, SquareSize),
                    FocusMode = FocusModeEnum.None,
                    Alignment = HorizontalAlignment.Center,
                };
                button.Pressed += () => OnSquarePressed(square);
                _squares[square] = button;
                _boardGrid.AddChild(button);
            }
        }

        _ratingLabel = Text("Rating: loading…", 13, Ink);
        _servicesLabel = Text("engine: checking · llm: checking · voice: checking", 11, Muted);
        _log = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = true };
        state.AddChild(_ratingLabel);
        state.AddChild(_servicesLabel);
        state.AddChild(_log);

        _opponentPicker = new OptionButton();
        foreach (var bot in _catalog.Bots)
        {
            _opponentPicker.AddItem($"{bot.Label}  ·  {bot.Rating:0} ± {bot.RatingUncertainty:0}");
        }
        _opponentPicker.Selected = 0;
        _opponentPicker.ItemSelected += OnOpponentSelected;
        state.AddChild(_opponentPicker);

        _coachingPicker = new OptionButton();
        _coachingPicker.AddItem("Coaching: normal");
        _coachingPicker.AddItem("Coaching: reduced unsolicited");
        _coachingPicker.AddItem("Coaching: requested only");
        _coachingPicker.Selected = _coachingSettings.Mode switch
        {
            ZeroCoachingMode.Reduced => 1,
            ZeroCoachingMode.RequestedOnly => 2,
            _ => 0,
        };
        _coachingPicker.ItemSelected += OnCoachingModeSelected;
        state.AddChild(_coachingPicker);

        _voiceToggle = new CheckButton { Text = "Voice", ButtonPressed = true };
        _voiceToggle.Toggled += OnVoiceToggled;
        state.AddChild(_voiceToggle);

        _resignButton = TextButton("Resign", new Color("#3a322c"), new Color(Ink));
        _resignButton.Pressed += OnResign;
        state.AddChild(_resignButton);

    }

    private void ToggleMoveLedger()
    {
        if (_moveLedgerPanel is null || _moveLedgerToggle is null)
        {
            return;
        }

        _moveLedgerPanel.Visible = !_moveLedgerPanel.Visible;
        if (_moveLedgerPanel.Visible && _loreArchivePanel is not null && _loreArchiveToggle is not null)
        {
            _loreArchivePanel.Visible = false;
        }
    }

    private void ToggleLoreArchive() => ToggleJournal();

    private void RefreshLoreArchive() => RefreshJournalList();

    private static string FormatRecentMove(string who, MoveOutcome move)
    {
        var route = move.Uci.Length >= 4
            ? $"{move.Uci[..2]} to {move.Uci[2..4]}"
            : move.Uci;
        var facts = new List<string>();
        if (move.IsCastle)
        {
            facts.Add("Castling");
        }
        else if (move.IsEnPassant)
        {
            facts.Add("En passant capture");
        }
        else if (move.IsCapture)
        {
            facts.Add($"Capture {move.CapturedPiece ?? "piece"}");
        }

        if (move.IsPromotion)
        {
            facts.Add("Promotion");
        }

        if (move.IsMate)
        {
            facts.Add("Checkmate");
        }
        else if (move.IsCheck)
        {
            facts.Add("Check");
        }

        if (facts.Count == 0)
        {
            facts.Add("No capture or check");
        }

        return $"{who} · {move.San}\n{route} · {string.Join(" · ", facts)}";
    }

    private static PanelContainer OverlayPanel(string name)
    {
        var panel = new PanelContainer
        {
            Name = name,
            MouseFilter = MouseFilterEnum.Stop,
        };
        panel.AddThemeStyleboxOverride("panel", Box(OverlayColor, 9, 11));
        return panel;
    }
}
