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
using CaissaGame.Interaction;
using CaissaGame.Runtime;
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
    private const int SquareSize = 52;
    private const string Gold = "#d8b36a";
    private const string Ink = "#e8dcc8";
    private const string Muted = "#9a8c7a";
    private const string Panel = "#1c1815";
    private const string Background = "#12100e";
    private const int MaxUiEvents = 16;
    private const int MaxObservationPlies = 40;
    private const int StockfishAnalysisNodes = 20_000;
    private static readonly ZeroEngineSearchSettings ExpectedTacticalSearchSettings =
        new(
            $"engine=stockfish;nodes={StockfishAnalysisNodes};multipv=1;hash=32;threads=1",
            StockfishAnalysisNodes);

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
    private IReadOnlyList<PoseRegistryEntry> _zeroPoses = Array.Empty<PoseRegistryEntry>();
    private LocalLlmServer? _llmServer;
    private LocalTtsServer? _ttsServer;
    private TtsClient? _tts;
    private string _zeroVoiceId = "sam";
    private RatingClient? _rating;
    private ZeroNarrativeBackend? _narrative;


    private GridContainer _boardGrid = null!;
    private Label _exerciseBoardLabel = null!;
    private GameSession? _exerciseBoard;
    private string? _exerciseBoardFen;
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
    private OptionButton _coachingPicker = null!;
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
    private bool _ttsSmoke;
    private bool _zeroBusy;
    private int _uiSequence;
    private int _stockfishRequest;
    private string? _hintOfferMatch;
    private string? _hintOfferFen;
    private Task? _stockfishRefreshTask;
    private bool _stockfishUnavailable;
    private ZeroAnalysisFacts? _lastStockfishAnalysis;
    private ZeroTacticalEngineConfirmation? _lastTacticalConfirmation;
    private ZeroAnalysisFacts? _analysisBeforePlayerMove;
    private string? _fenBeforePlayerMove;
    private IReadOnlyList<string>? _preMoveLegalMoves;
    private ZeroAssistanceLevel _playerMoveAssistanceLevel = ZeroAssistanceLevel.None;
    private ZeroAssessmentTracker? _assessmentTracker;
    private IReadOnlyList<ZeroObservation> _currentObservations = Array.Empty<ZeroObservation>();
    private bool _assistanceUsedThisGame;
    private ZeroAssistanceLevel _assistanceLevelThisGame = ZeroAssistanceLevel.None;
    private ZeroAssistanceLevel _activeAssistanceLevel = ZeroAssistanceLevel.None;
    private ZeroConceptLedger? _conceptLedger;
    private ZeroAssistanceJournal? _assistanceJournal;

    public override void _Ready()
    {
        MigrateLegacyUserData();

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
        _ttsSmoke = System.Environment.GetEnvironmentVariable("CAISSA_TTS_SMOKE") == "1";
        _llmRestartSmoke = _llmSmoke &&
            System.Environment.GetEnvironmentVariable("CAISSA_LLM_RESTART_SMOKE") == "1";
        var configuredLlmUrl = System.Environment.GetEnvironmentVariable("CAISSA_LLM_URL");
        var llmUrl = _llmSmoke
            ? $"http://127.0.0.1:{SmokePort()}"
            : configuredLlmUrl ?? _catalog.Services.LlmUrl;
        var configuredTtsUrl = System.Environment.GetEnvironmentVariable("CAISSA_TTS_URL");
        var ttsUrl = _ttsSmoke
            ? $"http://127.0.0.1:{TtsSmokePort()}"
            : configuredTtsUrl ?? _catalog.Services.TtsUrl;
        ConfigureLlmSupervisor(llmUrl, configuredLlmUrl);
        _dialogue = new DialogueClient(new LlmOptions(llmUrl, _catalog.Services.LlmModel));
        _zeroChat = new ZeroChatClient(new LlmOptions(
            llmUrl,
            _catalog.Services.LlmModel,
            MaxTokens: 220,
            Temperature: 0.6,
            TimeoutSeconds: 30));
        _tts = new TtsClient(ttsUrl);
        _zeroVoiceId = ResolveZeroVoiceId(EngineLocator.RepositoryRoot);
        ConfigureTtsSupervisor(ttsUrl, configuredTtsUrl);
        var editor = OS.HasFeature("editor");
        _rating = new RatingClient(
            editor ? EngineLocator.VenvPython : EngineLocator.PackagedRatingPython,
            editor ? EngineLocator.RatingDatabase : ProjectSettings.GlobalizePath("user://rating.sqlite3"),
            EngineLocator.RepositoryRoot,
            _catalog.PoolId,
            editor ? null : EngineLocator.PackagedRatingPools);
        _narrative = TryCreateNarrativeBackend();
        LoadZeroPoseRegistry();
        TryCreateEducationalBackends();
        _runtime.Mark("llm", RuntimeServiceState.Offline, "not probed");
        _runtime.Mark("tts", RuntimeServiceState.Offline, "not probed");
        _runtime.Mark("chess", RuntimeServiceState.Offline, "starts on the first bot turn");

        if (_llmSmoke)
        {
            _ = RunLlmSmokeAsync();
            return;
        }

        BuildUi();
        BuildInteractionSystem();
        if (OS.IsDebugBuild() &&
            System.Environment.GetEnvironmentVariable("CAISSA_PERF_SAMPLE") == "1")
        {
            _telemetry = new RuntimeTelemetry { Name = "RuntimeTelemetry" };
            AddChild(_telemetry);
        }

        StartOrResumeGame();
    }

    /// <summary>
    /// Preserve ratings, match archives and Zero training state after the
    /// product-name change. The migration is idempotent and leaves old data in
    /// place; failures are logged while the game continues with the new folder.
    /// </summary>
    private static void MigrateLegacyUserData()
    {
        try
        {
            var currentDirectory = OS.GetUserDataDir();
            var parent = Directory.GetParent(currentDirectory);
            if (parent is null)
            {
                return;
            }

            var legacyDirectory = Path.Combine(
                parent.FullName,
                UserDataMigration.LegacyProductDirectoryName);
            var result = UserDataMigration.CopyMissingUserState(legacyDirectory, currentDirectory);
            if (result.FilesCopied > 0)
            {
                GD.Print($"user-data migration: copied {result.FilesCopied} saved file(s)");
            }

            foreach (var failedPath in result.FailedPaths)
            {
                GD.PushWarning($"user-data migration could not copy {failedPath}; the original remains intact");
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"user-data migration could not complete; legacy saves remain in place: {error.Message}");
        }
    }

    public override void _ExitTree()
    {
        if (!_suppressPersistenceOnExit)
        {
            if (_session is not null && (!_finished || (!_finishedSaveState.TrainingRecorded && !HasPrologueLockMarker()))) SaveActiveMatch();
            SaveVisitTime();
        }
        // Invalidate deferred engine and service callbacks before UI nodes are freed.
        StopJournalSpeech();
        _generation++;
        _runtime.Mark("llm", RuntimeServiceState.Stopping, "application exit");
        _runtime.Mark("tts", RuntimeServiceState.Stopping, "application exit");
        _runtime.Mark("chess", RuntimeServiceState.Stopping, "application exit");
        ShutdownInteractionSystem();
        _semanticMemory?.Dispose();
        _semanticMemory = null;
        _dialogue?.Dispose();
        _zeroChat?.Dispose();
        _ttsServer?.Dispose();
        _ttsServer = null;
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

    private static int TtsSmokePort()
    {
        var configured = System.Environment.GetEnvironmentVariable("CAISSA_TTS_SMOKE_PORT");
        return int.TryParse(configured, out var port) && port is > 0 and <= 65535 ? port : 18765;
    }

    private static string ResolveZeroVoiceId(string root)
    {
        foreach (var manifest in new[]
        {
            Path.Combine(root, "tts", "TTS_MANIFEST.json"),
            Path.Combine(root, "lore", "zero", "voice-manifest.json"),
        })
        {
            try
            {
                if (!File.Exists(manifest))
                {
                    continue;
                }

                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
                var voice = manifest.EndsWith("TTS_MANIFEST.json", StringComparison.OrdinalIgnoreCase)
                    ? json.RootElement.GetProperty("voice").GetProperty("id").GetString()
                    : json.RootElement.GetProperty("voice").GetString();
                if (!string.IsNullOrWhiteSpace(voice) &&
                    System.Text.RegularExpressions.Regex.IsMatch(voice, "^[a-z0-9][a-z0-9_-]{0,31}$"))
                {
                    return voice;
                }
            }
            catch (Exception error)
            {
                GD.PushWarning($"voice manifest could not be read at {manifest}: {error.Message}");
            }
        }

        return "sam";
    }

    private void ConfigureTtsSupervisor(string ttsUrl, string? configuredUrl)
    {
        if (!_ttsSmoke && !string.IsNullOrWhiteSpace(configuredUrl))
        {
            return;
        }

        if (!Uri.TryCreate(ttsUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
        {
            return;
        }

        var root = EngineLocator.RepositoryRoot;
        var python = ResolveConfiguredPath("CAISSA_TTS_PYTHON")
            ?? Path.Combine(root, "tts", "python", "python.exe");
        var script = ResolveConfiguredPath("CAISSA_TTS_SERVICE")
            ?? Path.Combine(root, "services", "tts", "app.py");
        var voiceDirectory = ResolveConfiguredPath("CAISSA_TTS_VOICE_DIR")
            ?? Path.Combine(root, "services", "tts", "voices");
        var modelCache = ResolveConfiguredPath("CAISSA_TTS_MODEL_CACHE")
            ?? Path.Combine(root, "tts", "models", "hf");
        var modelDirectory = ResolveConfiguredPath("CAISSA_TTS_MODEL_DIR")
            ?? ResolveTtsModelDirectory(root);
        if (!File.Exists(python) || !File.Exists(script) ||
            !Directory.Exists(voiceDirectory) || !Directory.Exists(modelCache) ||
            modelDirectory is null || !Directory.Exists(modelDirectory))
        {
            if (!OS.HasFeature("editor"))
            {
                GD.PushWarning("tts supervisor: bundled runtime files are incomplete; voice will use text-only fallback");
            }
            return;
        }

        try
        {
            _ttsServer = new LocalTtsServer(new LocalTtsServerOptions
            {
                BaseUrl = ttsUrl,
                PythonPath = python,
                ServiceScript = script,
                VoiceDirectory = voiceDirectory,
                ModelCache = modelCache,
                ModelDirectory = modelDirectory,
                OutputDirectory = ProjectSettings.GlobalizePath("user://tts/audio"),
                ForceStart = _ttsSmoke,
                LogPath = ResolveConfiguredPath("CAISSA_TTS_LOG"),
                Device = System.Environment.GetEnvironmentVariable("CAISSA_TTS_DEVICE") ?? "cuda",
            });
            GD.Print($"tts supervisor: python={python} service={script} url={ttsUrl}");
        }
        catch (Exception error)
        {
            GD.PushWarning($"tts supervisor unavailable: {error.Message}");
        }
    }

    private static string? ResolveTtsModelDirectory(string root)
    {
        var manifestPath = Path.Combine(root, "tts", "TTS_MANIFEST.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        try
        {
            using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
            var relative = manifest.RootElement
                .GetProperty("model")
                .GetProperty("snapshot_directory")
                .GetString();
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            {
                return null;
            }

            return Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception error)
        {
            GD.PushWarning($"TTS model manifest could not be read at {manifestPath}: {error.Message}");
            return null;
        }
    }

    private async Task<bool> EnsureTtsStartedAsync(CancellationToken cancellationToken = default)
    {
        if (_ttsServer is null)
        {
            _runtime.Mark("tts", RuntimeServiceState.Starting, "external loopback service");
            return true;
        }

        _runtime.Mark("tts", RuntimeServiceState.Starting, "bundled Chatterbox Turbo");
        try
        {
            var start = await _ttsServer.EnsureStartedAsync(cancellationToken);
            _runtime.Mark(
                "tts",
                RuntimeServiceState.Loading,
                $"owned={start.Owned} pid={start.ProcessId?.ToString() ?? "external"}",
                owned: start.Owned);
            GD.Print($"tts: owned={start.Owned} pid={start.ProcessId?.ToString() ?? "external"}");
            return true;
        }
        catch (Exception error)
        {
            _runtime.Mark("tts", RuntimeServiceState.Failed, Truncate(error.Message, 120));
            GD.PushWarning($"tts supervisor: {error.Message}");
            return false;
        }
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

    private void ConfigureSemanticMemory()
    {
        if (System.Environment.GetEnvironmentVariable("CAISSA_MEMORY_DISABLE") == "1") return;
        var root = EngineLocator.RepositoryRoot;
        var model = FirstExisting(Path.Combine(root, "models", "all-MiniLM-L6-v2-ggml-model-f16.gguf"));
        var cpu = FirstExisting(Path.Combine(root, "llama", "cpu", "llama-server.exe"),
            Path.Combine(root, "tools", "llama.cpp", "cpu", "llama-server.exe"));
        if (model is null || cpu is null)
        {
            GD.PushWarning("semantic memory model or CPU runtime missing; using existing recall");
            return;
        }
        try
        {
            _semanticMemory = new SemanticMemoryRuntime(
                ProjectSettings.GlobalizePath("user://zero/conversation.jsonl"),
                ProjectSettings.GlobalizePath("user://zero/semantic-memory-v1.json"),
                model, cpu, _chessKnowledge?.Passages ?? Array.Empty<ZeroChessKnowledgePassage>(),
                message => GD.PushWarning(message));
        }
        catch (Exception error) { GD.PushWarning($"semantic memory unavailable: {error.Message}"); }
    }

    private static string? ResolveConfiguredPath(string variable)
    {
        var configured = System.Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(configured) ? null : Path.GetFullPath(configured);
    }

    private static string? FirstExisting(params string[] paths) =>
        paths.FirstOrDefault(File.Exists);

    private async Task<bool> EnsureLlmStartedAsync(CancellationToken cancellationToken = default)
    {
        if (_llmServer is null)
        {
            _runtime.Mark(
                "llm",
                RuntimeServiceState.Starting,
                "external loopback service");
            return true;
        }

        _runtime.Mark("llm", RuntimeServiceState.Starting, "bundled llama.cpp");
        try
        {
            var start = await _llmServer.EnsureStartedAsync(cancellationToken);
            _runtime.Mark(
                "llm",
                RuntimeServiceState.Loading,
                $"backend={start.Backend} owned={start.Owned} pid={start.ProcessId?.ToString() ?? "external"}",
                owned: start.Owned);
            GD.Print(
                $"llm: backend={start.Backend} owned={start.Owned} pid={start.ProcessId?.ToString() ?? "external"}");
            return true;
        }
        catch (Exception error)
        {
            _runtime.Mark("llm", RuntimeServiceState.Failed, Truncate(error.Message, 120));
            GD.PushWarning($"llm supervisor: {error.Message}");
            return false;
        }
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    private async Task RunLlmSmokeAsync()
    {
        var exitCode = 1;
        var pid = string.Empty;
        try
        {
            if (System.Environment.GetEnvironmentVariable("CAISSA_PACKAGE_SMOKE") == "1")
            {
                await VerifyPackagedRuntimeAsync();
            }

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

    private async Task VerifyPackagedRuntimeAsync()
    {
        await VerifyPackagedTtsAsync();

        var root = EngineLocator.RepositoryRoot;
        var expectedProfile = Path.Combine(root, "smoke-profile");
        var database = ProjectSettings.GlobalizePath("user://rating.sqlite3");
        if (OS.HasFeature("editor") ||
            !Path.GetFullPath(database).StartsWith(
                expectedProfile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            System.IO.File.Exists(database))
        {
            throw new InvalidOperationException("package smoke requires a fresh, isolated rating database");
        }

        var position = new GameSession();
        var engine = await EnsureStockfishAsync()
            ?? throw new InvalidOperationException("packaged Stockfish did not start");
        var analysis = await engine.AnalyzeAsync(
            position.InitialFen, Array.Empty<string>(), StockfishAnalysisNodes);
        var score = ZeroStockfishAssessment.Build(
            analysis, 0, whiteToMove: true, playerIsWhite: true, elapsedMs: 0);
        if (!position.LegalUciMoves.Contains(analysis.BestMove) || score?.Score is null)
        {
            throw new InvalidOperationException("packaged Stockfish returned no legal move and usable score");
        }
        GD.Print($"package-smoke: stockfish=ok path={EngineLocator.StockfishPath}");

        position.Resign(true);
        const string player = "package-smoke-player";
        var snapshot = await _rating!.RecordAsync(new RatingRequest(
            "package-smoke-match", player, _bot.PoolOpponent, 0, "resignation",
            position.ToPgn(player, _bot.PoolOpponent)));
        var readBack = await _rating.SnapshotAsync(player);
        if (snapshot.RatedGames != 1 || readBack?.RatedGames != 1 ||
            readBack.Rating != snapshot.Rating || !double.IsFinite(snapshot.Rating) ||
            !System.IO.File.Exists(database))
        {
            throw new InvalidOperationException("packaged rating CLI did not record and read back the match");
        }
        GD.Print($"package-smoke: rating=ok path={EngineLocator.PackagedRatingPython} database={database}");
    }

    private async Task VerifyPackagedTtsAsync()
    {
        if (_ttsServer is null || _tts is null)
        {
            throw new InvalidOperationException("packaged Chatterbox runtime is missing");
        }

        var start = await _ttsServer.EnsureStartedAsync();
        var pid = start.ProcessId?.ToString() ?? "external";
        GD.Print($"tts-smoke: start pid={pid} owned={start.Owned} url={start.BaseUrl}");
        try
        {
            if (!start.Owned || start.ProcessId is null)
            {
                throw new InvalidOperationException("TTS smoke reused an external service");
            }
            if (!await _tts.IsReadyAsync())
            {
                throw new InvalidOperationException("bundled Chatterbox health check failed after startup");
            }

            var voices = await _tts.GetAvailableVoicesAsync();
            if (!voices.Contains(_zeroVoiceId, StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    $"packaged Chatterbox does not advertise the selected voice '{_zeroVoiceId}'");
            }

            var result = await _tts.SynthesizeAsync(
                "The packaged voice is ready.",
                _zeroVoiceId);
            if (!result.Ok || !TryReadPcm16Wav(result.Wav!, out var sampleRate))
            {
                throw new InvalidOperationException(
                    $"packaged Chatterbox did not return mono 24 kHz PCM16 audio: {result.Error ?? "invalid WAV"}");
            }

            if (sampleRate != 24_000)
            {
                throw new InvalidOperationException($"packaged Chatterbox returned {sampleRate} Hz instead of 24000 Hz");
            }

            GD.Print(
                $"package-smoke: tts=ok voice={_zeroVoiceId} sample_rate={sampleRate} bytes={result.Wav!.Length}");
        }
        finally
        {
            var stopped = await _ttsServer.StopAsync();
            GD.Print($"tts-smoke: child_stopped={(stopped ? "true" : "false")} pid={pid}");
        }
    }

    private static bool TryReadPcm16Wav(byte[] wav, out int sampleRate)
    {
        sampleRate = 0;
        if (wav.Length < 44 ||
            System.Text.Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" ||
            System.Text.Encoding.ASCII.GetString(wav, 8, 4) != "WAVE" ||
            System.Text.Encoding.ASCII.GetString(wav, 12, 4) != "fmt ")
        {
            return false;
        }

        var format = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20, 2));
        var channels = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22, 2));
        sampleRate = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4));
        var bitsPerSample = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(34, 2));
        return format == 1 && channels == 1 && bitsPerSample == 16;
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
        if (OS.IsDebugBuild() &&
            System.Environment.GetEnvironmentVariable("CAISSA_LEGACY_UI") == "1")
        {
            BuildLegacyUi();
            return;
        }

        BuildImmersiveUi();
    }

    private void BuildLegacyUi()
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

        left.AddChild(Text("A PIECE BETWEEN WORLDS", 25, Gold));
        left.AddChild(Text("Offline chess against calibrated characters.", 13, Muted));
        BuildPlayableStage(left);

        _exerciseBoardLabel = Text(string.Empty, 14, Gold);
        _exerciseBoardLabel.Visible = false;
        left.AddChild(_exerciseBoardLabel);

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
                button.AddThemeFontSizeOverride("font_size", 30);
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
        rightPanel.AddThemeStyleboxOverride("panel", Box(new Color(Panel), 12, 14));
        columns.AddChild(rightPanel);

        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 7);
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
        newGame.Pressed += OnNewGamePressed;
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

        _coachingPicker = new OptionButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _coachingPicker.AddItem("Coaching: normal");
        _coachingPicker.AddItem("Coaching: reduced unsolicited");
        _coachingPicker.AddItem("Coaching: requested only");
        _coachingPicker.Selected = _coachingSettings.Mode switch
        {
            ZeroCoachingMode.Reduced => 1,
            ZeroCoachingMode.RequestedOnly => 2,
            _ => 0,
        };
        _coachingPicker.AddThemeFontSizeOverride("font_size", 11);
        _coachingPicker.ItemSelected += OnCoachingModeSelected;
        right.AddChild(_coachingPicker);

        right.AddChild(Text("ASK ZERO", 11, Muted));
        _zeroPhaseLabel = Text("phase: loading…", 11, Muted);
        _zeroPhaseLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_zeroPhaseLabel);

        _zeroTaskLabel = Text("task: loading…", 11, Gold);
        _zeroTaskLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_zeroTaskLabel);

        _skipIntroButton = TextButton("Skip introduction", new Color("#2f2822"), new Color(Ink));
        _skipIntroButton.CustomMinimumSize = new Vector2(0, 28);
        _skipIntroButton.AddThemeFontSizeOverride("font_size", 11);
        _skipIntroButton.Visible = false;
        _skipIntroButton.Pressed += SkipZeroIntroduction;
        right.AddChild(_skipIntroButton);

        _dismissLessonButton = TextButton(
            "Dismiss lesson",
            new Color("#2f2822"),
            new Color(Ink));
        _dismissLessonButton.CustomMinimumSize = new Vector2(0, 28);
        _dismissLessonButton.AddThemeFontSizeOverride("font_size", 11);
        _dismissLessonButton.Visible = false;
        _dismissLessonButton.Pressed += DismissActiveLesson;
        right.AddChild(_dismissLessonButton);

        _zeroLog = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollFollowing = true,
            FitContent = false,
            CustomMinimumSize = new Vector2(0, 88),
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
        _zeroInput.FocusEntered += OnZeroChatFocused;
        _zeroInput.TextSubmitted += _ => OnZeroChatSubmitted();
        chatRow.AddChild(_zeroInput);

        _zeroSend = TextButton("Ask", new Color(Gold), new Color("#1a1613"));
        _zeroSend.CustomMinimumSize = new Vector2(74, 36);
        _zeroSend.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _zeroSend.Disabled = _narrative is null || _zeroChat is null;
        _zeroSend.Pressed += OnZeroChatSubmitted;
        chatRow.AddChild(_zeroSend);

        BuildQuestionControls(right);
        BuildEducationDebugPanel(right);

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
            CustomMinimumSize = new Vector2(0, 100),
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

    /// <summary>An explicit new game cancels any unfinished lesson and checkpoint.</summary>
    private void OnNewGamePressed()
    {
        if (_prologueLock is not null || _narrative?.Progress.IsComplete == true) return;
        AbandonLiveLesson("new-game");
        StartNewGame();
    }

    private void AbandonLiveLesson(string reason)
    {
        if (_lessonState is { } state)
        {
            GD.Print(
                $"authored-lesson: abandoned concept={state.ConceptId} " +
                $"node={state.Node} reason={reason}");
        }

        _lessonState = null;
        _lessonInteractionId = null;
        _lessonStage = null;
        _lessonRequestInFlight = false;
        _lessonAnswerInFlight = false;
        _pendingConceptIntroduction = null;
        _lessonInstanceId = null;
        _lessonQuizBeatId = null;
        _lessonQuestionAssisted = false;
        _lessonAssistanceEventIds = Array.Empty<string>();
        ClearLessonCheckpoint();
        _checkpointRestoreAttempted = true;
    }

    private FinishedGameSaveState _finishedSaveState = new();
    private bool _finishedRatingStarted;
    private Task? _ratingTask;
    private string? _finishedPgn;
    private ActiveMatchCheckpointStore? _activeMatchStore;
    private bool _activeMatchSaveAvailable = true;
    private string? _activeMatchLoadError;
    private bool _activeMatchWriteFailed;
    private bool _resumedCurrentMatch;
    private bool _returnedToGame;
    private bool _returnedAfterLongBreak;
    private ZeroVisitStore? _visitStore;
    private DateTimeOffset? _startupReturnAtUtc;
    private ZeroStoryBeatStore? _storyBeats;
    private bool _storyBeatsUnavailable;
    private bool _storyBeatRequested;
    private bool _storyBeatInFlight;
    private string? _storyBeatDeliveredMatch;

    private void RecordPrologueOpeningDelivery(CharacterInteractionResult result)
    {
        if (!result.Completed || result.SessionId != _matchId || !_activeMatchSaveAvailable || _storyBeatsUnavailable ||
            result.AuthoredSourceId != "sequence:zero-introduction:EP-INTRO-02") return;
        try
        {
            _storyBeats ??= new ZeroStoryBeatStore(Path.Combine(StoryDataDirectory, "story-beats.json"), _catalog.PlayerId);
            _storyBeats.RecordDelivered("EP-INTRO-02");
        }
        catch (Exception error)
        {
            _storyBeatsUnavailable = true;
            GD.PushWarning($"Zero story beats unavailable; existing receipts kept: {error.Message}");
            AppendZeroNotice("Zero could not save story progress. Your existing story data was kept.");
        }
    }

    private bool DeliverPendingStoryBeat(bool allowPrologueEnd = false)
    {
        if (!_activeMatchSaveAvailable || _narrative is null || _storyBeatsUnavailable ||
            (_narrative.Progress.IsComplete && !allowPrologueEnd)) return false;
        if (!allowPrologueEnd)
        {
            _storyBeatRequested = true;
            return true;
        }
        try
        {
            var directory = OS.HasFeature("editor")
                ? Path.Combine(EngineLocator.RepositoryRoot, "data", "zero")
                : ProjectSettings.GlobalizePath("user://zero");
            _storyBeats ??= new ZeroStoryBeatStore(Path.Combine(directory, "story-beats.json"), _catalog.PlayerId);
            var beat = ZeroStoryBeats.Next(_narrative.Progress, _narrative.Disclosure, _storyBeats.Delivered);
            if (beat is null) return false;
            AppendZeroLine("Zero", beat.Text);
            _storyBeats.RecordDelivered(beat.Id);
            return true;
        }
        catch (Exception error)
        {
            _storyBeatsUnavailable = true;
            GD.PushWarning($"Zero story beats unavailable; existing receipts kept: {error.Message}");
            AppendZeroNotice("Zero could not save story progress. Your existing story data was kept.");
        }
        return false;
    }

    // A requested beat waits for an idle conversation or the end-of-game pause.
    // Only completion creates a receipt; interrupted lines remain eligible.
    private async Task PumpPendingStoryBeatAsync()
    {
        if (!_storyBeatRequested || _storyBeatInFlight || _storyBeatsUnavailable ||
            !_activeMatchSaveAvailable || _narrative is null || _narrative.Progress.IsComplete ||
            _interactions is null || _interactions.HasActive || _interactions.QueueDepth > 0 ||
            _introductionPlaying || _storyBeatDeliveredMatch == _matchId ||
            (!_finished && _stageView?.Stage?.CurrentPov != StagePov.SeatedTrainer)) return;
        _storyBeatRequested = false;
        _storyBeatInFlight = true;
        try
        {
            _storyBeats ??= new ZeroStoryBeatStore(Path.Combine(StoryDataDirectory, "story-beats.json"), _catalog.PlayerId);
            var beat = ZeroStoryBeats.Next(_narrative.Progress, _narrative.Disclosure, _storyBeats.Delivered);
            if (beat is null) return;
            var session = _matchId;
            var request = BuildInteractionRequest(DialogueTrigger.AuthoredSequence, CharacterQuestionKind.None,
                beat.Id, beat.Text, significant: true, requireRevision: false) with
            {
                ProviderPreference = DialogueProviderPreference.Authored,
                ProviderContext = new AuthoredBeatContext("prologue-story", "", new AuthoredBeat
                {
                    BeatId = beat.Id, ClipId = beat.Id, Text = beat.Text, Emotion = "neutral", Intent = "statement"
                }, TextOnly: true),
                MaxSpeechWords = 0,
                MaxSpeechCharacters = 600,
            };
            var result = await _interactions.RequestAsync(request);
            if (result.Completed && result.SessionId == session && _matchId == session &&
                result.AuthoredSourceId == $"sequence:prologue-story:{beat.Id}")
            {
                _storyBeats.RecordDelivered(beat.Id);
                _storyBeatDeliveredMatch = session;
            }
        }
        catch (Exception error)
        {
            _storyBeatsUnavailable = true;
            GD.PushWarning($"Zero story beats unavailable; existing receipts kept: {error.Message}");
            AppendZeroNotice("Zero could not save story progress. Your existing story data was kept.");
        }
        finally { _storyBeatInFlight = false; }
    }

    private void SaveVisitTime()
    {
        if (_visitStore is null) return;
        try { _visitStore.Save(DateTimeOffset.UtcNow); }
        catch (Exception error) { GD.PushWarning($"Zero visit time could not be saved: {error.Message}"); }
    }

    private void SaveActiveMatch()
    {
        if (!_activeMatchSaveAvailable || _activeMatchStore is null || _session is null) return;
        try
        {
            var termination = _session.IsOver ? _session.Result(_playerIsWhite).Termination : null;
            _activeMatchStore.Save(new ActiveMatchCheckpoint(
                1, _matchId, _catalog.PlayerId, _bot.Id, _session.InitialFen,
                _session.UciMoves.ToArray(), _session.Fen, _playerIsWhite,
                _assistanceUsedThisGame, _assistanceLevelThisGame,
                termination == "resignation" ? "resignation" : null, DateTimeOffset.UtcNow, _finishedPgn));
            if (_activeMatchWriteFailed && _zeroLog is not null)
                AppendZeroNotice("Saving the current game is working again.");
            _activeMatchWriteFailed = false;
        }
        catch (Exception error)
        {
            GD.PushWarning($"Active match could not be saved: {error.Message}");
            if (!_activeMatchWriteFailed && _zeroLog is not null)
                AppendZeroNotice("The current game could not be saved. Check available storage and permissions.");
            _activeMatchWriteFailed = true;
        }
    }

    private void StartOrResumeGame()
    {
        if (OS.IsDebugBuild() && new[] { "CAISSA_ZERO_AUTO_ASK", "CAISSA_ZERO_AUTO_MOVE", "CAISSA_ZERO_AUTO_REQUEST", "CAISSA_ZERO_START_FEN", "CAISSA_STRESS_SECONDS", "CAISSA_UI_REVIEW", "CAISSA_PERF_SAMPLE" }
            .Any(name => !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(name))))
        {
            _activeMatchSaveAvailable = false;
            StartGame(null);
            return;
        }
        try
        {
            var path = OS.HasFeature("editor")
                ? Path.Combine(EngineLocator.RepositoryRoot, "data", "zero", "active-match.json")
                : ProjectSettings.GlobalizePath("user://zero/active-match.json");
            try
            {
                _visitStore = new ZeroVisitStore(Path.Combine(Path.GetDirectoryName(path)!, "last-visit.json"));
                _startupReturnAtUtc = _visitStore.Load();
                SaveVisitTime();
            }
            catch (Exception error)
            {
                _visitStore = null;
                GD.PushWarning($"Zero visit time could not be restored; file retained: {error.Message}");
            }
            _activeMatchStore = new ActiveMatchCheckpointStore(path);
            var saved = _activeMatchStore.Load();
            if (saved is not null &&
                (saved.PlayerId != _catalog.PlayerId || !_catalog.Bots.Any(bot => bot.Id == saved.BotId)))
                throw new InvalidDataException("The saved player or opponent is not in the current catalog.");
            StartGame(saved);
        }
        catch (Exception error)
        {
            _activeMatchSaveAvailable = false;
            _activeMatchLoadError = error.Message;
            GD.PushWarning($"Active match could not be restored; checkpoint retained: {error.Message}");
            StartGame(null);
        }
    }

    private void StartNewGame()
    {
        if (_prologueLock is not null || _narrative?.Progress.IsComplete == true)
        {
            AppendZeroNotice("The prologue assessment is complete.");
            return;
        }
        _pendingBotMove = null;
        StartGame(null);
    }

    private void StartGame(ActiveMatchCheckpoint? saved)
    {
        _resumedCurrentMatch = saved is not null;
        var returnedAt = saved?.SavedAtUtc ?? _startupReturnAtUtc;
        _returnedToGame = returnedAt is not null ||
            (_activeMatchSaveAvailable && (_narrative?.Progress.GamesCompleted ?? 0) > 0 && _generation == 0);
        _returnedAfterLongBreak = returnedAt is not null && DateTimeOffset.UtcNow - returnedAt.Value >= TimeSpan.FromDays(7);
        _startupReturnAtUtc = null;
        if (_nextGameButton is not null) _nextGameButton.Visible = false;
        if (_retryMatchSaveButton is not null) _retryMatchSaveButton.Visible = false;
        _finishedSaveState = new FinishedGameSaveState();
        _finishedRatingStarted = false;
        _finishedPgn = saved?.CompletionPgn;
        _generation++;
        var oldEngine = _engine;
        _engine = null;
        if (oldEngine is not null)
        {
            _ = oldEngine.DisposeAsync().AsTask();
        }

        if (saved is not null)
        {
            _bot = _catalog.Bots.First(bot => bot.Id == saved.BotId);
            _opponentPicker.Select(_catalog.Bots.ToList().FindIndex(bot => bot.Id == saved.BotId));
        }
        _session = saved is null ? CreateStartSession() : ActiveMatchCheckpointStore.Restore(saved);
        // A debug start FEN may give the move to either side; the player takes
        // the side to move, so the table is never waiting on a move nobody owns.
        _playerIsWhite = saved?.PlayerIsWhite ?? _session.WhiteToMove;
        _selected = null;
        _targets.Clear();
        _busy = false;
        _finished = false;
        _lastPlayerMove = null;
        _lastBotMove = null;
        _matchId = saved?.MatchId ?? $"game-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        _uiEvents.Clear();
        _uiEventCounts.Clear();
        _uiSequence = 0;
        _uiClock.Restart();
        _lastStockfishAnalysis = null;
        _lastTacticalConfirmation = null;
        _lastRatingSnapshot = null;
        _analysisBeforePlayerMove = null;
        _fenBeforePlayerMove = null;
        _playerMoveAssistanceLevel = ZeroAssistanceLevel.None;
        _assessmentTracker = new ZeroAssessmentTracker(_matchId);
        _currentObservations = Array.Empty<ZeroObservation>();
        _assistanceUsedThisGame = saved?.AssistanceUsed ?? false;
        _assistanceLevelThisGame = saved?.AssistanceLevel ?? ZeroAssistanceLevel.None;
        _activeAssistanceLevel = ZeroAssistanceLevel.None;
        _stockfishRequest++;
        ResetCurriculumForGame();
        BeginInteractionSession();
        if (saved is not null)
        {
            _boardRevision = _session.Ply;
            _interactions?.UpdateBoardRevision(_boardRevision);
            _authoredReactions?.UpdateBoardRevision(_boardRevision);
        }

        RecordUiEvent(saved is null ? "game_start" : "game_resumed", detail: _bot.Label);

        _log.Clear();
        _zeroLog.Clear();
        _moveLedgerView?.Clear();
        _moveLedgerHasMoves = false;
        _recentMoveRows.Clear();
        _recentMoveView?.SetText(
            $"Opening position · {(_playerIsWhite ? "White" : "Black")} to move.");
        if (saved is not null)
        {
            var firstWhite = saved.InitialFen.Split(' ')[1] == "w";
            foreach (var move in _session.MoveHistory)
            {
                var moverWhite = ((move.Ply - 1) % 2 == 0) == firstWhite;
                if (moverWhite == _playerIsWhite) _lastPlayerMove = move;
                else _lastBotMove = move;
                AppendMove(moverWhite == _playerIsWhite ? "You" : _bot.Label, move);
            }
            _playerMovesThisGame = _session.MoveHistory.Count(move =>
                (((move.Ply - 1) % 2 == 0) == firstWhite) == _playerIsWhite);
            var recentConversation = ConversationIndex()?.RecentForGame(saved.MatchId);
            if (recentConversation is not null)
            {
                _restoringConversation = true;
                foreach (var turn in recentConversation)
                {
                    AppendZeroLine("You", turn.PlayerText);
                    if (!string.IsNullOrWhiteSpace(turn.ZeroReply)) AppendZeroLine("Zero", turn.ZeroReply);
                }
                _restoringConversation = false;
            }
        }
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
        if (_activeMatchLoadError is not null)
            AppendZeroNotice("Your saved game could not be opened. The original save was kept; new match saving is disabled until it is repaired.");
        if (_narrative?.Progress.IsComplete == true || HasPrologueLockMarker())
        {
            if (saved is not null && _session.IsOver && _narrative?.Progress.IsComplete == true && !HasPrologueLockMarker()) _ = FinishGameAsync();
            else ShowPrologueEnding();
            return;
        }
        _ = RefreshStockfishAsync();
        if (!_returnedToGame) _ = StartZeroConversationAsync();
        else
        {
            var phase = _narrative?.Progress.Phase ?? NarrativePhase.Contact;
            AppendZeroLine("Zero", ZeroNarrativeMoments.ReturnGreeting(phase,
                returnedAt is null ? TimeSpan.Zero : DateTimeOffset.UtcNow - returnedAt.Value,
                resumingMatch: saved is not null));
        }
        DeliverPendingStoryBeat();
        if (saved is null) SaveActiveMatch();
        else if (_session.IsOver) _ = FinishGameAsync();
        else if (_session.WhiteToMove != _playerIsWhite) _ = BotTurnAsync();
        _ = MaybeAutoAskAsync();
        _ = MaybeAutoMoveAsync();
        _ = MaybeRunUiReviewAsync();
        _ = MaybeRunVoiceCacheProbeAsync();
        _ = MaybeRunStressAsync();
    }

    /// <summary>
    /// Start from the normal position, or a debug-only position when
    /// <c>CAISSA_ZERO_START_FEN</c> is set; the player takes the side to move.
    /// An invalid FEN is reported and never blocks play.
    /// </summary>
    private GameSession CreateStartSession()
    {
        var fen = OS.IsDebugBuild()
            ? _educationStartFen ??
                System.Environment.GetEnvironmentVariable("CAISSA_ZERO_START_FEN")
            : null;
        if (string.IsNullOrWhiteSpace(fen))
        {
            return new GameSession();
        }

        try
        {
            return new GameSession(fen);
        }
        catch (Exception error)
        {
            GD.PushWarning($"CAISSA_ZERO_START_FEN rejected: {error.Message}");
            return new GameSession();
        }
    }

    private void OnOpponentSelected(long index)
    {
        if (_prologueLock is not null || _narrative?.Progress.IsComplete == true) return;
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
        SaveActiveMatch();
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
        OnInteractionVoiceToggled(enabled);
        MarkPlayerActivity();
    }

    private void OnSquarePressed(int square)
    {
        MarkPlayerActivity();
        if (_exerciseBoard is not null || _busy || _finished || _session.IsOver)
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
            CapturePlayerMoveStart();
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
            OnBoardChanged(playerMove: true, outcome);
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

    private (int Generation, BotPreset Bot, string Move)? _pendingBotMove;

    private bool ConversationHoldsBotMove() =>
        _stageView?.Stage?.CurrentPov == StagePov.SeatedTrainer ||
        (_zeroInput?.HasFocus() ?? false) || _zeroBusy || _introductionPlaying ||
        _interactions?.ActiveSnapshot?.Trigger is DialogueTrigger.DirectQuestion or
            DialogueTrigger.AssistanceRequest or DialogueTrigger.AuthoredSequence ||
        (_lessonInteractionId is not null && _interactions?.ActiveSnapshot?.InteractionId == _lessonInteractionId);

    private void TryCommitPendingBotMove()
    {
        if (_pendingBotMove is not { } pending) return;
        if (pending.Generation != _generation || _finished)
        {
            _pendingBotMove = null;
            return;
        }
        if (ConversationHoldsBotMove()) return;
        _pendingBotMove = null;
        MoveOutcome outcome;
        try { outcome = _session.ApplyUci(pending.Move); }
        catch (Exception error)
        {
            SetBusy(false, $"Engine returned an illegal move ({pending.Move}): {error.Message}");
            return;
        }
        _lastBotMove = outcome;
        AppendMove(pending.Bot.Label, outcome);
        UpdateBoard();
        OnBoardChanged(playerMove: false, outcome);
        _ = RefreshStockfishAsync();
        if (_session.IsOver) { _ = FinishGameAsync(); return; }
        SetBusy(false, "Your move.");
    }

    private async Task BotTurnAsync()
    {
        var generation = _generation;
        var session = _session;
        var bot = _bot;
        SetBusy(true, $"{bot.Label} is thinking…");
        _runtime.Mark("chess", RuntimeServiceState.Starting, bot.Label);

        try
        {
            var engine = await EnsureEngineAsync(bot);
            _runtime.Mark("chess", RuntimeServiceState.Ready, $"{bot.Label} UCI");
            var history = session.UciMoves.ToArray();
            var best = await engine.BestMoveAsync(session.InitialFen, history, bot.Nodes);

            Callable.From(() =>
            {
                if (generation != _generation)
                {
                    return;
                }

                _pendingBotMove = (generation, bot, best);
                if (ConversationHoldsBotMove())
                    SetBusy(true, "Game paused for conversation. Select Board to continue.");
                TryCommitPendingBotMove();
            }).CallDeferred();
        }
        catch (Exception error)
        {
            _runtime.Mark("chess", RuntimeServiceState.Failed, Truncate(error.Message, 120));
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

    private Task FinishGameAsync()
    {
        if (_finished)
        {
            return Task.CompletedTask;
        }

        _finished = true;
        _resignButton.Disabled = true;
        _pendingPlayerCommentary = null;
        var result = _session.Result(_playerIsWhite);
        RecordUiEvent("game_finished", detail: result.ResultText);
        _status.Text = result.PlayerWon == true
            ? "You win."
            : result.PlayerWon == false
                ? "You lose."
                : "Draw.";

        AppendLog("Result", $"{result.ResultText}  ({result.Termination})");
        _finishedPgn ??= _session.ToPgn("Player", _bot.Label);
        SaveActiveMatch();
        SaveFinishedGame(result);
        if (_nextGameButton is not null)
            _nextGameButton.Visible = _finishedSaveState.TrainingRecorded && _narrative?.Progress.IsComplete != true;
        if (_narrative?.Progress.IsComplete != true) _ = RequestZeroMatchCompletionAsync(result);

        return Task.CompletedTask;
    }

    private void RetryFinishedGameSave()
    {
        if (!_finished) return;
        _narrative ??= TryCreateNarrativeBackend();
        SaveFinishedGame(_session.Result(_playerIsWhite));
    }

    private void SaveFinishedGame(GameResult result)
    {
        var pgn = _finishedPgn ??= _session.ToPgn("Player", _bot.Label);
        var saved = _finishedSaveState.TrySave(() => ArchiveMatch(pgn, result), RecordTrainingGame);
        if (!_finishedSaveState.Archived)
        {
            AppendZeroNotice("The game could not be saved. Retry saving before starting another game.");
            if (_retryMatchSaveButton is not null) _retryMatchSaveButton.Visible = true;
            return;
        }

        if (_retryMatchSaveButton is not null) _retryMatchSaveButton.Visible = !saved;
        if (saved) AppendZeroNotice("Game and training progress saved.");
        if (saved && _activeMatchSaveAvailable && _narrative?.Progress.IsComplete != true)
        {
            try { _activeMatchStore?.Clear(); }
            catch (Exception error) { GD.PushWarning($"Completed match checkpoint could not be cleared: {error.Message}"); }
        }

        if (saved && _narrative?.Progress.IsComplete == true) ShowPrologueEnding();
        else if (_nextGameButton is not null) _nextGameButton.Visible = saved;

        if (!_finishedRatingStarted && result.PlayerScore is { } score && _rating is not null)
        {
            _finishedRatingStarted = true;
            var receivedAssistance = _assistanceJournal?.Events.Any(item =>
                string.Equals(item.GameId, _matchId, StringComparison.Ordinal) &&
                item.Lifecycle == ZeroAssistanceLifecycle.Exposed) ?? _assistanceUsedThisGame;
            if (receivedAssistance)
            {
                // Phase 5: a result produced with disclosed assistance remains a
                // training result. It must not silently enter the competitive
                // Glicko-2 sample; unassisted games keep the existing behaviour.
                _ratingLabel.Text = "Rating not updated — assistance was used in this game.";
            }
            else
            {
                _ratingTask = RateAsync(score, result.Termination, pgn);
            }
        }

    }

    private void ShowPrologueEnding()
    {
        _interactions?.CancelAll("prologue-complete", pumpQueue: false);
        try { PersistPrologueLockMarker(); }
        catch (Exception error) { GD.PushWarning($"Prologue lock marker could not be saved: {error.Message}"); }
        _finished = true;
        _resignButton.Disabled = true;
        if (_nextGameButton is not null) _nextGameButton.Visible = false;
        _status.Text = "Prologue complete.";
        if (!DeliverPendingStoryBeat(allowPrologueEnd: true))
            AppendZeroLine("Zero", ZeroStoryBeats.PrologueEndText);
        UpdateZeroPhaseLabel();
        ShowPrologueLock();
    }

    private async Task RateAsync(double score, string termination, string pgn)
    {
        var generation = _generation;
        try
        {
            var snapshot = await _rating!.RecordAsync(new RatingRequest(
                _matchId,
                _catalog.PlayerId,
                _bot.PoolOpponent,
                score,
                termination,
                pgn));

            Callable.From(() => { if (generation == _generation) ShowSnapshot(snapshot); }).CallDeferred();
        }
        catch (Exception error)
        {
            Callable.From(() => { if (generation == _generation) _ratingLabel.Text = $"Rating unavailable: {error.Message}"; }).CallDeferred();
        }
    }

    private async Task RefreshRatingAsync()
    {
        var generation = _generation;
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
            {
                if (generation == _generation) _ratingLabel.Text = $"Rating unavailable: {error.Message}";
            }).CallDeferred();
            return;
        }

        Callable.From(() =>
        {
            if (generation != _generation) return;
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
        RememberRatingSnapshot(snapshot);
        var interval = snapshot.Interval95.Count >= 2
            ? $" · 95% {snapshot.Interval95[0]:0}–{snapshot.Interval95[1]:0}"
            : string.Empty;
        var state = snapshot.Provisional ? "provisional" : "established";
        _ratingLabel.Text =
            $"Rating {snapshot.Rating:0} ± {snapshot.RatingDeviation:0}{interval}\n" +
            $"{snapshot.RatedGames} rated game(s) · {state} · in-game scale";
    }

    private bool RecordTrainingGame()
    {
        var conceptRecorded = true;
        try
        {
            _conceptLedger?.RecordCompletedGame(_matchId);
        }
        catch (Exception error)
        {
            GD.PushWarning($"concept ledger write failed: {error.Message}");
            conceptRecorded = false;
        }

        if (_narrative is null)
        {
            AppendZeroNotice("Zero's training ledger is unavailable. Retry saving before starting another game.");
            return false;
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
            if (snapshot.Recorded && ZeroNarrativeMoments.AfterGame(snapshot) is { } moment)
            {
                AppendZeroLine("Zero", moment);
            }
            DeliverPendingStoryBeat();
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
            if (!conceptRecorded) AppendZeroNotice("The lesson ledger could not be saved. Retry saving this game.");
            return conceptRecorded;
        }
        catch (Exception error)
        {
            GD.PushWarning($"could not record Zero training game: {error.Message}");
            AppendZeroNotice("The game was saved, but training progress could not be recorded. Retry saving this game.");
            return false;
        }
    }

    private void OnZeroChatSubmitted()
    {
        if (_prologueLock is not null || _narrative?.Progress.IsComplete == true) return;
        _stageView?.SetCameraPov(StagePov.SeatedTrainer);
        var origin = _answerOriginOverride;
        _answerOriginOverride = ZeroAnswerOrigin.ProductionPlayer;
        if (origin == ZeroAnswerOrigin.ProductionPlayer && _educationDebugProfileActive)
        {
            origin = ZeroAnswerOrigin.DebugPlayer;
        }

        var hintRequest = ZeroHintRequest.Classify(_zeroInput.Text);
        if (hintRequest == ZeroHintRequestKind.None && _hintOfferMatch == _matchId &&
            _session is not null && _hintOfferFen == _session.Fen && ZeroHintRequest.IsAffirmative(_zeroInput.Text))
            hintRequest = ZeroHintRequestKind.SpecificMove;
        _hintOfferMatch = null;
        _hintOfferFen = null;
        if (hintRequest != ZeroHintRequestKind.None)
        {
            if (_lessonState?.Node == ZeroLessonNode.ExerciseAwaiting || LessonAwaitingAnswer)
            {
                AppendZeroNotice("Finish or dismiss the current lesson before asking for a board hint.");
                return;
            }
            var detail = hintRequest == ZeroHintRequestKind.SpecificMove
                ? ZeroAssistanceLevel.RecommendedMove : ZeroAssistanceLevel.DirectionalHint;
            _ = SubmitZeroQuestionAsync(CharacterQuestionKind.Hint, _zeroInput.Text,
                recordConversation: origin == ZeroAnswerOrigin.ProductionPlayer, assistanceOverride: detail);
            return;
        }

        if (_lessonState?.Node == ZeroLessonNode.ExerciseAwaiting)
        {
            _ = SubmitExerciseAnswerAsync(_zeroInput.Text, origin);
            return;
        }

        if (LessonAwaitingAnswer)
        {
            _ = SubmitLessonAnswerAsync(_zeroInput.Text, origin);
            return;
        }

        if (TryHandleEducationRequest(_zeroInput.Text, origin))
        {
            _zeroInput.Text = string.Empty;
            return;
        }

        _ = SubmitZeroQuestionAsync(CharacterQuestionKind.Freeform, _zeroInput.Text,
            recordConversation: origin == ZeroAnswerOrigin.ProductionPlayer);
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
        RefreshLoreArchive();
        var assessment = _narrative.FinalAssessment;
        var prefix = _zeroBusy ? "Zero is thinking… · " : string.Empty;
        _zeroPhaseLabel.Text =
            $"{prefix}{progress.Phase} · {progress.GamesCompleted}/{progress.TotalGames} games · " +
            $"{progress.Wins}W {progress.Draws}D {progress.Losses}L · " +
            $"{_journal.Entries.Count} journal topics" +
            InteractionStatusSuffix();
        _zeroTaskLabel.Text = progress.IsComplete
            ? "Prologue complete. Please send the entire file to Coty."
            : assessment is { } final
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
        if (progress.IsComplete)
        {
            _zeroInput.Editable = false;
            _zeroSend.Disabled = true;
        }
        else if (!_zeroBusy)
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

        var disclosure = _narrative?.Disclosure;
        return disclosure?.TaskAvailable == true && disclosure.Task is { } pending
            ? $"There you are, Uncle Rad. {pending.Instruction}"
            : "There you are, Uncle Rad. Ready when you are.";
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

    private ObservationSnapshot? BuildZeroObservation(
        ZeroCanonFacts canon,
        string question,
        ZeroAssistanceLevel assistanceLevel = ZeroAssistanceLevel.None)
    {
        try
        {
            var over = _finished || _session.IsOver;
            var result = over ? _session.Result(_playerIsWhite) : null;
            // Keep the observation bounded. The authoritative full game remains
            // in GameSession/PGN; the model gets the recent plies plus the current
            // FEN, legal moves and referee facts.
            var moves = _session.MoveHistory
                .TakeLast(MaxObservationPlies)
                .Select(ToZeroMove)
                .ToArray();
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
            var availablePoses = ZeroPoseRegistry.Options(_zeroPoses);
            var verifiedObservations = CurrentObservations()
                .Where(item => item.SessionId == _matchId && item.BoardRevision == _session.Ply)
                .ToArray();
            var assessment = BuildPlayerAssessment();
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
                BuildZeroPlayerStats(),
                canon,
                new ZeroCommentaryContext(
                    topics,
                    null,
                    availablePoses,
                    0,
                    false,
                    HintMode.None,
                    CommentaryFrequency.Normal,
                    question,
                    assistanceLevel),
                verifiedObservations,
                assessment);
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

    private Task RefreshStockfishAsync() => _stockfishRefreshTask = RunStockfishRefreshAsync();

    private async Task RunStockfishRefreshAsync()
    {
        if (_stockfishUnavailable || _session is null)
        {
            return;
        }

        var generation = _generation;
        var session = _session;
        var ply = session.Ply;
        var request = ++_stockfishRequest;
        var result = await TryAnalyzeStockfishAsync(session, ply, request, generation);

        Callable.From(() =>
        {
            if (generation != _generation ||
                request != _stockfishRequest ||
                _session is null ||
                _session.Ply != ply)
            {
                return;
            }

            _lastStockfishAnalysis = result.Analysis;
            _lastTacticalConfirmation = result.Confirmation;
            _currentObservations = WithEngineConfirmation(_currentObservations);
            if (result.Analysis is not null &&
                _lastPlayerMove is { } completedMove &&
                completedMove.Ply == ply &&
                _assessmentTracker is not null)
            {
                RecordMoveQuality(completedMove, result.Analysis);
            }
        }).CallDeferred();
    }

    private async Task<(ZeroAnalysisFacts? Analysis, ZeroTacticalEngineConfirmation? Confirmation)>
        TryAnalyzeStockfishAsync(GameSession session, int ply, int request, int generation)
    {
        var whiteToMove = session.WhiteToMove;
        var playerIsWhite = _playerIsWhite;
        var initialFen = session.InitialFen;
        var analyzedFen = session.Fen;
        var moves = session.UciMoves.ToArray();
        var legalMoves = session.LegalUciMoves.ToArray();
        var engine = await EnsureStockfishAsync();
        if (engine is null)
        {
            return (null, null);
        }

        var clock = Stopwatch.StartNew();
        try
        {
            var analysis = await engine.AnalyzeAsync(
                initialFen,
                moves,
                StockfishAnalysisNodes);
            clock.Stop();
            var facts = ZeroStockfishAssessment.Build(
                analysis,
                ply,
                whiteToMove,
                playerIsWhite,
                clock.ElapsedMilliseconds);
            var confirmation = ZeroTacticalEngineConfirmation.Build(
                analysis,
                $"stockfish-{request}",
                generation,
                analyzedFen,
                expectedFen: null,
                legalMoves,
                ExpectedTacticalSearchSettings);
            return (facts is null ? null : facts with { Fen = analyzedFen }, confirmation);
        }
        catch (Exception error)
        {
            GD.PushWarning($"zero stockfish analysis failed: {error.Message}");
            return (null, null);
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

    private static string TrainingLine(ZeroTrainingProgress progress) =>
        $"{progress.GamesCompleted}/{progress.TotalGames} games · " +
        $"{progress.Phase} · {progress.Wins}W {progress.Draws}D {progress.Losses}L · " +
        $"{progress.Focus}";

    private void LoadZeroPoseRegistry()
    {
        try
        {
            _zeroPoses = ZeroPoseRegistry.Load(EngineLocator.ZeroPoseConfig);
            GD.Print($"zero poses: {_zeroPoses.Count} registered");
        }
        catch (Exception error)
        {
            _zeroPoses = Array.Empty<PoseRegistryEntry>();
            GD.PushWarning($"zero pose registry unavailable: {error.Message}");
        }
    }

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

    /// <summary>
    /// Load the per-profile educational ledgers. Failure degrades teaching to a
    /// dormant state; it never blocks play or turns a model answer into evidence.
    /// </summary>
    private void TryCreateEducationalBackends()
    {
        try
        {
            var directory = OS.HasFeature("editor")
                ? Path.Combine(EngineLocator.RepositoryRoot, "data", "zero")
                : ProjectSettings.GlobalizePath("user://zero");
            Directory.CreateDirectory(directory);
            var profileId = _catalog.PlayerId;
            _conceptLedger = new ZeroConceptLedger(
                Path.Combine(directory, "concept-ledger.json"),
                profileId);
            _assistanceJournal = new ZeroAssistanceJournal(
                Path.Combine(directory, "assistance-journal.json"),
                profileId);
            foreach (var concept in ZeroConceptCatalog.All)
            {
                _conceptLedger.EnsureConcept(concept);
            }

            var curriculumDirectory = EducationDebugAvailable && EducationDebugProfileRequested
                ? EducationDebugDirectory
                : directory;
            InitializeCurriculum(curriculumDirectory, directory);
            ApplyEducationDebugStartupProfile();
            var cues = LoadRegisteredCueTags();
            var catalogErrors = ZeroConceptCatalog.Validate(
                _zeroPoses.Select(pose => pose.PoseId).ToArray(),
                cues.Emotions,
                cues.Intents);
            if (catalogErrors.Count > 0)
            {
                throw new InvalidDataException(string.Join("; ", catalogErrors));
            }

            LoadLessonCheckpoint();
            GD.Print(
                $"zero education: concepts={_conceptLedger.Concepts.Count} " +
                $"attempts={_conceptLedger.Attempts.Count} " +
                $"assistance_events={_assistanceJournal.Events.Count} " +
                $"profile={_conceptLedger.PlayerProfileId}");
        }
        catch (Exception error)
        {
            _conceptLedger = null;
            _assistanceJournal = null;
            GD.PushWarning($"zero education unavailable: {error}");
        }
    }

    private bool ArchiveMatch(string pgn, GameResult result)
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
            return true;
        }
        catch (Exception error)
        {
            GD.PushWarning($"could not archive match: {error.Message}");
            return false;
        }
    }

    private async Task ProbeServicesAsync()
    {
        var generation = _generation;
        _runtime.Mark("llm", RuntimeServiceState.WarmingUp, "health and schema probe");
        _runtime.Mark("tts", RuntimeServiceState.WarmingUp, "health probe");
        UpdateServicesLabel();
        var llmStarted = await EnsureLlmStartedAsync();
        var llm = llmStarted && _dialogue is not null && await _dialogue.IsReadyAsync();
        var ttsStarted = await EnsureTtsStartedAsync();
        var tts = ttsStarted && _tts is not null && await _tts.IsReadyAsync();

        Callable.From(() =>
        {
            if (generation != _generation)
            {
                return;
            }

            _llmReady = llm;
            _ttsReady = tts;
            _runtime.Mark(
                "llm",
                llm ? RuntimeServiceState.Ready : RuntimeServiceState.Degraded,
                llm ? "model and schema available" : "authored fallback active");
            _runtime.Mark(
                "tts",
                tts ? RuntimeServiceState.Ready : RuntimeServiceState.Degraded,
                tts ? "Chatterbox Turbo ready" : "text-only fallback active");
            UpdateServicesLabel();
            ApplyInteractionProviders(llm, tts);
        }).CallDeferred();
    }

    private void UpdateServicesLabel()
    {
        var llmState = _runtime.Get("llm")?.State;
        var ttsState = _runtime.Get("tts")?.State;
        var llm = llmState is null
            ? (_llmReady ? "online" : "checking")
            : RuntimeReadiness.Label(llmState.Value);
        var tts = ttsState is null
            ? (_ttsReady ? "online" : "checking")
            : RuntimeReadiness.Label(ttsState.Value);
        _servicesLabel.Text = $"engine: caissa · llm: {llm} · voice: {tts}";
    }

    private void UpdateBoard()
    {
        var board = _exerciseBoard ?? _session;
        for (var square = 0; square < 64; square++)
        {
            var button = _squares[square];
            var piece = board.PieceAt(square);
            var isTarget = _exerciseBoard is null && _targets.Contains(square);
            var isSelected = _exerciseBoard is null && _selected == square;
            button.TooltipText = SquareName(square);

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
            // a1 is dark; the sum flips on every square.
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

        _stageView?.SyncBoard(board);
        _stageView?.ShowSelection(_exerciseBoard is null ? _selected : null,
            _exerciseBoard is null ? _targets : Array.Empty<int>());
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
        var moveNumber = move.Ply % 2 == 1 ? $"{number}." : $"{number}...";
        var color = who == "You" ? Ink : Gold;
        var row = $"\n[color={color}]{moveNumber} {Escape(who)}[/color]  [b]{Escape(move.San)}[/b]";
        _log.AppendText(row);
        if (_moveLedgerView is not null)
        {
            if (!_moveLedgerHasMoves)
            {
                _moveLedgerView.Clear();
                _moveLedgerHasMoves = true;
            }

            _moveLedgerView.AppendText(row);
        }

        TrackRecentMove(who, move);
    }

    private void AppendLog(string who, string text)
    {
        _log.AppendText($"\n[color={Gold}]{who}[/color]  {Escape(text)}");
    }

    private void AppendZeroLine(string who, string text)
    {
        var color = who == "Zero" ? Gold : Ink;
        _zeroLog.AppendText($"\n[color={color}]{who}[/color]  {Escape(text)}");
        AppendJournalConversation(who, text);
        RecordTranscript(who, text);
    }

    private void AppendZeroNotice(string text)
    {
        _zeroLog.AppendText($"\n[color={Muted}]{Escape(text)}[/color]");
        AppendJournalNotice(text);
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
