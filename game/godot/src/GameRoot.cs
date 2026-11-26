using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Caissa.Core.Archive;
using Caissa.Core.Chess;
using Caissa.Core.Dialogue;
using Caissa.Core.Engines;
using Caissa.Core.Rating;
using Caissa.Core.Speech;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame;

/// <summary>
/// The playable table: a legal C# referee, a Caissa UCI opponent, a local LLM for
/// character lines, Chatterbox Turbo for voice and the Python rating ledger for
/// the player's in-game rating.
/// </summary>
/// <remarks>
/// All game state is touched on the Godot main thread. Background work (UCI, HTTP,
/// Python) resumes through <see cref="Callable.CallDeferred"/>, and a generation
/// counter discards replies that belong to an abandoned game.
/// </remarks>
public partial class GameRoot : Control
{
    private const int SquareSize = 66;
    private const string Gold = "#d8b36a";
    private const string Ink = "#e8dcc8";
    private const string Muted = "#9a8c7a";
    private const string Panel = "#1c1815";
    private const string Background = "#12100e";
    private const int MaxUiEvents = 64;
    private const int StockfishAnalysisNodes = 20_000;

    private readonly Button[] _squares = new Button[64];
    private readonly HashSet<int> _targets = new();
    private readonly List<ZeroUiEvent> _uiEvents = new();
    private readonly Dictionary<string, int> _uiEventCounts = new(StringComparer.Ordinal);
    private readonly Stopwatch _uiClock = new();
    private readonly SemaphoreSlim _stockfishStartGate = new(1, 1);

    private GameCatalog _catalog = null!;
    private GameSession _session = null!;
    private BotPreset _bot = null!;
    private UciEngine? _engine;
    private UciEngine? _stockfish;
    private DialogueClient? _dialogue;
    private ZeroChatClient? _zeroChat;
    private LocalLlmServer? _llmServer;
    private TtsClient? _tts;
    private RatingClient? _rating;
    private ZeroNarrativeBackend? _narrative;
    private AudioStreamPlayer _voice = null!;

    private GridContainer _boardGrid = null!;
    private Label _status = null!;
    private Label _ratingLabel = null!;
    private Label _servicesLabel = null!;
    private RichTextLabel _log = null!;
    private RichTextLabel _zeroLog = null!;
    private LineEdit _zeroInput = null!;
    private Button _zeroSend = null!;
    private Label _zeroPhaseLabel = null!;
    private Label _zeroTaskLabel = null!;
    private OptionButton _opponentPicker = null!;
    private CheckButton _voiceToggle = null!;
    private Button _resignButton = null!;

    private int? _selected;
    private bool _busy;
    private bool _finished;
    private bool _playerIsWhite = true;
    private int _generation;
    private string _matchId = string.Empty;
    private MoveOutcome? _lastPlayerMove;
    private MoveOutcome? _lastBotMove;
    private bool _llmReady;
    private bool _ttsReady;
    private bool _llmSmoke;
    private bool _llmRestartSmoke;
    private bool _zeroBusy;
    private int _zeroRequest;
    private int _uiSequence;
    private int _stockfishRequest;
    private bool _stockfishUnavailable;
    private ZeroAnalysisFacts? _lastStockfishAnalysis;

    public override void _Ready()
    {
        try
        {
            var configuredCatalog = System.Environment.GetEnvironmentVariable("CAISSA_BOT_CONFIG");
            var catalogPath = string.IsNullOrWhiteSpace(configuredCatalog)
                ? EngineLocator.BotConfig
                : Path.GetFullPath(configuredCatalog);
            _catalog = BotCatalog.Load(catalogPath);
            GD.Print($"caissa layout: root={EngineLocator.RepositoryRoot} config={catalogPath}");
        }
        catch (Exception error)
        {
            ShowFatal("Could not load config/game-bots.json", error.Message);
            return;
        }

        _bot = _catalog.Bots[0];
        _llmSmoke = System.Environment.GetEnvironmentVariable("CAISSA_LLM_SMOKE") == "1";
        _llmRestartSmoke = _llmSmoke &&
            System.Environment.GetEnvironmentVariable("CAISSA_LLM_RESTART_SMOKE") == "1";
        var configuredLlmUrl = System.Environment.GetEnvironmentVariable("CAISSA_LLM_URL");
        var llmUrl = _llmSmoke
            ? $"http://127.0.0.1:{SmokePort()}"
            : configuredLlmUrl ?? _catalog.Services.LlmUrl;
        var ttsUrl = System.Environment.GetEnvironmentVariable("CAISSA_TTS_URL")
            ?? _catalog.Services.TtsUrl;
        ConfigureLlmSupervisor(llmUrl, configuredLlmUrl);
        _dialogue = new DialogueClient(new LlmOptions(llmUrl, _catalog.Services.LlmModel));
        _zeroChat = new ZeroChatClient(new LlmOptions(
            llmUrl,
            _catalog.Services.LlmModel,
            MaxTokens: 140,
            Temperature: 0.6,
            TimeoutSeconds: 30));
        _tts = new TtsClient(ttsUrl);
        _rating = new RatingClient(
            EngineLocator.VenvPython,
            EngineLocator.RatingDatabase,
            EngineLocator.RepositoryRoot,
            _catalog.PoolId);
        _narrative = TryCreateNarrativeBackend();

        if (_llmSmoke)
        {
            _ = RunLlmSmokeAsync();
            return;
        }

        BuildUi();
        _voice = new AudioStreamPlayer();
        AddChild(_voice);
        StartNewGame();
    }

    public override void _ExitTree()
    {
        _dialogue?.Dispose();
        _zeroChat?.Dispose();
        _tts?.Dispose();
        _llmServer?.Dispose();
        _llmServer = null;
        if (_engine is not null)
        {
            _ = _engine.DisposeAsync().AsTask();
            _engine = null;
        }

        if (_stockfish is not null)
        {
            _ = _stockfish.DisposeAsync().AsTask();
            _stockfish = null;
        }
    }

    private static int SmokePort()
    {
        var configured = System.Environment.GetEnvironmentVariable("CAISSA_LLM_SMOKE_PORT");
        return int.TryParse(configured, out var port) && port is > 0 and <= 65535 ? port : 18080;
    }

