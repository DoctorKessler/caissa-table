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

    private readonly Button[] _squares = new Button[64];
    private readonly HashSet<int> _targets = new();

    private GameCatalog _catalog = null!;
    private GameSession _session = null!;
    private BotPreset _bot = null!;
    private UciEngine? _engine;
    private DialogueClient? _dialogue;
    private LocalLlmServer? _llmServer;
    private TtsClient? _tts;
    private RatingClient? _rating;
    private AudioStreamPlayer _voice = null!;

    private GridContainer _boardGrid = null!;
    private Label _status = null!;
    private Label _ratingLabel = null!;
    private Label _servicesLabel = null!;
    private RichTextLabel _log = null!;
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
        _tts = new TtsClient(ttsUrl);
        _rating = new RatingClient(
            EngineLocator.VenvPython,
            EngineLocator.RatingDatabase,
            EngineLocator.RepositoryRoot,
            _catalog.PoolId);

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
        _tts?.Dispose();
        _llmServer?.Dispose();
        _llmServer = null;
        if (_engine is not null)
        {
            _ = _engine.DisposeAsync().AsTask();
            _engine = null;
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
        right.AddChild(_voiceToggle);

        right.AddChild(Text("CONVERSATION", 11, Muted));
        _log = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollFollowing = true,
            FitContent = false,
            CustomMinimumSize = new Vector2(0, 330),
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

        _log.Clear();
        AppendLog(_bot.Persona.Name, _bot.Persona.Greeting);
        _status.Text = "Your move.";
        _resignButton.Disabled = false;
        _ratingLabel.Text = "Rating: loading…";
        _servicesLabel.Text = "engine: caissa · llm: checking · voice: checking";
        UpdateBoard();

        _ = RefreshRatingAsync();
        _ = ProbeServicesAsync();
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
    }

    private void OnResign()
    {
        if (_session.IsOver || _finished)
        {
            return;
        }

        _session.Resign(_playerIsWhite);
        UpdateBoard();
        _ = FinishGameAsync();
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
            return;
        }

        if (_selected == square)
        {
            _selected = null;
            _targets.Clear();
            UpdateBoard();
            return;
        }

        if (_targets.Contains(square))
        {
            MoveOutcome? outcome;
            try
            {
                outcome = _session.TryMove(_selected.Value, square);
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
                return;
            }

            _lastPlayerMove = outcome;
            AppendMove("You", outcome);
            UpdateBoard();

            if (_session.IsOver)
            {
                _ = FinishGameAsync();
                return;
            }

            _ = BotTurnAsync();
            return;
        }

        SelectIfOwnPiece(square);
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
        _status.Text = result.PlayerWon == true
            ? "You win."
            : result.PlayerWon == false
                ? "You lose."
                : "Draw.";

        AppendLog("Result", $"{result.ResultText}  ({result.Termination})");
        var pgn = _session.ToPgn("Player", _bot.Label);
        ArchiveMatch(pgn, result);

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
