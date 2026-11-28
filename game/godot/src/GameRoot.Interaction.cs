using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Caissa.Core.Chess;
using Caissa.Core.Dialogue;
using Caissa.Core.Engines;
using Caissa.Core.Rating;
using Caissa.Core.Speech;
using Caissa.Core.Zero;
using CaissaGame.Interaction;
using CaissaGame.Presentation.Characters;
using CaissaGame.Runtime;
using Godot;

namespace CaissaGame;

/// <summary>
/// Phase 3 playable integration: the existing Control-based table, the blockout
/// 3D stage, the production Zero projection and the character interaction
/// coordinator. Chess rules remain in <see cref="GameSession"/>; this file only
/// builds referee facts, chooses a training question and routes the result.
/// </summary>
public partial class GameRoot
{
    private GameStageView? _stageView;
    private PanelContainer? _stagePanel;
    private CharacterInteractionCoordinator? _interactions;
    private CharacterInteractionDiagnostics? _interactionDiagnostics;
    private DialogueEventPolicy? _dialoguePolicy;
    private ScriptedDialogueProvider? _scriptedDialogue;
    private LocalLlmDialogueProvider? _localDialogue;
    private SilentVoiceProvider? _silentVoice;
    private PrerecordedVoiceProvider? _prerecordedVoice;
    private ChatterboxVoiceProvider? _chatterboxVoice;
    private CharacterVoiceCache? _voiceCache;
    private string _zeroVoiceMode = "auto";
    private string _zeroDialogueMode = "auto";
    private int _boardRevision;
    private long _lastPlayerActivityMs;
    private long _lastInactivityRequestMs;
    private RatingSnapshot? _lastRatingSnapshot;
    private MoveOutcome? _pendingPlayerCommentary;
    private readonly RuntimeReadiness _runtime = new();
    private RuntimeTelemetry? _telemetry;
    private ZeroConversationIndex? _conversationIndex;
    private SemanticMemoryRuntime? _semanticMemory;
    private bool _conversationIndexUnavailable;
    private ZeroChessKnowledgeIndex? _chessKnowledge;

    private ZeroConversationIndex? ConversationIndex()
    {
        if (_conversationIndex is not null || _conversationIndexUnavailable) return _conversationIndex;
        try
        {
            _conversationIndex = new ZeroConversationIndex(ProjectSettings.GlobalizePath("user://zero/conversation.jsonl"));
        }
        catch (Exception error)
        {
            _conversationIndexUnavailable = true;
            GD.PushWarning($"Zero conversation memory unavailable: {error.Message}");
        }
        return _conversationIndex;
    }

    private void RememberPlayerText(string gameId, string text, string? reply = null, bool deferSemanticRefresh = false)
    {
        var trimmed = TrimTo280(text);
        if (trimmed.Length == 0) return;
        try
        {
            ConversationIndex()?.Append(new ZeroConversationTurn(gameId, trimmed, reply));
            if (!deferSemanticRefresh) _semanticMemory?.QueueRefresh();
        }
        catch (Exception error)
        {
            GD.PushWarning($"Zero could not save conversation memory: {error.Message}");
        }
    }

    /// <summary>Read-only service readiness for the UI and development diagnostics.</summary>
    public string RuntimeStatusSummary => _runtime.Summary;
    public string RuntimeStatusDetail => _runtime.Describe();

    /// <summary>True once the coordinator exists and has been configured.</summary>
    private bool HasInteractions => _interactions is not null;