    private void ConfigureLlmSupervisor(string llmUrl, string? configuredUrl)
    {
        // An explicit CAISSA_LLM_URL means the developer owns the service. The
        // normal catalog URL is allowed to start the bundled runtime.
        if (!_llmSmoke && !string.IsNullOrWhiteSpace(configuredUrl))
        {
            return;
        }

        if (!Uri.TryCreate(llmUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp ||
            !uri.IsLoopback)
        {
            return;
        }

        var root = EngineLocator.RepositoryRoot;
        var model = ResolveConfiguredPath("CAISSA_LLM_MODEL")
            ?? FirstExisting(
                Path.Combine(root, "models", "qwen3.5-4b-q4_k_m.gguf"),
                Path.Combine(root, "models", "Qwen3.5-4B-Q4_K_M.gguf"));
        var gpu = ResolveConfiguredPath("CAISSA_LLAMA_SERVER")
            ?? FirstExisting(
                Path.Combine(root, "llama", "llama-server.exe"),
                Path.Combine(root, "tools", "llama.cpp", "llama-server.exe"));
        var cpu = ResolveConfiguredPath("CAISSA_LLAMA_CPU_SERVER")
            ?? FirstExisting(
                Path.Combine(root, "llama", "cpu", "llama-server.exe"),
                Path.Combine(root, "tools", "llama.cpp", "cpu", "llama-server.exe"));
        if (gpu is null && cpu is null)
        {
            return;
        }

        if (model is null)
        {
            GD.PushWarning("llm supervisor: bundled GGUF not found; using authored fallback lines");
            return;
        }

        var requestedBackend = System.Environment.GetEnvironmentVariable("CAISSA_LLAMA_BACKEND")
            ?? "auto";
        try
        {
            _llmServer = new LocalLlmServer(new LocalLlmServerOptions
            {
                BaseUrl = llmUrl,
                ModelPath = model,
                GpuServerPath = gpu,
                CpuServerPath = cpu,
                ForceStart = _llmSmoke,
                Backend = requestedBackend,
                LogPath = ResolveConfiguredPath("CAISSA_LLM_LOG"),
            });
            GD.Print(
                $"llm supervisor: requested_backend={requestedBackend} model={model} url={llmUrl}");
        }
        catch (Exception error)
        {
            GD.PushWarning($"llm supervisor unavailable: {error.Message}");
        }
    }

    private static string? ResolveConfiguredPath(string variable)
    {
        var configured = System.Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(configured) ? null : Path.GetFullPath(configured);
    }

    private static string? FirstExisting(params string[] paths) =>
        paths.FirstOrDefault(File.Exists);

    private async Task EnsureLlmStartedAsync(CancellationToken cancellationToken = default)
    {
        if (_llmServer is null)
        {
            return;
        }

        try
        {
            var start = await _llmServer.EnsureStartedAsync(cancellationToken);
            GD.Print(
                $"llm: backend={start.Backend} owned={start.Owned} pid={start.ProcessId?.ToString() ?? "external"}");
        }
        catch (Exception error)
        {
            GD.PushWarning($"llm supervisor: {error.Message}");
        }
    }

    private async Task RunLlmSmokeAsync()
    {
        var exitCode = 1;
        var pid = string.Empty;
        try
        {
            if (_llmServer is null)
            {
                throw new InvalidOperationException(
                    "no bundled llama.cpp runtime/model was found beside the game");
            }

            var start = await _llmServer.EnsureStartedAsync();
            pid = start.ProcessId?.ToString() ?? "external";
            GD.Print(
                $"llm-smoke: start backend={start.Backend} pid={pid} owned={start.Owned} url={start.BaseUrl}");
            if (!start.Owned)
            {
                throw new InvalidOperationException("smoke run reused an external LLM service");
            }

            var line = await _dialogue!.GenerateAsync(SmokeFacts());
            GD.Print(
                $"llm-smoke: dialogue from_model={line.FromModel} source={line.Source} speech={line.Speech}");
            if (!line.FromModel)
            {
                throw new InvalidOperationException($"model returned fallback ({line.Source})");
            }

            if (_llmRestartSmoke)
            {
                var oldPid = start.ProcessId
                    ?? throw new InvalidOperationException("smoke child has no PID");
                pid = (await RestartSmokeAsync(oldPid)).ToString();
            }

            var stopped = await _llmServer.StopAsync();
            GD.Print($"llm-smoke: child_stopped={(stopped ? "true" : "false")} pid={pid}");
            if (!stopped)
            {
                throw new InvalidOperationException("owned llama.cpp child did not stop");
            }

            exitCode = 0;
        }
        catch (Exception error)
        {
            GD.PrintErr($"llm-smoke: error={error.Message}");
            var stopped = false;
            try
            {
                if (_llmServer is not null)
                {
                    stopped = await _llmServer.StopAsync();
                }
            }
            catch (Exception stopError)
            {
                GD.PrintErr($"llm-smoke: stop_error={stopError.Message}");
            }

            GD.Print($"llm-smoke: child_stopped={(stopped ? "true" : "false")} pid={pid}");
        }
        finally
        {
            Callable.From(() => GetTree().Quit(exitCode)).CallDeferred();
        }
    }

    private async Task<int> RestartSmokeAsync(int oldPid)
    {
        if (_llmServer is null || _dialogue is null)
        {
            throw new InvalidOperationException("restart smoke requires the owned LLM supervisor");
        }

        using (var oldChild = Process.GetProcessById(oldPid))
        {
            oldChild.Kill(entireProcessTree: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await oldChild.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                throw new InvalidOperationException($"killed child {oldPid} did not exit");
            }
        }

        var port = SmokePort();
        var portClosed = await WaitForPortClosedAsync(port, TimeSpan.FromSeconds(10));
        GD.Print(
            $"llm-smoke: restart_ready old_pid={oldPid} child_gone=true port_closed={(portClosed ? "true" : "false")}");
        if (!portClosed)
        {
            throw new InvalidOperationException($"old child port {port} remained open");
        }

        var replacement = await _llmServer.EnsureStartedAsync();
        if (!replacement.Owned || replacement.ProcessId is not { } newPid)
        {
            throw new InvalidOperationException("restart did not start an owned bundled child");
        }

        if (newPid == oldPid)
        {
            throw new InvalidOperationException($"replacement reused old pid {oldPid}");
        }

        GD.Print(
            $"llm-smoke: restart_start old_pid={oldPid} new_pid={newPid} owned={replacement.Owned} backend={replacement.Backend}");
        var line = await _dialogue.GenerateAsync(SmokeFacts());
        GD.Print(
            $"llm-smoke: restart_dialogue from_model={line.FromModel} source={line.Source} old_pid={oldPid} new_pid={newPid}");
        if (!line.FromModel)
        {
            throw new InvalidOperationException($"replacement returned fallback ({line.Source})");
        }

        return newPid;
    }

    private DialogueFacts SmokeFacts()
    {
        var persona = _catalog.Bots[0].Persona;
        return new DialogueFacts(
            persona.Name,
            persona.Style,
            "middlegame",
            "e4",
            "e5",
            null,
            0,
            false,
            false,
            null,
            null,
            3);
    }

    private static async Task<bool> WaitForPortClosedAsync(int port, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout)
        {
            if (!IsPortOpen(port))
            {
                return true;
            }

            await Task.Delay(100);
        }

        return !IsPortOpen(port);
    }

    private static bool IsPortOpen(int port)
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            probe.Connect(IPAddress.Loopback, port);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private void BuildUi()
    {
        var background = new ColorRect { Color = new Color(Background) };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 30);
        margin.AddThemeConstantOverride("margin_right", 30);
        margin.AddThemeConstantOverride("margin_top", 24);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        AddChild(margin);

        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 26);
        margin.AddChild(columns);

        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", 10);
        left.SizeFlagsVertical = SizeFlags.ExpandFill;
        columns.AddChild(left);

        left.AddChild(Text("CAISSA'S TABLE", 30, Gold));
        left.AddChild(Text("Offline chess against calibrated characters.", 13, Muted));

        var boardPanel = new PanelContainer();
        boardPanel.AddThemeStyleboxOverride("panel", Box(new Color("#0c0a09"), 10, 10));
        left.AddChild(boardPanel);

        _boardGrid = new GridContainer { Columns = 8 };
        _boardGrid.AddThemeConstantOverride("h_separation", 0);
        _boardGrid.AddThemeConstantOverride("v_separation", 0);
        boardPanel.AddChild(_boardGrid);

        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                var square = (7 - row) * 8 + column;
                var captured = square;
                var button = new Button
                {
                    CustomMinimumSize = new Vector2(SquareSize, SquareSize),
                    FocusMode = FocusModeEnum.None,
                    Alignment = HorizontalAlignment.Center,
                };
                button.AddThemeFontSizeOverride("font_size", 34);
                button.AddThemeConstantOverride("outline_size", 3);
                button.AddThemeColorOverride("font_outline_color", new Color(0.04f, 0.03f, 0.02f, 0.85f));
                button.Pressed += () => OnSquarePressed(captured);
                _squares[square] = button;
                _boardGrid.AddChild(button);
            }
        }

        _status = Text("Your move.", 16, Ink);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        left.AddChild(_status);

        var rightPanel = new PanelContainer { CustomMinimumSize = new Vector2(410, 0) };
        rightPanel.AddThemeStyleboxOverride("panel", Box(new Color(Panel), 12, 18));
        columns.AddChild(rightPanel);

        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 9);
        rightPanel.AddChild(right);

        right.AddChild(Text("OPPONENT", 11, Muted));
        _opponentPicker = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var bot in _catalog.Bots)
        {
            _opponentPicker.AddItem($"{bot.Label}  ·  {bot.Rating:0} ± {bot.RatingUncertainty:0}");
        }

        _opponentPicker.ItemSelected += OnOpponentSelected;
        right.AddChild(_opponentPicker);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        right.AddChild(actions);

        var newGame = TextButton("New game", new Color(Gold), new Color("#1a1613"));
        newGame.Pressed += StartNewGame;
        actions.AddChild(newGame);

        _resignButton = TextButton("Resign", new Color("#3a322c"), new Color(Ink));
        _resignButton.Pressed += OnResign;
        actions.AddChild(_resignButton);

        _voiceToggle = new CheckButton
        {
            Text = "Voice (Chatterbox Turbo)",
            ButtonPressed = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _voiceToggle.AddThemeColorOverride("font_color", new Color(Muted));
        _voiceToggle.AddThemeFontSizeOverride("font_size", 12);
        _voiceToggle.Toggled += OnVoiceToggled;
        right.AddChild(_voiceToggle);

        right.AddChild(Text("ASK ZERO", 11, Muted));
        _zeroPhaseLabel = Text("phase: loading…", 11, Muted);
        _zeroPhaseLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_zeroPhaseLabel);

        _zeroTaskLabel = Text("task: loading…", 11, Gold);
        _zeroTaskLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_zeroTaskLabel);

        _zeroLog = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollFollowing = true,
            FitContent = false,
            CustomMinimumSize = new Vector2(0, 130),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _zeroLog.AddThemeFontSizeOverride("normal_font_size", 13);
        _zeroLog.AddThemeColorOverride("default_color", new Color(Ink));
        right.AddChild(_zeroLog);

        var chatRow = new HBoxContainer();
        chatRow.AddThemeConstantOverride("separation", 8);
        right.AddChild(chatRow);

        _zeroInput = new LineEdit
        {
            PlaceholderText = "Ask Zero about the position or training…",
            MaxLength = 280,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Editable = _narrative is not null && _zeroChat is not null,
        };
        _zeroInput.AddThemeFontSizeOverride("font_size", 13);
        _zeroInput.AddThemeColorOverride("font_color", new Color(Ink));
        _zeroInput.AddThemeColorOverride("font_placeholder_color", new Color(Muted));
        _zeroInput.TextSubmitted += _ => OnZeroChatSubmitted();
        chatRow.AddChild(_zeroInput);

        _zeroSend = TextButton("Ask", new Color(Gold), new Color("#1a1613"));
        _zeroSend.CustomMinimumSize = new Vector2(74, 36);
        _zeroSend.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _zeroSend.Disabled = _narrative is null || _zeroChat is null;
        _zeroSend.Pressed += OnZeroChatSubmitted;
        chatRow.AddChild(_zeroSend);

        var zeroHint = Text(
            "Complete Zero's current task to unlock deeper lore.",
            11,
            Muted);
        zeroHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(zeroHint);

        if (_narrative is null)
        {
            AppendZeroNotice("Zero is unavailable because the lore ledger could not be loaded.");
        }
        else
        {
            AppendZeroLine("Zero", ZeroGreeting());
        }

        right.AddChild(Text("CONVERSATION", 11, Muted));
        _log = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollFollowing = true,
            FitContent = false,
            CustomMinimumSize = new Vector2(0, 180),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _log.AddThemeFontSizeOverride("normal_font_size", 14);
        _log.AddThemeColorOverride("default_color", new Color(Ink));
        right.AddChild(_log);

        _ratingLabel = Text("Rating: loading…", 13, Ink);
        _ratingLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_ratingLabel);

        _servicesLabel = Text("engine: checking · llm: checking · voice: checking", 11, Muted);
        _servicesLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_servicesLabel);

        _opponentPicker.Selected = 0;
        UpdateZeroPhaseLabel();
    }

    private void StartNewGame()
    {
        _generation++;
        var oldEngine = _engine;
        _engine = null;
        if (oldEngine is not null)
        {
            _ = oldEngine.DisposeAsync().AsTask();
        }

        _session = new GameSession();
        _playerIsWhite = true;
        _selected = null;
        _targets.Clear();
        _busy = false;
        _finished = false;
        _lastPlayerMove = null;
        _lastBotMove = null;
        _matchId = $"game-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        _uiEvents.Clear();
        _uiEventCounts.Clear();
        _uiSequence = 0;
        _uiClock.Restart();
        _lastStockfishAnalysis = null;
        _stockfishRequest++;
        ResetZeroChatPending();

        RecordUiEvent("game_start", detail: _bot.Label);

        _log.Clear();
        AppendLog(_bot.Persona.Name, _bot.Persona.Greeting);
        if (_narrative is not null)
        {
            AppendLog("Training", TrainingLine(_narrative.Progress));
        }
        _status.Text = "Your move.";
        _resignButton.Disabled = false;
        _ratingLabel.Text = "Rating: loading…";
        _servicesLabel.Text = "engine: caissa · llm: checking · voice: checking";
        UpdateBoard();
        UpdateZeroPhaseLabel();

        _ = RefreshRatingAsync();
        _ = ProbeServicesAsync();
        _ = RefreshStockfishAsync();
        Speak(_bot.Persona.Greeting);
    }

    private void OnOpponentSelected(long index)
    {
        if (index < 0 || index >= _catalog.Bots.Count)
        {
            return;
        }

        _bot = _catalog.Bots[(int)index];
        StartNewGame();
        RecordUiEvent("opponent_selected", detail: _bot.Label);
    }

    private void OnResign()
    {
        if (_session.IsOver || _finished)
        {
            return;
        }

        RecordUiEvent("resign", detail: "player");
        _session.Resign(_playerIsWhite);
        UpdateBoard();
        _ = FinishGameAsync();
    }

    private void OnVoiceToggled(bool enabled)
    {
        if (_session is null)
        {
            return;
        }

        RecordUiEvent("voice_toggled", detail: enabled ? "enabled" : "disabled");
    }

    private void OnSquarePressed(int square)
    {
        if (_busy || _finished || _session.IsOver)
        {
            return;
        }

        var playerColorWhite = _playerIsWhite;
        if (_session.WhiteToMove != playerColorWhite)
        {
            return;
        }

        if (_selected is null)
        {
            SelectIfOwnPiece(square);
            RecordUiEvent(
                _selected is null ? "selection_rejected" : "piece_selected",
                square: SquareName(square));
            return;
        }

        if (_selected == square)
        {
            _selected = null;
            _targets.Clear();
            UpdateBoard();
            RecordUiEvent("piece_deselected", square: SquareName(square));
            return;
        }

        if (_targets.Contains(square))
        {
            var from = _selected.Value;
            MoveOutcome? outcome;
            try
            {
                outcome = _session.TryMove(from, square);
            }
            catch (Exception error)
            {
                outcome = null;
                GD.PushWarning($"referee error: {error.Message}");
            }

            _selected = null;
            _targets.Clear();

            if (outcome is null)
            {
                UpdateBoard();
                RecordUiEvent(
                    "move_rejected",
                    from: SquareName(from),
                    to: SquareName(square));
                return;
            }

            _lastPlayerMove = outcome;
            AppendMove("You", outcome);
            UpdateBoard();
            RecordUiEvent(
                "move_committed",
                detail: outcome.San,
                from: SquareName(from),
                to: SquareName(square));
            _ = RefreshStockfishAsync();

            if (_session.IsOver)
            {
                _ = FinishGameAsync();
                return;
            }

            _ = BotTurnAsync();
            return;
        }

        SelectIfOwnPiece(square);
        RecordUiEvent(
            _selected is null ? "selection_rejected" : "piece_selected",
            square: SquareName(square));
    }

    private void SelectIfOwnPiece(int square)
    {
        var piece = _session.PieceAt(square);
        var isPlayersPiece = piece is not null && piece.Value.IsWhite == _playerIsWhite;
        if (!isPlayersPiece)
        {
            _selected = null;
            _targets.Clear();
            UpdateBoard();
            return;
        }

        var targets = _session.LegalTargetsFrom(square);
        if (targets.Count == 0)
        {
            _selected = null;
            _targets.Clear();
            UpdateBoard();
            return;
        }

        _selected = square;
        _targets.Clear();
        foreach (var target in targets)
        {
            _targets.Add(target);
        }

        UpdateBoard();
    }

    private async Task BotTurnAsync()
    {
        var generation = _generation;
        var session = _session;
        var bot = _bot;
        SetBusy(true, $"{bot.Label} is thinking…");

        try
        {
            var engine = await EnsureEngineAsync(bot);
            var history = session.UciMoves.ToArray();
            var best = await engine.BestMoveAsync(session.InitialFen, history, bot.Nodes);

            Callable.From(() =>
            {
                if (generation != _generation)
                {
                    return;
                }

                MoveOutcome outcome;
                try
                {
                    outcome = _session.ApplyUci(best);
                }
                catch (Exception error)
                {
                    SetBusy(false, $"Engine returned an illegal move ({best}): {error.Message}");
                    return;
                }

                _lastBotMove = outcome;
                AppendMove(bot.Label, outcome);
                UpdateBoard();
                _ = RefreshStockfishAsync();

                if (_session.IsOver)
                {
                    _ = FinishGameAsync();
                    return;
                }

                SetBusy(false, "Your move.");
                _ = MaybeCommentAsync();
            }).CallDeferred();
        }
        catch (Exception error)
        {
            Callable.From(() =>
            {
                if (generation == _generation)
                {
                    SetBusy(false, $"Engine error: {error.Message}");
                }
            }).CallDeferred();
        }
    }

    private async Task<UciEngine> EnsureEngineAsync(BotPreset bot)
    {
        if (_engine is not null)
        {
            return _engine;
        }

        var engine = new UciEngine(EngineLocator.CaissaPath, EngineLocator.RepositoryRoot, bot.Id);
        await engine.StartAsync(new Dictionary<string, string>
        {
            ["Hash"] = "32",
            ["Threads"] = "1",
        });
        _engine = engine;
        return engine;
    }

    private async Task MaybeCommentAsync()
    {
        if (_dialogue is null)
        {
            return;
        }

        await EnsureLlmStartedAsync();

        var move = _lastBotMove;
        var interesting = move is not null &&
            (move.IsCapture || move.IsCheck || move.IsMate || _session.Ply <= 2 || _session.Ply % 6 == 0);
        if (!interesting)
        {
            return;
        }

        var generation = _generation;
        var facts = BuildFacts();
        var line = await _dialogue.GenerateAsync(facts);
        Callable.From(() =>
        {
            if (generation != _generation || _finished)
            {
                return;
            }

            AppendDialogue(line);
            Speak(line.Speech);
        }).CallDeferred();
    }

    private async Task FinishGameAsync()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        var generation = _generation;
        _resignButton.Disabled = true;
        var result = _session.Result(_playerIsWhite);
        RecordUiEvent("game_finished", detail: result.ResultText);
        _status.Text = result.PlayerWon == true
            ? "You win."
            : result.PlayerWon == false
                ? "You lose."
                : "Draw.";

        AppendLog("Result", $"{result.ResultText}  ({result.Termination})");
        var pgn = _session.ToPgn("Player", _bot.Label);
        ArchiveMatch(pgn, result);
        RecordTrainingGame();

        if (result.PlayerScore is { } score && _rating is not null)
        {
            _ = RateAsync(score, result.Termination, pgn);
        }

        if (_dialogue is null)
        {
            return;
        }

        await EnsureLlmStartedAsync();

        var facts = BuildFacts(
            result.ResultText,
            result.PlayerWon == false ? "gameover-win" : "gameover-loss");
        var line = await _dialogue.GenerateAsync(facts);
        Callable.From(() =>
        {
            if (generation != _generation)
            {
                return;
            }

            AppendDialogue(line);
            Speak(line.Speech);
        }).CallDeferred();
    }

    private async Task RateAsync(double score, string termination, string pgn)
    {
        try
        {
            var snapshot = await _rating!.RecordAsync(new RatingRequest(
                _matchId,
                _catalog.PlayerId,
                _bot.PoolOpponent,
                score,
                termination,
                pgn));

            Callable.From(() => ShowSnapshot(snapshot)).CallDeferred();
        }
        catch (Exception error)
        {
            Callable.From(() => _ratingLabel.Text = $"Rating unavailable: {error.Message}").CallDeferred();
        }
    }

    private async Task RefreshRatingAsync()
    {
        if (_rating is null)
        {
            _ratingLabel.Text = "Rating: unavailable";
            return;
        }

        RatingSnapshot? snapshot;
        try
        {
            snapshot = await _rating.SnapshotAsync(_catalog.PlayerId);
        }
        catch (Exception error)
        {
            Callable.From(() =>
                _ratingLabel.Text = $"Rating unavailable: {error.Message}").CallDeferred();
            return;
        }

        Callable.From(() =>
        {
            if (snapshot is null)
            {
                _ratingLabel.Text = "Rating: unrated — this game will set your baseline.";
            }
            else
            {
                ShowSnapshot(snapshot);
            }
        }).CallDeferred();
    }

    private void ShowSnapshot(RatingSnapshot snapshot)
    {
        var interval = snapshot.Interval95.Count >= 2
            ? $" · 95% {snapshot.Interval95[0]:0}–{snapshot.Interval95[1]:0}"
            : string.Empty;
        var state = snapshot.Provisional ? "provisional" : "established";
        _ratingLabel.Text =
            $"Rating {snapshot.Rating:0} ± {snapshot.RatingDeviation:0}{interval}\n" +
            $"{snapshot.RatedGames} rated game(s) · {state} · in-game scale";
    }

    private void RecordTrainingGame()
    {
        if (_narrative is null)
        {
            return;
        }

        try
        {
            var result = _session.Result(_playerIsWhite);
            var outcome = result.PlayerWon is true
                ? ZeroPlayerResult.Win
                : result.PlayerWon is false
                    ? ZeroPlayerResult.Loss
                    : ZeroPlayerResult.Draw;
            var snapshot = _narrative.RecordCompletedGame(_matchId, outcome);
            var progress = snapshot.Progress;
            var status = snapshot.Recorded ? "counted" : "not counted";
            var milestone = snapshot.PhaseAdvanced ? " · phase milestone" : string.Empty;
            AppendLog(
                "Training",
                $"{progress.GamesCompleted}/{progress.TotalGames} games · " +
                $"{progress.Phase} ({status}){milestone}");
            if (snapshot.TaskAdvanced)
            {
                AppendZeroNotice(
                    snapshot.Disclosure?.Task is { } next
                        ? $"Task complete. Next: {next.Title} — {next.Instruction}"
                        : "Task complete. All training tasks are finished.");
            }

            GD.Print(
                $"zero training: games={progress.GamesCompleted}/{progress.TotalGames} " +
                $"phase={progress.Phase} recorded={snapshot.Recorded} " +
                $"phase_advanced={snapshot.PhaseAdvanced} " +
                $"task_advanced={snapshot.TaskAdvanced} " +
                $"task={snapshot.Disclosure?.Task?.TaskId ?? "complete"} " +
                $"milestones={_narrative.SatisfiedMilestones.Count} " +
                $"ledger={snapshot.Compilation.LedgerRevision} " +
                $"facts={snapshot.Compilation.Canon.Facts.Count} " +
                $"forbidden={snapshot.Compilation.Canon.ForbiddenSpoilerIds.Count}");
            UpdateZeroPhaseLabel();
        }
        catch (Exception error)
        {
            GD.PushWarning($"could not record Zero training game: {error.Message}");
        }
    }

    private void OnZeroChatSubmitted()
    {
        if (_zeroBusy)
        {
            return;
        }

        var question = _zeroInput.Text.Trim();
        if (question.Length == 0)
        {
            return;
        }

        if (_narrative is null || _zeroChat is null)
        {
            AppendZeroNotice("Zero is unavailable in this build.");
            return;
        }

        _zeroInput.Text = string.Empty;
        AppendZeroLine("You", question);

        var before = _narrative.Disclosure;
        var reflection = before.TaskAvailable &&
            before.Task is { Kind: ZeroDisclosureTaskKind.Reflection } &&
            ZeroChatIntentClassifier.LooksLikeReflection(question);
        var intent = ZeroChatIntentClassifier.Classify(question);
        ZeroNarrativeSnapshot? tracking = null;
        try
        {
            tracking = _narrative.RecordChatRequest(intent, reflection);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero interaction tracking failed: {error.Message}");
            AppendZeroNotice("Zero could not record that request, but can still answer.");
        }

        var disclosure = _narrative.Disclosure;
        if (tracking?.TaskAdvanced == true)
        {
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
        }

        RecordUiEvent("chat_submitted", detail: "question");

        var progress = _narrative.Progress;
        var observation = BuildZeroObservation(_narrative.Compilation.Canon, question);
        var request = new ZeroChatRequest(
            question,
            _narrative.Compilation.Canon,
            BuildZeroChatBoardFacts(),
            progress,
            disclosure,
            _narrative.FinalAssessment,
            observation);
        var requestId = ++_zeroRequest;

        _zeroBusy = true;
        _zeroSend.Disabled = true;
        _zeroSend.Text = "…";
        _zeroInput.Editable = false;
        UpdateZeroPhaseLabel();

        GD.Print(
            $"zero chat: phase={progress.Phase} " +
            $"games={progress.GamesCompleted}/{progress.TotalGames} " +
            $"ledger={_narrative.Compilation.LedgerRevision} " +
            $"intent={intent} reflection={reflection} " +
            $"task={disclosure.Task?.TaskId ?? "complete"} " +
            $"unlocked={disclosure.UnlockedPhase?.ToString() ?? "none"} " +
            $"assessment={request.FinalAssessment?.SkillLabel ?? "pending"}/" +
            $"{request.FinalAssessment?.GrowthLabel ?? "pending"} " +
            $"observation={request.Observation?.ObservationId ?? "fallback"} " +
            $"analysis={request.Observation?.Analysis?.Engine ?? "none"} " +
            $"ui_events={request.Observation?.RecentUiEvents.Count ?? 0} " +
            $"audible={string.Join(',', request.AudibleFacts.Select(fact => fact.FactId))}");

        _ = AskZeroAsync(request, requestId);
    }

    private async Task AskZeroAsync(ZeroChatRequest request, int requestId)
    {
        DialogueLine reply;
        try
        {
            await EnsureLlmStartedAsync();
            reply = await _zeroChat!.GenerateAsync(request);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero chat: {error.Message}");
            Callable.From(() =>
            {
                if (requestId != _zeroRequest)
                {
                    return;
                }

                FinishZeroChatUi();
                AppendZeroNotice("Zero could not answer just now. Ask again in a moment.");
            }).CallDeferred();
            return;
        }

        Callable.From(() =>
        {
            if (requestId != _zeroRequest)
            {
                return;
            }

            FinishZeroChatUi();
            AppendZeroLine("Zero", StripTags(reply.Speech));
            _zeroInput.GrabFocus();
        }).CallDeferred();
    }

    private void FinishZeroChatUi()
    {
        _zeroBusy = false;
        _zeroSend.Text = "Ask";
        _zeroSend.Disabled = _narrative is null || _zeroChat is null;
        _zeroInput.Editable = _narrative is not null && _zeroChat is not null;
        UpdateZeroPhaseLabel();
    }

    private void ResetZeroChatPending()
    {
        _zeroRequest++;
        if (_zeroBusy)
        {
            AppendZeroNotice("The previous answer was discarded because a new game started.");
        }

        _zeroBusy = false;
        _zeroSend.Text = "Ask";
        _zeroSend.Disabled = _narrative is null || _zeroChat is null;
        _zeroInput.Editable = _narrative is not null && _zeroChat is not null;
    }

    private void UpdateZeroPhaseLabel()
    {
        if (_zeroPhaseLabel is null)
        {
            return;
        }

        if (_narrative is null)
        {
            _zeroPhaseLabel.Text = "Zero unavailable";
            _zeroTaskLabel.Text = "Zero unavailable";
            _zeroInput.Editable = false;
            _zeroSend.Disabled = true;
            return;
        }

        var progress = _narrative.Progress;
        var disclosure = _narrative.Disclosure;
        var assessment = _narrative.FinalAssessment;
        var prefix = _zeroBusy ? "Zero is thinking… · " : string.Empty;
        _zeroPhaseLabel.Text =
            $"{prefix}{progress.Phase} · {progress.GamesCompleted}/{progress.TotalGames} games · " +
            $"{progress.Wins}W {progress.Draws}D {progress.Losses}L · " +
            $"{disclosure.AudibleFacts.Count} lore topics open";
        _zeroTaskLabel.Text = assessment is { } final
            ? $"Final assessment — skill {final.SkillLabel}, growth {final.GrowthLabel}. " +
                "Report to Coty ready."
            : disclosure.Task is { } task
                ? disclosure.TaskAvailable
                    ? $"Task {disclosure.CompletedTasks + 1}/{disclosure.TotalTasks}: " +
                        task.Instruction
                    : $"Next at game {task.RequiredGamesCompleted}: {task.Instruction}"
                : "All training tasks complete. Ask for the final assessment.";
        _zeroInput.PlaceholderText = disclosure.Task is
            { Kind: ZeroDisclosureTaskKind.Reflection, } && disclosure.TaskAvailable
            ? "Tell Zero what you noticed…"
            : disclosure.Task is { Kind: ZeroDisclosureTaskKind.Insight } &&
                disclosure.TaskAvailable
                ? "Ask Zero for an insight…"
                : "Ask Zero about the position or training…";
        if (!_zeroBusy)
        {
            _zeroInput.Editable = _zeroChat is not null;
            _zeroSend.Disabled = _zeroChat is null;
        }
    }

    private string ZeroGreeting()
    {
        if (_narrative?.FinalAssessment is { } assessment)
        {
            return $"I'm here, Uncle Rad. The final assessment is ready: skill " +
                $"{assessment.SkillLabel}, growth {assessment.GrowthLabel}.";
        }

        var task = _narrative?.Disclosure.Task;
        return task is { } pending
            ? $"I'm here, Uncle Rad. Before I go deeper: {pending.Instruction}"
            : "I'm here, Uncle Rad. All training tasks are complete; ask for the final assessment.";
    }

    private ZeroChatBoardFacts BuildZeroChatBoardFacts()
    {
        var over = _finished || _session.IsOver;
        var result = over ? _session.Result(_playerIsWhite).ResultText : null;
        var phase = over
            ? "finished"
            : _session.Ply < 16
                ? "opening"
                : _session.Ply > 60 ? "endgame" : "middlegame";

        return new ZeroChatBoardFacts(
            _bot.Label,
            phase,
            _session.Ply,
            _lastPlayerMove?.San,
            _lastPlayerMove?.CapturedPiece,
            _lastBotMove?.San,
            _lastBotMove?.CapturedPiece,
            _session.MaterialBalance(_playerIsWhite),
            _session.InCheck(_playerIsWhite),
            _session.InCheck(!_playerIsWhite),
            result);
    }

    private ObservationSnapshot? BuildZeroObservation(ZeroCanonFacts canon, string question)
    {
        try
        {
            var over = _finished || _session.IsOver;
            var result = over ? _session.Result(_playerIsWhite) : null;
            var moves = _session.MoveHistory.Select(ToZeroMove).ToArray();
            var board = new ZeroBoardFacts(
                _session.Fen,
                _session.WhiteToMove ? ChessSide.White : ChessSide.Black,
                _playerIsWhite ? ChessSide.White : ChessSide.Black,
                _session.Ply,
                over,
                result?.ResultText,
                result?.Termination,
                _session.InCheck(true),
                _session.InCheck(false),
                _session.MaterialBalance(_playerIsWhite),
                moves.Length > 0 ? moves[^1] : null,
                moves,
                _session.InitialFen,
                _session.LegalUciMoves.ToArray());
            var phase = over
                ? GamePhase.Finished
                : _session.Ply < 16
                    ? GamePhase.Opening
                    : _session.Ply > 60 ? GamePhase.Endgame : GamePhase.Middlegame;
            var events = _uiEvents.ToArray();
            var counts = _uiEventCounts
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new ZeroUiEventCount(pair.Key, pair.Value))
                .ToArray();
            var topics = events
                .Select(item => item.Type)
                .Distinct(StringComparer.Ordinal)
                .TakeLast(3)
                .ToArray();
            var analysis = _lastStockfishAnalysis is { } cached &&
                cached.PositionVersion == _session.Ply
                ? cached
                : null;
            var latest = events.LastOrDefault();
            var observation = new ObservationSnapshot(
                ZeroSchemas.Observation,
                $"obs-{_matchId}",
                _matchId,
                _session.Ply,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                latest?.EventId ?? "ui-none",
                latest?.Type ?? "game_start",
                phase,
                board,
                new ZeroClockFacts(null, null, null, Array.Empty<long>()),
                events,
                counts,
                analysis,
                Array.Empty<ZeroInsightFacts>(),
                null,
                canon,
                new ZeroCommentaryContext(
                    topics,
                    null,
                    Array.Empty<ZeroPoseOption>(),
                    0,
                    false,
                    HintMode.None,
                    CommentaryFrequency.Normal,
                    question));
            var errors = observation.Validate();
            if (errors.Count == 0)
            {
                return observation;
            }

            GD.PushWarning($"zero observation rejected: {string.Join("; ", errors)}");
            return null;
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero observation unavailable: {error.Message}");
            return null;
        }
    }

    private static ZeroMoveFacts ToZeroMove(MoveOutcome move) => new(
        move.Uci,
        move.San,
        move.Ply,
        move.IsCapture,
        move.CapturedPiece,
        move.IsCheck,
        move.IsMate,
        move.IsPromotion);

    private void RecordUiEvent(
        string type,
        string? detail = null,
        string? square = null,
        string? from = null,
        string? to = null)
    {
        if (_session is null)
        {
            return;
        }

        _uiSequence++;
        _uiEvents.Add(new ZeroUiEvent(
            $"ui-{_uiSequence:000}",
            type,
            _uiClock.ElapsedMilliseconds,
            _session.Ply,
            "GameRoot.ui",
            square,
            from,
            to,
            detail));
        _uiEventCounts[type] = _uiEventCounts.GetValueOrDefault(type) + 1;
        if (_uiEvents.Count > MaxUiEvents)
        {
            _uiEvents.RemoveAt(0);
        }
    }

    private static string SquareName(int square) =>
        $"{(char)('a' + square % 8)}{square / 8 + 1}";

    private async Task RefreshStockfishAsync()
    {
        if (_stockfishUnavailable || _session is null)
        {
            return;
        }

        var generation = _generation;
        var session = _session;
        var ply = session.Ply;
        var request = ++_stockfishRequest;
        var analysis = await TryAnalyzeStockfishAsync(session, ply);

        Callable.From(() =>
        {
            if (generation != _generation ||
                request != _stockfishRequest ||
                _session is null ||
                _session.Ply != ply)
            {
                return;
            }

            _lastStockfishAnalysis = analysis;
        }).CallDeferred();
    }

    private async Task<ZeroAnalysisFacts?> TryAnalyzeStockfishAsync(
        GameSession session,
        int ply)
    {
        var whiteToMove = session.WhiteToMove;
        var playerIsWhite = _playerIsWhite;
        var initialFen = session.InitialFen;
        var moves = session.UciMoves.ToArray();
        var engine = await EnsureStockfishAsync();
        if (engine is null)
        {
            return null;
        }

        var clock = Stopwatch.StartNew();
        try
        {
            var analysis = await engine.AnalyzeAsync(
                initialFen,
                moves,
                StockfishAnalysisNodes);
            clock.Stop();
            return BuildStockfishAnalysis(
                analysis,
                ply,
                whiteToMove,
                playerIsWhite,
                clock.ElapsedMilliseconds);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero stockfish analysis failed: {error.Message}");
            return null;
        }
    }

    private async Task<UciEngine?> EnsureStockfishAsync()
    {
        if (_stockfish is not null)
        {
            return _stockfish;
        }

        if (_stockfishUnavailable)
        {
            return null;
        }

        await _stockfishStartGate.WaitAsync();
        try
        {
            if (_stockfish is not null)
            {
                return _stockfish;
            }

            if (_stockfishUnavailable)
            {
                return null;
            }

            var engine = new UciEngine(
                EngineLocator.StockfishPath,
                EngineLocator.RepositoryRoot,
                "zero-stockfish");
            await engine.StartAsync(new Dictionary<string, string>
            {
                ["Hash"] = "32",
                ["Threads"] = "1",
                ["MultiPV"] = "1",
            });
            _stockfish = engine;
            return engine;
        }
        catch (Exception error)
        {
            _stockfishUnavailable = true;
            GD.PushWarning($"zero stockfish unavailable: {error.Message}");
            return null;
        }
        finally
        {
            _stockfishStartGate.Release();
        }
    }

    private static ZeroAnalysisFacts? BuildStockfishAnalysis(
        UciAnalysis analysis,
        int positionVersion,
        bool whiteToMove,
        bool playerIsWhite,
        long elapsedMs)
    {
        var sideToMove = whiteToMove ? ChessSide.White : ChessSide.Black;
        var playerSide = playerIsWhite ? ChessSide.White : ChessSide.Black;
        var playerToMove = sideToMove == playerSide;
        var playerCentipawns = analysis.ScoreCentipawns is { } cp
            ? (playerToMove ? cp : -cp)
            : (int?)null;
        var mateForPlayer = analysis.MateIn is { } mate && mate != 0
            ? (playerToMove ? mate : -mate)
            : (int?)null;
        var score = mateForPlayer is not null
            ? new ZeroScore(
                ScoreKind.Mate,
                analysis.MateIn!.Value,
                sideToMove,
                null,
                mateForPlayer)
            : playerCentipawns is not null
                ? new ZeroScore(
                    ScoreKind.Cp,
                    analysis.ScoreCentipawns!.Value,
                    sideToMove,
                    playerCentipawns,
                    null)
                : null;
        if (score is null)
        {
            return null;
        }

        var candidates = analysis.PrincipalVariation.Count > 0
            ? new[]
            {
                new ZeroAnalysisCandidate(
                    1,
                    score,
                    analysis.PrincipalVariation,
                    Array.Empty<string>()),
            }
            : Array.Empty<ZeroAnalysisCandidate>();
        return new ZeroAnalysisFacts(
            analysis.EngineName ?? "Stockfish",
            analysis.EngineName,
            positionVersion,
            elapsedMs,
            analysis.Depth,
            analysis.Nodes,
            score,
            candidates,
            analysis.Depth >= 12 ? "normal" : "shallow",
            new[]
            {
                "Fixed-node Stockfish assessment; it is an estimate, not a forced line.",
            });
    }

    private static string TrainingLine(ZeroTrainingProgress progress) =>
        $"{progress.GamesCompleted}/{progress.TotalGames} games · " +
        $"{progress.Phase} · {progress.Wins}W {progress.Draws}D {progress.Losses}L · " +
        $"{progress.Focus}";

    private static ZeroNarrativeBackend? TryCreateNarrativeBackend()
    {
        try
        {
            var ledgerPath = Path.Combine(
                EngineLocator.RepositoryRoot, "lore", "zero", "facts.json");
            var statePath = OS.HasFeature("editor")
                ? Path.Combine(
                    EngineLocator.RepositoryRoot, "data", "zero", "training-state.json")
                : ProjectSettings.GlobalizePath("user://zero/training-state.json");
            var backend = new ZeroNarrativeBackend(ledgerPath, statePath);
            GD.Print(
                $"zero training: {backend.Progress.GamesCompleted}/{backend.Progress.TotalGames} " +
                $"games, phase={backend.Progress.Phase}");
            return backend;
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero training backend unavailable: {error.Message}");
            return null;
        }
    }

    private void ArchiveMatch(string pgn, GameResult result)
    {
        try
        {
            var directory = OS.HasFeature("editor")
                ? Path.Combine(EngineLocator.RepositoryRoot, "data", "games")
                : ProjectSettings.GlobalizePath("user://matches");
            var metadata = new MatchMetadata(
                "caissa/match/v1",
                _matchId,
                DateTime.UtcNow.ToString("O"),
                "0.1.0",
                _catalog.PlayerId,
                _bot.Id,
                _bot.Rating,
                _bot.RatingUncertainty,
                _bot.Nodes,
                "caissa-2.0",
                _session.InitialFen,
                "opponent fixed-node budget; player untimed",
                result.ResultText,
                result.Termination,
                Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(pgn))).ToLowerInvariant());

            MatchArchive.Save(directory, _matchId, pgn, metadata);
        }
        catch (Exception error)
        {
            GD.PushWarning($"could not archive match: {error.Message}");
        }
    }

    private async Task ProbeServicesAsync()
    {
        var generation = _generation;
        await EnsureLlmStartedAsync();
        var llm = _dialogue is not null && await _dialogue.IsReadyAsync();
        var tts = _tts is not null && await _tts.IsReadyAsync();

        Callable.From(() =>
        {
            if (generation != _generation)
            {
                return;
            }

            _llmReady = llm;
            _ttsReady = tts;
            UpdateServicesLabel();
        }).CallDeferred();
    }

    private void UpdateServicesLabel()
    {
        var llm = _llmReady ? "online" : "offline (fallback lines)";
        var tts = _ttsReady ? "online" : "offline";
        _servicesLabel.Text = $"engine: caissa · llm: {llm} · voice: {tts}";
    }

    private DialogueFacts BuildFacts(string? result = null, string? phaseOverride = null)
    {
        var playerBalance = _session.MaterialBalance(_playerIsWhite);
        var phase = phaseOverride
            ?? (_session.Ply < 16 ? "opening" : _session.Ply > 60 ? "endgame" : "middlegame");

        return new DialogueFacts(
            _bot.Persona.Name,
            _bot.Persona.Style,
            phase,
            _lastPlayerMove?.San,
            _lastBotMove?.San,
            _lastBotMove?.CapturedPiece,
            -playerBalance,
            _session.InCheck(!_playerIsWhite),
            _session.InCheck(_playerIsWhite),
            result,
            null,
            _session.Ply);
    }

    private void UpdateBoard()
    {
        for (var square = 0; square < 64; square++)
        {
            var button = _squares[square];
            var piece = _session.PieceAt(square);
            var isTarget = _targets.Contains(square);
            var isSelected = _selected == square;

            button.Text = piece is not null
                ? piece.Value.Symbol.ToString()
                : isTarget ? "•" : string.Empty;
            button.AddThemeFontSizeOverride("font_size", piece is not null ? 34 : 18);
            button.AddThemeColorOverride(
                "font_color",
                piece is not null
                    ? (piece.Value.IsWhite ? new Color("#f7f2e7") : new Color("#241c15"))
                    : new Color(Gold));
            button.AddThemeConstantOverride("outline_size", piece?.IsWhite == true ? 3 : 0);

            var file = square % 8;
            var rank = square / 8;
            // a1 is dark; the file+rank sum flips on every square.
            var background = (file + rank) % 2 == 0
                ? new Color("#8a614a")
                : new Color("#e6d8c3");

            if (isSelected)
            {
                background = new Color("#6f9e6a");
            }
            else if (isTarget)
            {
                background = background.Lerp(new Color(Gold), 0.55f);
            }

            button.AddThemeStyleboxOverride("normal", Box(background, 0, 0));
            button.AddThemeStyleboxOverride("hover", Box(background.Lightened(0.07f), 0, 0));
            button.AddThemeStyleboxOverride("pressed", Box(background.Darkened(0.08f), 0, 0));
            button.AddThemeStyleboxOverride("focus", Box(background, 0, 0));
        }
    }

    private void SetBusy(bool busy, string message)
    {
        _busy = busy;
        _status.Text = message;
        _resignButton.Disabled = busy || _session.IsOver;
    }

    private void AppendMove(string who, MoveOutcome move)
    {
        var number = (move.Ply + 1) / 2;
        _log.AppendText($"\n[color=#7f6f5c]{number}. {who}[/color]  [b]{move.San}[/b]");
    }

    private void AppendLog(string who, string text)
    {
        _log.AppendText($"\n[color={Gold}]{who}[/color]  {Escape(text)}");
    }

    private void AppendZeroLine(string who, string text)
    {
        var color = who == "Zero" ? Gold : Ink;
        _zeroLog.AppendText($"\n[color={color}]{who}[/color]  {Escape(text)}");
    }

    private void AppendZeroNotice(string text)
    {
        _zeroLog.AppendText($"\n[color={Muted}]{Escape(text)}[/color]");
    }

    private void AppendDialogue(DialogueLine line)
    {
        _log.AppendText($"\n[color={Gold}]{_bot.Persona.Name}[/color]  {Escape(StripTags(line.Speech))}");
    }

    private void Speak(string text)
    {
        if (_tts is null || _voiceToggle is null || !_voiceToggle.ButtonPressed)
        {
            return;
        }

        _ = SynthesizeAndPlayAsync(text, _bot.Persona.Voice);
    }

    private async Task SynthesizeAndPlayAsync(string text, string voice)
    {
        if (_tts is null)
        {
            return;
        }

        var result = await _tts.SynthesizeAsync(text, voice);
        if (!result.Ok)
        {
            if (result.Error is not null)
            {
                GD.Print($"tts: {result.Error}");
            }

            return;
        }

        Callable.From(() => PlayWav(result.Wav!)).CallDeferred();
    }

    private void PlayWav(byte[] bytes)
    {
        try
        {
            _voice.Stream = WavPcm.ToStream(bytes);
            _voice.Play();
        }
        catch (Exception error)
        {
            GD.PushWarning($"could not play speech: {error.Message}");
        }
    }

    private static Label Text(string text, int size, string color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", new Color(color));
        return label;
    }

    private static Button TextButton(string text, Color background, Color foreground)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(0, 36) };
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.AddThemeFontSizeOverride("font_size", 14);
        button.AddThemeColorOverride("font_color", foreground);
        button.AddThemeColorOverride("font_hover_color", foreground);
        button.AddThemeColorOverride("font_pressed_color", foreground);
        button.AddThemeStyleboxOverride("normal", Box(background, 7, 6));
        button.AddThemeStyleboxOverride("hover", Box(background.Lightened(0.08f), 7, 6));
        button.AddThemeStyleboxOverride("pressed", Box(background.Darkened(0.1f), 7, 6));
        button.AddThemeStyleboxOverride("disabled", Box(background.Darkened(0.25f), 7, 6));
        button.AddThemeStyleboxOverride("focus", Box(background, 7, 6));
        return button;
    }

    private static StyleBoxFlat Box(Color color, int radius, int padding)
    {
        return new StyleBoxFlat
        {
            BgColor = color,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = padding,
            ContentMarginRight = padding,
            ContentMarginTop = padding,
            ContentMarginBottom = padding,
        };
    }

    private static string Escape(string text) => text.Replace("[", "[lb]");

    private static string StripTags(string text) => Regex.Replace(text, @"\[[^\]]*\]", string.Empty);

    private void ShowFatal(string title, string detail)
    {
        var label = new Label
        {
            Text = $"{title}\n\n{detail}",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        label.AddThemeColorOverride("font_color", new Color("#e8dcc8"));
        label.AddThemeFontSizeOverride("font_size", 16);
        AddChild(label);
    }
}