    /// <summary>Insert the 3D stage above the 2D board in the left column.</summary>
    private void BuildPlayableStage(Container left)
    {
        _stagePanel = new PanelContainer
        {
            Name = "PlayableStagePanel",
            CustomMinimumSize = new Vector2(0, 220),
            // Keep the stage at its authored height. Letting it expand pushed
            // the fixed-size board and the player status below short windows.
            SizeFlagsVertical = SizeFlags.Fill,
        };
        _stagePanel.AddThemeStyleboxOverride("panel", Box(new Color("#0a0908"), 10, 4));
        left.AddChild(_stagePanel);
        left.MoveChild(_stagePanel, Math.Min(2, left.GetChildCount() - 1));

        _stageView = new GameStageView
        {
            Name = "PlayableStageView",
            CustomMinimumSize = new Vector2(0, 210),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _stagePanel.AddChild(_stageView);
        _stageView.SquarePressed += OnSquarePressed;
    }

    /// <summary>Add the five explicit training interactions under the chat box.</summary>
    private void BuildQuestionControls(Container right)
    {
        right.AddChild(Text("TRAINING QUESTIONS", 11, Muted));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        right.AddChild(row);
        AddTrainingButton(row, "Evaluate", CharacterQuestionKind.Evaluation);
        AddTrainingButton(row, "Tactics", CharacterQuestionKind.Tactics);
        AddTrainingButton(row, "Hint", CharacterQuestionKind.Hint);
        AddTrainingButton(row, "Last move", CharacterQuestionKind.LastMove);
        AddTrainingButton(row, "Progress", CharacterQuestionKind.Performance);

        var note = Text(
            "Evaluate and Tactics explain verified facts about the current board.",
            10,
            Muted);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(note);
    }

    private void AddTrainingButton(
        Container parent,
        string label,
        CharacterQuestionKind kind)
    {
        var button = TextButton(label, new Color("#2f2822"), new Color(Ink));
        button.CustomMinimumSize = new Vector2(0, 30);
        button.AddThemeFontSizeOverride("font_size", 11);
        button.Pressed += () => _ = SubmitZeroQuestionAsync(kind, string.Empty);
        parent.AddChild(button);
    }

    /// <summary>Create providers, policy and coordinator after the UI and stage exist.</summary>
    private void BuildInteractionSystem()
    {
        try
        {
            var path = System.IO.Path.Combine(EngineLocator.RepositoryRoot, "lore", "zero", "chess-knowledge.json");
            _chessKnowledge = new ZeroChessKnowledgeIndex(path);
        }
        catch (Exception error) { GD.PushWarning($"chess reference unavailable: {error.Message}"); }
        _dialoguePolicy = new DialogueEventPolicy(new DialoguePolicySettings(
            PlayerMoveCooldownMs: 12_000,
            InactivityIdleMs: 30_000,
            InactivityCooldownMs: 60_000,
            InactivityEnabled:
                System.Environment.GetEnvironmentVariable("CAISSA_ZERO_INACTIVITY") == "1",
            InterruptMargin: 5,
            MaxQueueDepth: 2));

        _zeroVoiceMode = NormaliseMode(
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_VOICE"), "auto");
        _zeroDialogueMode = NormaliseMode(
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_DIALOGUE"), "auto");

        _scriptedDialogue = new ScriptedDialogueProvider();
        _silentVoice = new SilentVoiceProvider();
        _prerecordedVoice = new PrerecordedVoiceProvider("res://assets/voice");
        _voiceCache = CreateVoiceCache();
        _chatterboxVoice = _tts is null
            ? null
            : new ChatterboxVoiceProvider(_tts, _zeroVoiceId, cache: _voiceCache);
        ConfigureSemanticMemory();
        _localDialogue = _zeroChat is null
            ? null
            : new LocalLlmDialogueProvider(_zeroChat, _semanticMemory is null ? null : _semanticMemory.RecallAsync);
        CreateAuthoredProviders();
        LoadAuthoredContent();
        if (OS.IsDebugBuild())
        {
            ZeroChatClient.RejectedContentObserver = content =>
                GD.Print($"zero-llm: reply rejected content={content}");
        }

        var presentation = _stageView?.Projection?.Presentation;
        if (presentation is null)
        {
            GD.PushWarning(
                "character-interaction: ZeroProjection presentation is unavailable; " +
                "dialogue will run without 3D presentation.");
        }

        _interactions = new CharacterInteractionCoordinator
        {
            Name = "CharacterInteractionCoordinator",
        };
        AddChild(_interactions);
        _interactions.Configure(new CharacterInteractionCoordinatorOptions(
            CharacterId: "zero",
            SessionId: string.Empty,
            Policy: _dialoguePolicy,
            DialogueProvider: SelectDialogueProvider(_llmReady),
            FallbackDialogueProvider: _scriptedDialogue,
            AuthoredProvider: _authoredProvider,
            VoiceProvider: WrapVoice(SelectVoiceProvider()),
            Presentation: presentation,
            NowMs: () => (long)Time.GetTicksMsec()));
        _interactions.ResponseReady += OnZeroResponseReady;
        _interactions.PlaybackStarted += OnZeroPlaybackStarted;
        _interactions.InteractionFinished += OnZeroInteractionFinished;

        _interactionDiagnostics = new CharacterInteractionDiagnostics
        {
            Name = "CharacterInteractionDiagnostics",
        };
        AddChild(_interactionDiagnostics);
        _interactionDiagnostics.Bind(
            _interactions,
            presentation,
            () => $"{_runtime.Summary}\nvoice-cache: entries={_voiceCache?.Count ?? 0} " +
                $"hits={_voiceCache?.Hits ?? 0} misses={_voiceCache?.Misses ?? 0} " +
                $"bytes={_voiceCache?.Bytes ?? 0}");
    }

    private static CharacterVoiceCache? CreateVoiceCache()
    {
        if (System.Environment.GetEnvironmentVariable("CAISSA_VOICE_CACHE") == "0")
        {
            return null;
        }

        var entries = ParseInt("CAISSA_VOICE_CACHE_ENTRIES", 24, 1, 256);
        var megabytes = ParseInt("CAISSA_VOICE_CACHE_MB", 24, 1, 512);
        var cache = new CharacterVoiceCache(entries, megabytes * 1024L * 1024L);
        GD.Print($"voice-cache: enabled entries={entries} max_mb={megabytes}");
        return cache;
    }

    private static int ParseInt(string name, int fallback, int min, int max)
    {
        var text = System.Environment.GetEnvironmentVariable(name);
        return int.TryParse(text, out var value) ? Math.Clamp(value, min, max) : fallback;
    }

    private static string NormaliseMode(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToLowerInvariant();

    private ICharacterDialogueProvider? SelectDialogueProvider(bool llmReady)
    {
        if (_zeroDialogueMode == "scripted")
        {
            return null;
        }

        if (_zeroDialogueMode == "local")
        {
            return _localDialogue;
        }

        return llmReady ? _localDialogue : null;
    }

    private ICharacterVoiceProvider SelectVoiceProvider()
    {
        if (_silentVoice is null)
        {
            throw new InvalidOperationException("voice providers are not initialized");
        }

        return _zeroVoiceMode switch
        {
            "prerecorded" => (ICharacterVoiceProvider?)_prerecordedVoice ?? _silentVoice,
            "chatterbox" => (ICharacterVoiceProvider?)_chatterboxVoice ?? _silentVoice,
            "silent" => _silentVoice,
            _ => _ttsReady && _chatterboxVoice is not null
                ? _chatterboxVoice
                : _silentVoice,
        };
    }

    /// <summary>Apply the readiness probe to future dialogue and voice requests.</summary>
    private void ApplyInteractionProviders(bool llmReady, bool ttsReady)
    {
        if (_interactions is null)
        {
            return;
        }

        if (_zeroDialogueMode != "scripted")
        {
            _interactions.SetDialogueProvider(SelectDialogueProvider(llmReady));
        }

        if (_zeroVoiceMode == "auto")
        {
            _interactions.SetVoiceProvider(WrapVoice(
                ttsReady && _chatterboxVoice is not null
                    ? _chatterboxVoice
                    : _silentVoice));
        }

        GD.Print(
            $"character-interaction: services llm={llmReady} tts={ttsReady} " +
            $"dialogue={_interactions.DialogueProviderId} voice={_interactions.VoiceProviderId}");
    }

    /// <summary>Call from the existing voice toggle so it governs Zero's voice too.</summary>
    private void OnInteractionVoiceToggled(bool enabled)
    {
        if (_interactions is null)
        {
            return;
        }

        if (!enabled)
        {
            _interactions.SetVoiceProvider(WrapVoice(_silentVoice));
            return;
        }

        _interactions.SetVoiceProvider(WrapVoice(SelectVoiceProvider()));
    }

    /// <summary>Start a new match session and invalidate every old callback.</summary>
    private void BeginInteractionSession()
    {
        _boardRevision = 0;
        _lastPlayerActivityMs = (long)Time.GetTicksMsec();
        _lastInactivityRequestMs = 0;
        _pendingPlayerCommentary = null;
        _currentObservations = Array.Empty<ZeroObservation>();
        _activeAssistanceLevel = ZeroAssistanceLevel.None;
        _pendingConceptIntroduction = null;
        SuspendLiveLesson("new-session");
        CancelZeroIntroductionForNewSession();
        _interactions?.BeginSession(_matchId);
        _interactions?.UpdateBoardRevision(_boardRevision);
        _authoredReactions?.BeginSession(_matchId, _boardRevision);
        _stageView?.SyncBoard(_session);
        SetZeroBusy(false);
        UpdateZeroPhaseLabel();
    }

    /// <summary>Record genuine player activity for the optional inactivity policy.</summary>
    private void MarkPlayerActivity()
    {
        _lastPlayerActivityMs = (long)Time.GetTicksMsec();
        _dialoguePolicy?.MarkActivity(_lastPlayerActivityMs);
    }

    /// <summary>Mirror an accepted move into the stage and publish its revision.</summary>
    private void OnBoardChanged(bool playerMove, MoveOutcome move)
    {
        SaveActiveMatch();
        _boardRevision++;
        _interactions?.UpdateBoardRevision(_boardRevision);
        _authoredReactions?.UpdateBoardRevision(_boardRevision);
        _stageView?.SyncBoard(_session);
        RecordBoardObservations(playerMove, move);
        ObserveEducationalOpportunities(playerMove, move);
        MarkPlayerActivity();
        if (playerMove)
        {
            // Comment after the opponent's reply, when the board is stable. A
            // player move can otherwise be superseded by the engine's reply
            // before generation/voice finishes, which would discard every
            // gameplay comment.
            if (IsSignificantMove(move))
            {
                _pendingPlayerCommentary = move;
            }

            // Assistance is scoped to the decision that requested it. The
            // journal retains the exposed event for the next decision.
            _activeAssistanceLevel = ZeroAssistanceLevel.None;
            return;
        }

        if (_pendingPlayerCommentary is { } pending && !_session.IsOver)
        {
            _pendingPlayerCommentary = null;
            _ = RequestZeroCommentaryAsync(pending);
        }

        _ = TryPlayPendingConceptIntroductionAsync();
    }

    private static bool IsSignificantMove(MoveOutcome move) =>
        move.IsCapture ||
        move.IsCheck ||
        move.IsMate ||
        move.IsPromotion ||
        move.Ply <= 4 ||
        move.Ply % 8 == 0;

    private async Task RequestZeroSessionStartAsync()
    {
        if (_interactions is null || _finished)
        {
            return;
        }

        try
        {
            var prompt =
                "Greet me and name the current training task in one or two short sentences.";
                    var request = BuildInteractionRequest(
            DialogueTrigger.SessionStart,
            CharacterQuestionKind.None,
            string.Empty,
            prompt,
            significant: false,
            requireRevision: false) with
        {
            // Warm-up must not spend a model request before the service is
            // ready. The authored greeting is the startup line; the first
            // model-backed line waits for a real player interaction.
            ProviderPreference = _zeroDialogueMode == "local" && !_llmReady
                ? DialogueProviderPreference.Scripted
                : DialogueProviderPreference.Default,
        };
            await _interactions.RequestAsync(request);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero session start failed: {error.Message}");
        }
    }

    /// <summary>
    /// Development-only real-provider check. Set CAISSA_ZERO_AUTO_ASK to a
    /// question to exercise the full game path without UI automation, and
    /// CAISSA_ZERO_AUTO_QUIT=1 to exit after the answer. It is debug-gated and
    /// absent from release builds.
    /// </summary>
    private async Task MaybeAutoAskAsync()
    {
        var question = System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_ASK");
        if (!OS.IsDebugBuild() || string.IsNullOrWhiteSpace(question))
        {
            return;
        }

        try
        {
            await ToSignal(
                GetTree().CreateTimer(1.0),
                SceneTreeTimer.SignalName.Timeout);
            if (_zeroDialogueMode == "local")
            {
                for (var i = 0; i < 90 && !_llmReady; i++)
                {
                    await ToSignal(
                        GetTree().CreateTimer(1.0),
                        SceneTreeTimer.SignalName.Timeout);
                }

                GD.Print($"zero auto-ask: llm_ready={_llmReady}");
            }

            if (_zeroVoiceMode == "chatterbox")
            {
                for (var i = 0; i < 30 && !_ttsReady; i++)
                {
                    await ToSignal(
                        GetTree().CreateTimer(1.0),
                        SceneTreeTimer.SignalName.Timeout);
                }

                GD.Print($"zero auto-ask: tts_ready={_ttsReady}");
            }

            for (var i = 0; i < 60; i++)
            {
                // The interruption acceptance path must ask while an authored
                // beat is active. Waiting for the idle gap between beats makes
                // the question arrive after the sequence has resumed, which
                // exercises no interruption at all.
                if (_introSession is not null && _introductionPlaying)
                {
                    if (_interactions is { HasActive: true })
                    {
                        break;
                    }

                    await ToSignal(
                        GetTree().CreateTimer(0.1),
                        SceneTreeTimer.SignalName.Timeout);
                    continue;
                }

                if (!_finished &&
                    !_zeroBusy &&
                    _session is not null &&
                    _session.WhiteToMove == _playerIsWhite &&
                    _interactions is { HasActive: false, QueueDepth: 0 })
                {
                    break;
                }

                await ToSignal(
                    GetTree().CreateTimer(0.5),
                    SceneTreeTimer.SignalName.Timeout);
            }

            if (_finished)
            {
                return;
            }

            if (TryHandleEducationRequest(
                    question,
                    ZeroAnswerOrigin.AutomatedAcceptance))
            {
                if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_QUIT") == "1")
                {
                    await ToSignal(
                        GetTree().CreateTimer(1.0),
                        SceneTreeTimer.SignalName.Timeout);
                    GetTree().Quit(0);
                }

                return;
            }

            await SubmitZeroQuestionAsync(CharacterQuestionKind.Freeform, question, recordConversation: false);
            if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_QUIT") == "1")
            {
                await ToSignal(
                    GetTree().CreateTimer(1.5),
                    SceneTreeTimer.SignalName.Timeout);
                GetTree().Quit(0);
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero auto-ask failed: {error.Message}");
            if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_QUIT") == "1")
            {
                GetTree().Quit(1);
            }
        }
    }

    /// <summary>
    /// Development-only gameplay trigger. Set <c>CAISSA_ZERO_AUTO_MOVE</c> to one or
    /// more comma-separated UCI moves (for example <c>e5d6,g1f3</c>) to exercise the
    /// player-move policy and the 3D board mirror in the real Main scene. Every move
    /// uses the same referee and commit path as a click. The first move waits for an
    /// idle dialogue channel; each later move waits for an active lesson, so a list
    /// can exercise an interruption at a new board revision.
    /// </summary>
    private async Task MaybeAutoMoveAsync()
    {
        var configured = System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_MOVE");
        if (!OS.IsDebugBuild() || string.IsNullOrWhiteSpace(configured))
        {
            return;
        }

        var moves = configured.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (moves.Length == 0)
        {
            return;
        }

        foreach (var move in moves)
        {
            if (move.Length != 4)
            {
                GD.PushWarning(
                    "CAISSA_ZERO_AUTO_MOVE needs comma-separated four-character UCI moves: " +
                    configured);
                return;
            }
        }

        try
        {
            for (var index = 0; index < moves.Length; index++)
            {
                if (!await WaitForAutoMoveAsync(first: index == 0))
                {
                    GD.Print(
                        $"zero auto-move: {moves[index]} skipped " +
                        "(game, turn or lesson is not ready)");
                    return;
                }

                if (index == 0)
                {
                    var strictHint = System.Environment.GetEnvironmentVariable(
                        "CAISSA_ZERO_STRICT_HINT") == "1";
                    var strictAsks = (System.Environment.GetEnvironmentVariable(
                            "CAISSA_ZERO_STRICT_ASK") ?? string.Empty)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (strictHint)
                    {
                        await SubmitZeroQuestionAsync(CharacterQuestionKind.Hint, string.Empty);
                    }

                    foreach (var ask in strictAsks)
                    {
                        if (string.Equals(ask, "evaluation", StringComparison.OrdinalIgnoreCase))
                        {
                            await SubmitZeroQuestionAsync(
                                CharacterQuestionKind.Evaluation,
                                string.Empty);
                        }
                        else if (string.Equals(ask, "tactics", StringComparison.OrdinalIgnoreCase))
                        {
                            await SubmitZeroQuestionAsync(CharacterQuestionKind.Tactics, string.Empty);
                        }
                        else if (string.Equals(ask, "last-move", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(ask, "last_move", StringComparison.OrdinalIgnoreCase))
                        {
                            await SubmitZeroQuestionAsync(
                                CharacterQuestionKind.LastMove,
                                string.Empty);
                        }
                        else if (string.Equals(ask, "hint", StringComparison.OrdinalIgnoreCase))
                        {
                            await SubmitZeroQuestionAsync(CharacterQuestionKind.Hint, string.Empty);
                        }
                    }
                }

                if (!TryAutoMove(moves[index]))
                {
                    return;
                }
            }

            var explicitRequest = System.Environment.GetEnvironmentVariable(
                "CAISSA_ZERO_AUTO_REQUEST");
            if (!string.IsNullOrWhiteSpace(explicitRequest))
            {
                await ToSignal(
                    GetTree().CreateTimer(2.0),
                    SceneTreeTimer.SignalName.Timeout);
                TryHandleEducationRequest(
                    explicitRequest,
                    ZeroAnswerOrigin.AutomatedAcceptance);
                if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_QUIT") == "1")
                {
                    await ToSignal(
                        GetTree().CreateTimer(2.0),
                        SceneTreeTimer.SignalName.Timeout);
                    GetTree().Quit(0);
                }

                return;
            }

            if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_QUIT") != "1")
            {
                return;
            }

            for (var i = 0; i < 40; i++)
            {
                if (!_busy && _interactions is { HasActive: false, QueueDepth: 0 })
                {
                    break;
                }

                await ToSignal(
                    GetTree().CreateTimer(0.5),
                    SceneTreeTimer.SignalName.Timeout);
            }

            await ToSignal(
                GetTree().CreateTimer(1.0),
                SceneTreeTimer.SignalName.Timeout);
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero auto-move failed: {error.Message}");
            if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_QUIT") == "1")
            {
                GetTree().Quit(1);
            }
        }
    }

    /// <summary>
    /// Wait for the referee and the scripted move's precondition. The first move
    /// needs an idle channel so the session reaction is not cut off; later moves
    /// need an active lesson, which is the interruption they exist to exercise.
    /// </summary>
    private async Task<bool> WaitForAutoMoveAsync(bool first)
    {
        for (var i = 0; i < 60; i++)
        {
            var ready = !_finished &&
                !_busy &&
                !_session.IsOver &&
                _session.WhiteToMove == _playerIsWhite &&
                (first
                    ? _interactions is { HasActive: false, QueueDepth: 0 }
                    : LessonIsActive);
            if (ready)
            {
                return true;
            }

            await ToSignal(
                GetTree().CreateTimer(0.5),
                SceneTreeTimer.SignalName.Timeout);
        }

        return false;
    }

    /// <summary>Commit one scripted UCI move through the normal player path.</summary>
    private bool TryAutoMove(string uci)
    {
        var from = (uci[1] - '1') * 8 + (uci[0] - 'a');
        var to = (uci[3] - '1') * 8 + (uci[2] - 'a');
        CapturePlayerMoveStart();
        MoveOutcome? outcome = null;
        try
        {
            outcome = _session.TryMove(from, to);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero auto-move: referee error: {error.Message}");
        }

        if (outcome is null)
        {
            GD.Print($"zero auto-move: {uci} was rejected by the referee");
            return false;
        }

        _lastPlayerMove = outcome;
        AppendMove("You", outcome);
        UpdateBoard();
        RecordUiEvent(
            "move_committed",
            detail: outcome.San,
            from: SquareName(from),
            to: SquareName(to));
        OnBoardChanged(playerMove: true, outcome);
        _ = RefreshStockfishAsync();
        GD.Print($"zero auto-move: committed {outcome.San}");
        if (_session.IsOver)
        {
            _ = FinishGameAsync();
        }
        else
        {
            _ = BotTurnAsync();
        }

        return true;
    }

    private Task RequestZeroCommentaryAsync(MoveOutcome move)
    {
        if (_interactions is null || _finished)
        {
            return Task.CompletedTask;
        }

        var prompt =
            $"React to my move {move.San} in one or two short sentences. " +
            "Do not recommend a different move.";
        var request = BuildInteractionRequest(
            DialogueTrigger.PlayerMove,
            CharacterQuestionKind.None,
            move.San,
            prompt,
            significant: true,
            requireRevision: true) with
        {
            ProviderPreference = _zeroDialogueMode == "local" && !_llmReady
                ? DialogueProviderPreference.Scripted
                : DialogueProviderPreference.Default,
        };
        return _interactions.RequestAsync(request);
    }

    private Task RequestZeroMatchCompletionAsync(GameResult result)
    {
        if (_interactions is null)
        {
            return Task.CompletedTask;
        }

        var prompt =
            $"The game ended {result.ResultText} by {result.Termination}. " +
            "Give one short closing line.";
        var request = BuildInteractionRequest(
            DialogueTrigger.MatchCompletion,
            CharacterQuestionKind.None,
            result.ResultText,
            prompt,
            significant: false,
            requireRevision: false) with
        {
            ProviderPreference = _zeroDialogueMode == "local" && !_llmReady
                ? DialogueProviderPreference.Scripted
                : DialogueProviderPreference.Default,
        };
        return _interactions.RequestAsync(request);
    }

    private Task RequestZeroInactivityAsync()
    {
        if (_interactions is null || _finished || _session is null)
        {
            return Task.CompletedTask;
        }

        var prompt =
            "The player has been quiet. Offer one short optional observation about the position.";
        var request = BuildInteractionRequest(
            DialogueTrigger.Inactivity,
            CharacterQuestionKind.None,
            string.Empty,
            prompt,
            significant: false,
            requireRevision: true);
        return _interactions.RequestAsync(request);
    }

    /// <summary>
    /// The player interaction interface. Free-form text is a direct question;
    /// evaluation, hint, last-move and progress are explicit assistance requests.
    /// </summary>
    private async Task SubmitZeroQuestionAsync(
        CharacterQuestionKind kind,
        string text,
        bool recordConversation = true,
        ZeroAssistanceLevel? assistanceOverride = null)
    {
        if (_interactions is null)
        {
            AppendZeroNotice("Zero is unavailable in this build.");
            return;
        }

        if (_zeroBusy)
        {
            AppendZeroNotice("Zero is still answering. Wait for the current line or start a new game.");
            return;
        }

        if (_strictAssessmentOrCompetitive &&
            kind is CharacterQuestionKind.Hint or
                CharacterQuestionKind.Evaluation or
                CharacterQuestionKind.Tactics or
                CharacterQuestionKind.LastMove)
        {
            // Hints, evaluations, tactics and last-move explanations expose current or
            // adjacent position assistance. Strict assessment withholds them until
            // the referee records the player's decision; this is not a pacing choice.
            var assistance = kind switch
            {
                CharacterQuestionKind.Hint => "hint",
                CharacterQuestionKind.Evaluation => "evaluation",
                CharacterQuestionKind.Tactics => "tactics",
                _ => "last-move",
            };
            GD.Print($"strict-assessment: {assistance} suppressed reason=decision-uncommitted");
            AppendZeroNotice(kind == CharacterQuestionKind.Hint
                ? "Strict assessment is active. The current move stays hidden until you commit a decision."
                : "Strict assessment is active. Position-specific help stays hidden until you commit a decision.");
            return;
        }

        var question = (text ?? string.Empty).Trim();
        _stageView?.SetCameraPov(StagePov.SeatedTrainer);
        var typedQuestion = kind == CharacterQuestionKind.Freeform || question.Length > 0;
        if (typedQuestion)
        {
            if (question.Length == 0)
            {
                return;
            }

            if (question.Length > 280)
            {
                question = question[..280];
            }

            _zeroInput.Text = string.Empty;
            AppendZeroLine("You", question);
        }
        else
        {
            AppendZeroLine("You", QuestionLabel(kind));
        }

        // Debug and automated questions must not satisfy the real player's
        // narrative tasks or alter their persisted conversation counters.
        if (recordConversation) TrackNarrativeRequest(kind, question);
        RecordUiEvent("chat_submitted", detail: kind.ToString());
        MarkPlayerActivity();

        // This newly authored beat is text-only until the owner approves voice.
        var nickname = kind == CharacterQuestionKind.Freeform && recordConversation && _narrative is not null
            ? ZeroNarrativeMoments.NicknameOriginAnswer(question, _narrative.Disclosure.AudibleFacts)
            : null;
        if (nickname is not null)
        {
            RememberPlayerText(_matchId, question, nickname);
            AppendZeroLine("Zero", nickname);
            try { _storyBeats?.RecordDelivered("p03_nickname_origin"); }
            catch (Exception error) { GD.PushWarning($"Zero could not save nickname beat: {error.Message}"); }
            UpdateZeroPhaseLabel();
            return;
        }

        SetZeroBusy(true);
        var generation = _generation;
        if (kind == CharacterQuestionKind.Hint)
        {
            if (_session.IsOver || _session.WhiteToMove != _playerIsWhite)
            {
                SetZeroBusy(false);
                AppendZeroNotice("I can give a hint when it is your turn in an active game.");
                return;
            }
            var waited = await WaitForHintAnalysisAsync(generation);
            if (generation != _generation || !IsInsideTree()) return;
            if (!waited)
            {
                SetZeroBusy(false);
                AppendZeroNotice("I couldn't get a current hint. If the board changed, ask again; otherwise check that Stockfish is available.");
                TryCommitPendingBotMove();
                return;
            }
        }
        if (kind is CharacterQuestionKind.Hint or CharacterQuestionKind.Evaluation or CharacterQuestionKind.Tactics or CharacterQuestionKind.LastMove)
        {
            _assistanceUsedThisGame = true;
            var level = assistanceOverride ?? AssistanceFor(kind);
            if (level > _assistanceLevelThisGame) _assistanceLevelThisGame = level;
        }
        var prompt = BuildLlmPrompt(kind, question);
        var trigger = kind == CharacterQuestionKind.Freeform
            ? DialogueTrigger.DirectQuestion
            : DialogueTrigger.AssistanceRequest;
        var request = BuildInteractionRequest(
            trigger,
            kind,
            question,
            prompt,
            significant: false,
            requireRevision: kind is CharacterQuestionKind.Hint or CharacterQuestionKind.Evaluation or CharacterQuestionKind.Tactics,
            assistanceOverride: assistanceOverride);

        if (typedQuestion && recordConversation)
            RememberPlayerText(request.SessionId, question, deferSemanticRefresh: true);
        var result = await _interactions.RequestAsync(request);
        if (generation != _generation || !IsInsideTree()) return;
        if (typedQuestion && recordConversation && result.Completed && result.Speech is not null)
        {
            RememberPlayerText(request.SessionId, question, result.Speech);
        }
        else if (typedQuestion && recordConversation) _semanticMemory?.QueueRefresh();
        SetZeroBusy(false);
        TryCommitPendingBotMove();
        if (!result.Completed && result.Phase == InteractionPhase.Failed)
        {
            AppendZeroNotice(
                "Zero could not answer just now. Ask again in a moment.");
        }

        UpdateZeroPhaseLabel();
    }

    private void TrackNarrativeRequest(CharacterQuestionKind kind, string text)
    {
        if (_narrative is null)
        {
            return;
        }

        var before = _narrative.Disclosure;
        var reflection = before.TaskAvailable &&
            before.Task is { Kind: ZeroDisclosureTaskKind.Reflection } &&
            ZeroChatIntentClassifier.LooksLikeReflection(text);
        var intent = kind == CharacterQuestionKind.Freeform
            ? ZeroChatIntentClassifier.Classify(text)
            : ZeroChatIntent.Other;
        ZeroNarrativeSnapshot? tracking = null;
        try
        {
            tracking = _narrative.RecordChatRequest(intent, reflection);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero interaction tracking failed: {error.Message}");
            AppendZeroNotice("Zero could not record that request, but can still answer.");
            return;
        }

        if (tracking?.TaskAdvanced != true)
        {
            UpdateZeroPhaseLabel();
            return;
        }

        if (tracking.Disclosure is { } unlocked && ZeroNarrativeMoments.AfterDisclosure(unlocked) is { } beat)
        {
            AppendZeroLine("Zero", beat);
        }
        DeliverPendingStoryBeat();

        if (tracking.FinalAssessment is { } assessment)
        {
            AppendZeroNotice(
                $"Final assessment — skill {assessment.SkillLabel}, " +
                $"growth {assessment.GrowthLabel}.");
            AppendZeroNotice(assessment.ReportToCoty);
        }
        else
        {
            var next = tracking.Disclosure?.Task;
            AppendZeroNotice(next is null
                ? "Task complete. All training tasks are finished."
                : $"Task complete. Next: {next.Title} — {next.Instruction}");
        }

        UpdateZeroPhaseLabel();
    }

    private static string QuestionLabel(CharacterQuestionKind kind) => kind switch
    {
        CharacterQuestionKind.Evaluation => "How is this position going?",
        CharacterQuestionKind.Tactics => "What tactics can you verify here?",
        CharacterQuestionKind.Hint => "Give me a hint.",
        CharacterQuestionKind.LastMove => "Explain my last move.",
        CharacterQuestionKind.Performance => "How am I doing?",
        _ => "Question",
    };

    private string BuildLlmPrompt(CharacterQuestionKind kind, string text) => kind switch
    {
        CharacterQuestionKind.Freeform => text,
        CharacterQuestionKind.Evaluation or CharacterQuestionKind.Tactics => QuestionLabel(kind),
        CharacterQuestionKind.Hint =>
            "State the supplied engine hint exactly. Do not invent a different move.",
        CharacterQuestionKind.LastMove => _lastPlayerMove is { } move
            ? $"Explain my last move {move.San} using only the supplied facts."
            : "I have not moved yet. Tell me what you can observe.",
        CharacterQuestionKind.Performance =>
            "Assess my performance using only the supplied completed-game facts. " +
            "If the evidence is insufficient, say so.",
        _ => text,
    };

    private CharacterDialogueRequest BuildInteractionRequest(
        DialogueTrigger trigger,
        CharacterQuestionKind kind,
        string playerText,
        string llmPrompt,
        bool significant,
        bool requireRevision,
        ZeroAssistanceLevel? assistanceOverride = null)
    {
        var lengthTarget = ResponseWordTarget(trigger);
        var scriptedClaim = kind is CharacterQuestionKind.Hint or
            CharacterQuestionKind.Evaluation or CharacterQuestionKind.Tactics;
        var boundedPrompt = WithLengthTarget(llmPrompt, lengthTarget);
        _activeAssistanceLevel = assistanceOverride ?? AssistanceFor(kind);
        var facts = BuildDialogueFacts(kind, boundedPrompt);
        var poses = AvailablePoseOptions();
        var allowedPoseIds = poses
            .Select(pose => pose.PoseId)
            .ToHashSet(StringComparer.Ordinal);
        var registry = _stageView?.Projection?.Registry;
        var allowedEmotions = registry is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : registry.EmotionTags.ToHashSet(StringComparer.Ordinal);
        var allowedIntents = registry is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : registry.IntentTags.ToHashSet(StringComparer.Ordinal);

        return new CharacterDialogueRequest(
            InteractionId: string.Empty,
            CharacterId: "zero",
            SessionId: _matchId,
            Trigger: trigger,
            QuestionKind: kind,
            Significant: significant,
            PlayerQuestion: playerText,
            LlmPrompt: boundedPrompt,
            BoardStateRevision: _boardRevision,
            Facts: facts,
            AllowedPoseIds: allowedPoseIds,
            AllowedEmotionTags: allowedEmotions,
            AllowedIntentTags: allowedIntents,
            ProviderPreference: scriptedClaim
                ? DialogueProviderPreference.Scripted
                : DialogueProviderPreference.Default,
            RequireCurrentRevision: requireRevision,
            VoiceId: "zero",
            ProviderContext: _narrative is null || scriptedClaim
                ? null
                : BuildZeroChatRequest(
                    kind == CharacterQuestionKind.Freeform ? playerText : boundedPrompt,
                    facts.Evidence,
                    ZeroAssistanceLevel.None),
            MaxSpeechWords: lengthTarget,
            AssistanceLevel: _activeAssistanceLevel);
    }

    private static int ResponseWordTarget(DialogueTrigger trigger) => trigger switch
    {
        DialogueTrigger.SessionStart => 24,
        DialogueTrigger.PlayerMove => 18,
        DialogueTrigger.DirectQuestion => 45,
        DialogueTrigger.AssistanceRequest => 35,
        DialogueTrigger.MatchCompletion => 24,
        DialogueTrigger.Inactivity => 20,
        _ => 30,
    };

    private static string WithLengthTarget(string prompt, int words)
    {
        var suffix = $" Keep the spoken reply under {words} words.";
        var text = (prompt ?? string.Empty).Trim();
        return text.Length + suffix.Length <= 280 ? text + suffix : text;
    }

    private CharacterDialogueFacts BuildDialogueFacts(
        CharacterQuestionKind kind,
        string prompt)
    {
        var over = _finished || _session.IsOver;
        var result = over ? _session.Result(_playerIsWhite) : null;
        var phase = over
            ? "finished"
            : _session.Ply < 16
                ? "opening"
                : _session.Ply > 60 ? "endgame" : "middlegame";
        // A last-move explanation is always the player's move. On the first
        // player turn the bot may already have moved, and calling that move
        // "yours" would be a false referee fact.
        var last = kind == CharacterQuestionKind.LastMove
            ? _lastPlayerMove?.San
            : (_lastPlayerMove ?? _lastBotMove)?.San;
        return new CharacterDialogueFacts(
            "Zero",
            _bot.Label,
            phase,
            _session.Ply,
            _lastPlayerMove?.San,
            _lastBotMove?.San,
            last,
            _session.MaterialBalance(_playerIsWhite),
            _session.InCheck(_playerIsWhite),
            _session.InCheck(!_playerIsWhite),
            result?.ResultText,
            result?.Termination,
            result?.PlayerWon,
            ZeroTeachingPolicy.AllowsEvaluationNumber(_activeAssistanceLevel)
                ? BuildEvaluationSummary()
                : null,
            kind == CharacterQuestionKind.Hint && ZeroTeachingPolicy.AllowsDirectionalHint(_activeAssistanceLevel)
                ? BuildHintSummary()
                : null,
            BuildPerformanceSummary(),
            _narrative?.Progress.Focus,
            ZeroGreeting(),
            kind == CharacterQuestionKind.Freeform ? prompt : QuestionLabel(kind),
            _session.LegalSanMoves,
            BuildDialogueEvidence(kind),
            Tactics: kind == CharacterQuestionKind.Tactics && !over &&
                ZeroTeachingPolicy.AllowsTacticName(_activeAssistanceLevel)
                    ? ZeroPositionSpeech.Tactics(CurrentObservations(), _matchId, _session.Fen, _session.Ply)
                    : null);
    }

    /// <summary>
    /// Deterministic evaluation facts. Only a Stockfish analysis for the current
    /// ply is used; a stale or absent analysis is reported as unavailable.
    /// </summary>
    private string? BuildEvaluationSummary() =>
        _finished || _session.IsOver
            ? null
            : ZeroPositionSpeech.Evaluation(_lastStockfishAnalysis, _session.Fen, _session.Ply);

    /// <summary>
    /// Deterministic hint facts. The hint is a Stockfish candidate for the
    /// current ply, never a model invention. The production hint interaction is
    /// scripted so the no-model-move contract is preserved.
    /// </summary>
    private string? BuildHintSummary() =>
        ZeroPositionSpeech.Hint(_lastStockfishAnalysis, _session,
            ZeroTeachingPolicy.AllowsLegalMove(_activeAssistanceLevel));

    /// <summary>Wait for the pending current-board search, returning false on timeout, failure, or board change.</summary>
    private async Task<bool> WaitForHintAnalysisAsync(int generation)
    {
        var session = _session;
        var fen = session.Fen;
        var ply = session.Ply;
        bool Current() => IsInsideTree() && generation == _generation && ReferenceEquals(_session, session) &&
            session.Ply == ply && string.Equals(session.Fen, fen, StringComparison.Ordinal);
        bool Ready() => ZeroPositionSpeech.Hint(_lastStockfishAnalysis, session, specificMove: false) is not null;
        if (Current() && Ready()) return true;
        if (_stockfishUnavailable || !Current()) return false;
        AppendZeroNotice("Let me check the position for a moment…");
        var pending = _stockfishRefreshTask;
        if (pending is null || pending.IsCompleted) pending = RefreshStockfishAsync();
        var deadline = Time.GetTicksMsec() + 20000UL;
        while (Current() && Time.GetTicksMsec() < deadline)
        {
            if (Ready()) return true;
            if (pending.IsCompleted)
            {
                // The result is applied with CallDeferred; allow a few frames for delivery.
                for (var frame = 0; frame < 3 && Current(); frame++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (Ready()) return true;
                }
                return false;
            }
            await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
        }
        return false;
    }

    /// <summary>
    /// Performance facts from the game-owned ledger. Missing evidence produces
    /// null, which the scripted provider reports honestly instead of inventing a
    /// grade.
    /// </summary>
    private string? BuildPerformanceSummary()
    {
        if (_session is null)
        {
            return null;
        }

        var assessment = BuildPlayerAssessment();
        var assessmentText = assessment.ToSummaryText();
        if (_narrative is null)
        {
            return assessmentText;
        }

        var progress = _narrative.Progress;
        if (progress.GamesCompleted <= 0)
        {
            return assessmentText + " No earlier completed games are recorded yet.";
        }

        var record =
            $"{progress.GamesCompleted}/{progress.TotalGames} completed games, " +
            $"{progress.Wins} wins, {progress.Draws} draws, {progress.Losses} losses";
        if (_lastRatingSnapshot is not { } snapshot)
        {
            return assessmentText + $" Earlier training record: {record}; no rated snapshot yet.";
        }

        return assessmentText + $" Earlier training record: {record}; the in-game sample has " +
            $"{snapshot.RatedGames} game(s) and is " +
            $"{(snapshot.Provisional ? "provisional" : "established")}.";
    }

    /// <summary>Pose ids and intents exposed to the model, filtered by the loaded projection.</summary>
    private IReadOnlyList<ZeroPoseOption> AvailablePoseOptions()
    {
        var registry = _stageView?.Projection?.Registry;
        var loadedIds = registry?.Poses
            .Select(pose => pose.PoseId)
            .ToHashSet(StringComparer.Ordinal);
        var options = _zeroPoses
            .Where(pose => loadedIds is null || loadedIds.Contains(pose.PoseId))
            .Select(pose => new ZeroPoseOption(pose.PoseId, pose.Intent))
            .ToList();
        if (options.Count == 0 && registry is not null)
        {
            options.AddRange(registry.Poses.Select(
                pose => new ZeroPoseOption(pose.PoseId, "registered pose")));
        }

        return options;
    }

    /// <summary>Player-level stats for the Observation, or null when the ledger is inconsistent.</summary>
    private ZeroPlayerStats? BuildZeroPlayerStats()
    {
        if (_narrative is null)
        {
            return null;
        }

        var progress = _narrative.Progress;
        if (progress.GamesCompleted != progress.Wins + progress.Draws + progress.Losses)
        {
            return null;
        }

        var snapshot = _lastRatingSnapshot;
        return new ZeroPlayerStats(
            _catalog.PoolId,
            snapshot?.Scale ?? "in-game",
            snapshot?.RatedGames ?? 0,
            progress.GamesCompleted,
            progress.Wins,
            progress.Draws,
            progress.Losses,
            snapshot?.Rating,
            snapshot?.RatingDeviation,
            snapshot?.Interval95 ?? Array.Empty<double>(),
            snapshot?.Provisional ?? true,
            null,
            Array.Empty<ZeroOpeningStat>(),
            "ZeroNarrativeBackend+RatingClient");
    }

    private ZeroChatRequest BuildZeroChatRequest(
        string question,
        IReadOnlyList<ZeroEvidenceFact>? evidence = null,
        ZeroAssistanceLevel assistanceLevel = ZeroAssistanceLevel.None)
    {
        if (_narrative is null)
        {
            throw new InvalidOperationException("narrative backend is unavailable");
        }

        var canon = _narrative.Compilation.Canon;
        var observation = BuildZeroObservation(canon, question, assistanceLevel);
        return new ZeroChatRequest(
            TrimTo280(question),
            canon,
            BuildZeroChatBoardFacts(),
            _narrative.Progress,
            _narrative.Disclosure,
            _narrative.FinalAssessment,
            observation,
            evidence,
            assistanceLevel,
            ConversationIndex()?.Search(TrimTo280(question)),
            ConversationIndex()?.Candidates(TrimTo280(question)),
            _chessKnowledge?.Search(TrimTo280(question)),
            LoadRecentDialogue(question),
            _journal.Entries.Select(entry => entry.Title).ToArray(),
            CurrentJournalContext());
    }

    private IReadOnlyList<ZeroDialogueEntry> LoadRecentDialogue(string currentQuestion)
    {
        try
        {
            return ZeroDialogueHistory.ReadRecent(
                ProjectSettings.GlobalizePath("user://zero/dialogue-transcript.jsonl"),
                _matchId, TrimTo280(currentQuestion), includePriorGames: true);
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Recent dialogue unavailable: {error.Message}");
            return Array.Empty<ZeroDialogueEntry>();
        }
    }

    private static string TrimTo280(string value)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length <= 280 ? text : text[..280];
    }

    /// <summary>Called by the presentation query so diagnostics show the transaction phase.</summary>
    private string InteractionStatusSuffix()
    {
        if (_interactions is null)
        {
            return string.Empty;
        }

        var active = _interactions.ActiveSnapshot;
        if (active is not null)
        {
            return active.Phase switch
            {
                InteractionPhase.Queued => " · waiting",
                InteractionPhase.Generating => " · thinking",
                InteractionPhase.PreparingVoice => " · preparing voice",
                InteractionPhase.Playing => " · speaking",
                InteractionPhase.Settling => " · settling",
                _ => string.Empty,
            };
        }

        return _interactions.QueueDepth > 0 ? " · waiting to speak" : string.Empty;
    }

    private void OnZeroResponseReady(CharacterInteractionNotice notice)
    {
        if (notice.Trigger is DialogueTrigger.DirectQuestion or DialogueTrigger.AssistanceRequest or DialogueTrigger.AuthoredSequence)
            _stageView?.SetCameraPov(StagePov.SeatedTrainer);
        RememberLessonExposure(notice);
        if (_assistanceJournal is not null &&
            _session is not null &&
            notice.AssistanceLevel != ZeroAssistanceLevel.None)
        {
            try
            {
                var channel = notice.DialogueProvider.StartsWith(
                    "authored",
                    StringComparison.Ordinal)
                    ? ZeroAssistanceChannel.Authored
                    : notice.DialogueProvider == "scripted"
                        ? ZeroAssistanceChannel.Scripted
                        : ZeroAssistanceChannel.Model;
                _assistanceJournal.Expose(
                    $"assist-{notice.InteractionId}",
                    _matchId,
                    _session.Ply,
                    notice.AssistanceLevel,
                    channel,
                    interactionId: notice.InteractionId,
                    decisionId: $"ply-{_session.Ply}");
            }
            catch (Exception error)
            {
                GD.PushWarning($"zero assistance journal write failed: {error.Message}");
            }
        }

        if (notice.AssistanceLevel != ZeroAssistanceLevel.None) SaveActiveMatch();

        if (notice.Trigger is DialogueTrigger.DirectQuestion or DialogueTrigger.AssistanceRequest)
        {
            SetZeroBusy(false);
        }

        var speech = StripTags(notice.Speech).Replace('\n', ' ').Replace('\r', ' ');
        GD.Print(
            $"zero interaction: {notice.InteractionId} trigger={notice.Trigger} " +
            $"provider={notice.DialogueProvider} from_model={notice.FromModel} " +
            $"pose={notice.PoseId ?? "fallback"} cue={notice.Cue.Emotion}/{notice.Cue.Intent} " +
            $"speech=\"{speech}\"");
        UpdateZeroPhaseLabel();
        TryCommitPendingBotMove();
    }

    private void OnZeroInteractionFinished(CharacterInteractionResult result)
    {
        CompletePendingLesson(result);
        RecordJournalDelivery(result);
        RecordPrologueOpeningDelivery(result);
        // The channel is idle again: a lesson that was queued behind commentary
        // must be retried here, or it stays pending until another board change.
        _ = TryPlayPendingConceptIntroductionAsync();
        if (result.Phase == InteractionPhase.Failed)
        {
            AppendZeroNotice("Zero could not answer just now. Ask again in a moment.");
        }
        else if (result.Phase == InteractionPhase.Cancelled &&
            result.Trigger is DialogueTrigger.DirectQuestion or DialogueTrigger.AssistanceRequest)
        {
            AppendZeroNotice(
                result.CancelledReason == "new-session"
                    ? "The previous answer was discarded because a new game started."
                    : "That answer was interrupted because the game moved on.");
        }

        if (result.Trigger is DialogueTrigger.DirectQuestion or DialogueTrigger.AssistanceRequest)
        {
            SetZeroBusy(false);
            // A question may interrupt the first meeting. When that answer is
            // finished, continue the remaining authored beats rather than
            // silently dropping the introduction.
            if (_introSession is { IsResumable: true })
            {
                _ = ResumeZeroIntroductionAsync();
            }
        }

        UpdateZeroPhaseLabel();
        Callable.From(TryCommitPendingBotMove).CallDeferred();
    }

    private void SetZeroBusy(bool busy)
    {
        _zeroBusy = busy;
        if (_zeroSend is not null)
        {
            _zeroSend.Text = busy ? "…" : "Ask";
            _zeroSend.Disabled = busy ||
                (!LessonAwaitingAnswer &&
                    _lessonState?.Node != ZeroLessonNode.ExerciseAwaiting &&
                    (_narrative is null || _zeroChat is null));
        }

        if (_zeroInput is not null)
        {
            _zeroInput.Editable = !busy &&
                (LessonAwaitingAnswer || (_narrative is not null && _zeroChat is not null));
        }
    }

    /// <summary>Remember the rating snapshot for the bounded performance facts.</summary>
    private void RememberRatingSnapshot(RatingSnapshot snapshot) =>
        _lastRatingSnapshot = snapshot;

    /// <summary>Optional inactivity commentary; disabled unless explicitly enabled.</summary>
    public override void _Process(double delta)
    {
        _ = PumpPendingStoryBeatAsync();
        UpdateDialogueOverlay(delta);
        UpdateEducationControls();
        TickEducationDebug();
        TickLessonContinuation();
        TickCurriculum();
        TickEducationAutopilot();

        if (_dialoguePolicy is not { InactivityEnabled: true } ||
            _interactions is null ||
            _session is null ||
            _finished ||
            _interactions.HasActive ||
            _interactions.QueueDepth > 0)
        {
            return;
        }

        var now = (long)Time.GetTicksMsec();
        if (now - _lastPlayerActivityMs < _dialoguePolicy.InactivityIdleMs)
        {
            return;
        }

        if (_lastInactivityRequestMs != 0 &&
            now - _lastInactivityRequestMs < _dialoguePolicy.InactivityCooldownMs)
        {
            return;
        }

        _lastInactivityRequestMs = now;
        _ = RequestZeroInactivityAsync();
    }

    /// <summary>Release coordinator audio and pending transactions before scene teardown.</summary>
    private void ShutdownInteractionSystem()
    {
        _interactions?.Shutdown();
        _interactions = null;
    }
}
