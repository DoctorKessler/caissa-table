using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CaissaGame.Presentation.Characters;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>A validated provider/presentation failure, reported as a terminal transaction state.</summary>
public sealed class CharacterInteractionException : Exception
{
    public CharacterInteractionException(string message) : base(message) { }
}

/// <summary>All dependencies are supplied by the game; the coordinator discovers nothing.</summary>
public sealed record CharacterInteractionCoordinatorOptions(
    string CharacterId,
    string SessionId,
    DialogueEventPolicy Policy,
    ICharacterDialogueProvider? DialogueProvider,
    ICharacterDialogueProvider? FallbackDialogueProvider,
    ICharacterDialogueProvider? AuthoredProvider,
    ICharacterVoiceProvider? VoiceProvider,
    IInteractionPresentation? Presentation,
    Action? BeforePlayback = null,
    Func<long>? NowMs = null);

/// <summary>
/// Character-agnostic owner of one dialogue transaction at a time. It schedules
/// requests through <see cref="DialogueEventPolicy"/>, validates provider output,
/// prepares and plays voice, and drives the presentation lifecycle. It contains
/// no chess rules, engine evaluation, inference implementation or rendering code.
/// </summary>
/// <remarks>
/// <para>
/// Call every public member on Godot's main thread. Provider and voice work is
/// asynchronous and is marshalled back with <see cref="Callable.CallDeferred"/>
/// before any scene or transaction state is touched, so inference never blocks
/// rendering or input.
/// </para>
/// <para>
/// Every asynchronous continuation re-checks that its transaction is still the
/// active one in the current session. Superseded, cancelled or completed
/// callbacks cannot change presentation or complete a newer transaction. A
/// revision-sensitive request is cancelled when the board revision advances.
/// </para>
/// </remarks>
public partial class CharacterInteractionCoordinator : Node
{
    private sealed class Transaction
    {
        public Transaction(
            CharacterDialogueRequest request,
            int sequence,
            CancellationTokenSource cancellation,
            TaskCompletionSource<CharacterInteractionResult> completion)
        {
            Request = request;
            Sequence = sequence;
            Cancellation = cancellation;
            Completion = completion;
        }

        public CharacterDialogueRequest Request { get; }
        public int Sequence { get; }
        public CancellationTokenSource Cancellation { get; }
        public TaskCompletionSource<CharacterInteractionResult> Completion { get; }
        public InteractionPhase Phase { get; set; } = InteractionPhase.Queued;
        public CharacterDialogueResponse? RawResponse { get; set; }
        public ValidatedCharacterResponse? Validated { get; set; }
        public string DialogueProvider { get; set; } = string.Empty;
        public string VoiceProvider { get; set; } = string.Empty;
        public string? CancelledReason { get; set; }
        public string? Failure { get; set; }
        public long GenerationMs { get; set; }
        public long VoicePreparationMs { get; set; }
        public long PlaybackMs { get; set; }
        public long QueuedAtMs { get; set; }
        public long StartedAtMs { get; set; }
        public long FirstAudioAtMs { get; set; }
        public long FinishedAtMs { get; set; }
        public bool AudioPrepared { get; set; }
        public bool PlaybackStarted { get; set; }
        public bool FirstAudioObserved => FirstAudioAtMs > 0;
        public bool PlaybackCompleted { get; set; }
        public TaskCompletionSource<bool>? AudioFinished { get; set; }
    }

    private DialogueEventPolicy _policy = new();
    private ICharacterDialogueProvider? _dialogueProvider;
    private ICharacterDialogueProvider? _fallbackProvider;
    private ICharacterDialogueProvider? _authoredProvider;
    private ICharacterVoiceProvider? _voiceProvider;
    private IInteractionPresentation? _presentation;
    private Action? _beforePlayback;
    private Func<long> _now = () => (long)Time.GetTicksMsec();
    private AudioStreamPlayer? _audio;
    private string _characterId = "zero";
    private string _sessionId = string.Empty;
    private int _sequence;
    private int _latestRevision;
    private bool _configured;
    private bool _shutdown;
    private Transaction? _active;
    private Transaction? _audioTransaction;
    private Transaction? _lastTransaction;
    private readonly List<Transaction> _queue = new();
    private string _lastCancellation = string.Empty;
    private string _lastFailure = string.Empty;

    /// <summary>Emitted on the main thread as soon as provider output validates.</summary>
    public event Action<CharacterInteractionNotice>? ResponseReady;

    /// <summary>Raised when audio starts, or when the text-only fallback begins.</summary>
    public event Action<CharacterInteractionNotice>? PlaybackStarted;

    /// <summary>Emitted for every terminal state, including denial and failure.</summary>
    public event Action<CharacterInteractionResult>? InteractionFinished;

    public string CharacterId => _characterId;
    public string SessionId => _sessionId;
    public int QueueDepth => _queue.Count;
    public bool HasActive => _active is not null;
    public int LatestBoardRevision => _latestRevision;
    public string LastCancellationReason => _lastCancellation;
    public string LastFailure => _lastFailure;
    public string DialogueProviderId => _dialogueProvider?.ProviderId ?? "none";
    public string VoiceProviderId => _voiceProvider?.ProviderId ?? "none";
    public InteractionTransactionSnapshot? ActiveSnapshot => Snapshot(_active);
    public InteractionTransactionSnapshot? LastSnapshot => Snapshot(_lastTransaction);

    /// <summary>
    /// Attach dependencies and create the dedicated voice player. The presentation
    /// controller is bound here; its audio-finished callback is gated by
    /// <see cref="IsCurrentAudioTransaction"/> so a stale player cannot settle a
    /// newer line.
    /// </summary>
    public void Configure(CharacterInteractionCoordinatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_configured)
        {
            throw new InvalidOperationException("CharacterInteractionCoordinator is already configured");
        }

        _characterId = string.IsNullOrWhiteSpace(options.CharacterId)
            ? throw new ArgumentException("CharacterId is required", nameof(options))
            : options.CharacterId.Trim();
        _sessionId = options.SessionId ?? string.Empty;
        _policy = options.Policy ?? throw new ArgumentException(
            "Policy is required", nameof(options));
        _dialogueProvider = options.DialogueProvider;
        _fallbackProvider = options.FallbackDialogueProvider;
        _authoredProvider = options.AuthoredProvider;
        _voiceProvider = options.VoiceProvider;
        _presentation = options.Presentation;
        _beforePlayback = options.BeforePlayback;
        _now = options.NowMs ?? (() => (long)Time.GetTicksMsec());

        _audio = new AudioStreamPlayer { Name = "CharacterVoice" };
        AddChild(_audio);
        _presentation?.BindVoice(_audio, IsCurrentAudioTransaction);
        _audio.Finished += OnAudioFinished;
        _policy.BeginSession(
            _sessionId.Length == 0 ? "unstarted" : _sessionId,
            _now());
        _configured = true;

        GD.Print(
            $"character-interaction: character={_characterId} session={_sessionId} " +
            $"dialogue={DialogueProviderId} fallback={_fallbackProvider?.ProviderId ?? "none"} " +
            $"voice={VoiceProviderId} presentation={(_presentation is null ? "none" : "bound")}");
    }

    /// <summary>Change the primary provider for future interactions.</summary>
    public void SetDialogueProvider(ICharacterDialogueProvider? provider) =>
        _dialogueProvider = provider;

    /// <summary>Change the fallback provider for future interactions.</summary>
    public void SetFallbackProvider(ICharacterDialogueProvider? provider) =>
        _fallbackProvider = provider;

    /// <summary>Change the voice provider for future interactions.</summary>
    public void SetVoiceProvider(ICharacterVoiceProvider? provider) =>
        _voiceProvider = provider;

    /// <summary>
    /// Begin a new match/session. Every active or queued transaction from the
    /// previous session is cancelled and its completion is terminal; late
    /// continuations cannot revive it.
    /// </summary>
    public void BeginSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("sessionId is required", nameof(sessionId));
        }

        CancelAll("new-session", restorePresentation: true, pumpQueue: false);
        _sessionId = sessionId.Trim();
        _latestRevision = 0;
        _lastCancellation = string.Empty;
        _lastFailure = string.Empty;
        _lastTransaction = null;
        _policy.BeginSession(_sessionId, _now());
    }

    /// <summary>
    /// Publish the authoritative board revision. A revision-sensitive transaction
    /// (unsolicited move/inactivity commentary) is cancelled instead of being
    /// applied to a newer position.
    /// </summary>
    public void UpdateBoardRevision(int revision)
    {
        _latestRevision = revision;
        if (_active is { } active &&
            active.Request.RequireCurrentRevision &&
            active.Request.BoardStateRevision != revision)
        {
            CancelActive("stale-board-revision", restorePresentation: true);
        }

        var stale = _queue
            .Where(item => item.Request.RequireCurrentRevision &&
                item.Request.BoardStateRevision != revision)
            .ToList();
        foreach (var item in stale)
        {
            _queue.Remove(item);
            item.CancelledReason = "stale-board-revision";
            item.Phase = InteractionPhase.Cancelled;
            Finish(item, "stale-board-revision", null);
        }
    }

    /// <summary>
    /// Submit one request. The returned task completes at the transaction's
    /// terminal state; a direct question interrupts lower-priority work, while
    /// routine commentary queues behind it.
    /// </summary>
    public Task<CharacterInteractionResult> RequestAsync(CharacterDialogueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_configured)
        {
            throw new InvalidOperationException("CharacterInteractionCoordinator is not configured");
        }

        var interactionId = string.IsNullOrWhiteSpace(request.InteractionId)
            ? $"xi-{ShortSession()}-{++_sequence:000}"
            : request.InteractionId.Trim();
        var withId = request with { InteractionId = interactionId };

        if (_shutdown)
        {
            return Task.FromResult(Denied(withId, "shutdown"));
        }

        if (!string.Equals(withId.SessionId, _sessionId, StringComparison.Ordinal))
        {
            return Task.FromResult(Denied(withId, "session-mismatch"));
        }

        var decision = _policy.Evaluate(withId, _active?.Request.Priority ?? 0, _now());
        if (!decision.Allowed)
        {
            _lastCancellation = $"policy:{decision.Reason}";
            return Task.FromResult(Denied(withId, $"policy:{decision.Reason}"));
        }

        if (_active is not null)
        {
            if (decision.InterruptsActive)
            {
                CancelActive(
                    $"superseded:{withId.Trigger}",
                    restorePresentation: false,
                    pumpQueue: false);
            }
            else if (_queue.Count >= _policy.MaxQueueDepth)
            {
                _lastCancellation = "queue-full";
                return Task.FromResult(Denied(withId, "queue-full"));
            }
            else
            {
                var queued = NewTransaction(withId);
                queued.Phase = InteractionPhase.Queued;
                _queue.Add(queued);
                GD.Print(
                    $"character-interaction: queued {queued.Request.InteractionId} " +
                    $"trigger={queued.Request.Trigger} depth={_queue.Count}");
                return queued.Completion.Task;
            }
        }

        return Start(NewTransaction(withId));
    }

    /// <summary>Cancel the active transaction with a diagnostic reason.</summary>
    public void CancelActive(
        string reason,
        bool restorePresentation = true,
        bool pumpQueue = true)
    {
        var active = _active;
        if (active is null)
        {
            return;
        }

        active.CancelledReason = reason;
        active.Cancellation.Cancel();
        StopAudio(active);
        _active = null;
        if (restorePresentation)
        {
            _presentation?.EndSpeaking(true);
            _presentation?.RestoreIdle();
        }

        Finish(active, reason, null, pumpQueue);
    }

    /// <summary>Cancel every active and queued transaction, then restore the scene.</summary>
    public void CancelAll(
        string reason,
        bool restorePresentation = true,
        bool pumpQueue = true)
    {
        var active = _active;
        if (active is not null)
        {
            active.CancelledReason = reason;
            active.Cancellation.Cancel();
            StopAudio(active);
            _active = null;
            Finish(active, reason, null, pumpQueue: false);
        }

        foreach (var queued in _queue.ToArray())
        {
            _queue.Remove(queued);
            queued.CancelledReason = reason;
            queued.Cancellation.Cancel();
            Finish(queued, reason, null, pumpQueue: false);
        }

        if (restorePresentation)
        {
            _presentation?.EndSpeaking(true);
            _presentation?.RestoreIdle();
        }

        if (pumpQueue)
        {
            PumpQueue();
        }
    }

    /// <summary>Stop the coordinator, audio and any pending continuations.</summary>
    public void Shutdown()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        CancelAll("shutdown", restorePresentation: false, pumpQueue: false);
        if (_audio is not null)
        {
            _audio.Stop();
            _audio.Finished -= OnAudioFinished;
        }

        _presentation?.BindVoice(null, null);
        _presentation?.RestoreIdle();
    }

    public override void _ExitTree() => Shutdown();

    private Transaction NewTransaction(CharacterDialogueRequest request)
    {
        var transaction = new Transaction(
            request,
            ++_sequence,
            new CancellationTokenSource(),
            new TaskCompletionSource<CharacterInteractionResult>(
                TaskCreationOptions.RunContinuationsAsynchronously));
        transaction.QueuedAtMs = _now();
        return transaction;
    }

    private Task<CharacterInteractionResult> Start(Transaction transaction)
    {
        transaction.StartedAtMs = _now();
        _policy.RecordDelivered(transaction.Request.Trigger, transaction.StartedAtMs);
        _active = transaction;
        transaction.Phase = InteractionPhase.Queued;
        GD.Print(
            $"character-interaction: start {transaction.Request.InteractionId} " +
            $"trigger={transaction.Request.Trigger} kind={transaction.Request.QuestionKind} " +
            $"revision={transaction.Request.BoardStateRevision} priority={transaction.Request.Priority}");
        _ = RunAsync(transaction);
        return transaction.Completion.Task;
    }

    private async Task RunAsync(Transaction transaction)
    {
        try
        {
            EnsureCurrent(transaction);
            transaction.Phase = InteractionPhase.Generating;
            if (transaction.Request.IsQuestion)
            {
                _presentation?.BeginListening(PresentationCue.Empty);
            }

            _presentation?.BeginProcessing(PresentationCue.Empty);

            var generationStart = _now();
            var provider = SelectProvider(transaction.Request);
            transaction.DialogueProvider = provider.ProviderId;
            var raw = await AwaitOnMainThread(
                provider.GenerateAsync(transaction.Request, transaction.Cancellation.Token),
                transaction.Cancellation.Token);
            EnsureCurrent(transaction);

            var validation = CharacterResponseValidator.Validate(raw, transaction.Request);
            if (!validation.Ok &&
                _fallbackProvider is not null &&
                !ReferenceEquals(provider, _fallbackProvider))
            {
                GD.PushWarning(
                    $"character-interaction: {transaction.Request.InteractionId} " +
                    $"provider response rejected ({validation.Error}); using " +
                    $"{_fallbackProvider.ProviderId}");
                transaction.DialogueProvider = _fallbackProvider.ProviderId;
                raw = await AwaitOnMainThread(
                    _fallbackProvider.GenerateAsync(
                        transaction.Request,
                        transaction.Cancellation.Token),
                    transaction.Cancellation.Token);
                EnsureCurrent(transaction);
                validation = CharacterResponseValidator.Validate(raw, transaction.Request);
            }

            transaction.GenerationMs = _now() - generationStart;
            if (!validation.Ok || validation.Value is null)
            {
                throw new CharacterInteractionException(
                    $"provider-response:{validation.Error}");
            }

            transaction.RawResponse = raw;
            transaction.Validated = validation.Value;
            if (raw is { FromModel: true, ModelPlan: { } plan })
            {
                GD.Print(
                    $"character-interaction: {transaction.Request.InteractionId} " +
                    $"model_topic={plan.Topic} model_evidence_ids={string.Join(",", plan.EvidenceIds)}");
            }

            foreach (var note in validation.Value.Notes)
            {
                GD.PushWarning(
                    $"character-interaction: {transaction.Request.InteractionId} {note}");
            }

            transaction.Phase = InteractionPhase.PreparingVoice;
            ResponseReady?.Invoke(Notice(transaction));

            var voice = _voiceProvider;
            transaction.VoiceProvider = voice?.ProviderId ?? "none";
            var voiceStart = _now();
            var audio = voice is null
                ? VoicePreparedAudio.Silent(SpeechTiming.EstimateSeconds(validation.Value.Speech))
                : await AwaitOnMainThread(
                    voice.PrepareAsync(
                        transaction.Request,
                        validation.Value.Speech,
                        transaction.Cancellation.Token),
                    transaction.Cancellation.Token);
            EnsureCurrent(transaction);
            transaction.VoicePreparationMs = _now() - voiceStart;
            if (!string.IsNullOrWhiteSpace(audio.Error))
            {
                _lastFailure = $"voice:{audio.Error}";
                GD.PushWarning(
                    $"character-interaction: {transaction.Request.InteractionId} " +
                    $"voice fallback: {audio.Error}");
            }

            await PlayAsync(transaction, audio);
            EnsureCurrent(transaction);

            transaction.Phase = InteractionPhase.Settling;
            await DelayAsync(_presentation?.SettleSeconds ?? 0.0, transaction.Cancellation.Token);
            EnsureCurrent(transaction);

            transaction.Phase = InteractionPhase.Completed;
            Finish(transaction, null, null);
        }
        catch (OperationCanceledException) when (transaction.Cancellation.IsCancellationRequested)
        {
            FinishCancelled(transaction, transaction.CancelledReason ?? "cancelled");
        }
        catch (OperationCanceledException)
        {
            FinishCancelled(transaction, transaction.CancelledReason ?? "cancelled");
        }
        catch (CharacterInteractionException error)
        {
            FinishFailed(transaction, error.Message);
        }
        catch (Exception error)
        {
            FinishFailed(transaction, $"{error.GetType().Name}: {error.Message}");
        }
    }

    private async Task PlayAsync(Transaction transaction, VoicePreparedAudio audio)
    {
        var validated = transaction.Validated
            ?? throw new CharacterInteractionException("missing-validated-response");

        AudioStreamWav? stream = null;
        if (audio.HasAudio)
        {
            try
            {
                stream = WavPcm.ToStream(audio.Wav!);
            }
            catch (Exception error)
            {
                _lastFailure = $"voice-decode:{error.Message}";
                GD.PushWarning(
                    $"character-interaction: {transaction.Request.InteractionId} " +
                    $"WAV decode failed: {error.Message}");
            }
        }

        if (stream is not null)
        {
            transaction.AudioPrepared = true;
            transaction.Phase = InteractionPhase.Playing;
            _beforePlayback?.Invoke();
            _audio?.Stop();
            if (_audio is null)
            {
                throw new CharacterInteractionException("audio-player-missing");
            }

            _audio.Stream = stream;
            _audioTransaction = transaction;
            transaction.AudioFinished = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _presentation?.BeginSpeaking(validated.Cue, validated.PoseId);
            transaction.PlaybackStarted = true;
            var playbackStart = _now();
            transaction.FirstAudioAtMs = playbackStart;
            _audio.Play();
            PlaybackStarted?.Invoke(Notice(transaction));

            var length = stream.GetLength();
            if (!double.IsFinite(length) || length <= 0)
            {
                length = audio.DurationSeconds ?? 3.0;
            }

            var timeout = TimeSpan.FromSeconds(Math.Max(5.0, length + 5.0));
            try
            {
                var finished = await transaction.AudioFinished.Task
                    .WaitAsync(timeout, transaction.Cancellation.Token);
                if (!finished)
                {
                    throw new OperationCanceledException(
                        "audio stopped by a newer interaction",
                        transaction.Cancellation.Token);
                }
            }
            catch (TimeoutException)
            {
                throw new CharacterInteractionException(
                    $"audio-timeout:{length:0.0}s");
            }
            finally
            {
                if (ReferenceEquals(_audioTransaction, transaction))
                {
                    _audioTransaction = null;
                }
            }

            transaction.PlaybackMs = _now() - playbackStart;
            transaction.PlaybackCompleted = true;
            _presentation?.EndSpeaking();
            return;
        }

        // Text-only lifecycle: no audio exists, so this explicit wait and
        // EndSpeaking is the authoritative spoken lifetime.
        transaction.Phase = InteractionPhase.Playing;
        PlaybackStarted?.Invoke(Notice(transaction));
        _presentation?.BeginSpeaking(validated.Cue, validated.PoseId);
        var textStart = _now();
        transaction.FirstAudioAtMs = textStart;
        await DelayAsync(
            SpeechTiming.EstimateSeconds(validated.Speech),
            transaction.Cancellation.Token);
        transaction.PlaybackMs = _now() - textStart;
        transaction.PlaybackCompleted = true;
        _presentation?.EndSpeaking();
    }

    private void FinishCancelled(Transaction transaction, string reason)
    {
        transaction.Phase = InteractionPhase.Cancelled;
        if (ReferenceEquals(_active, transaction))
        {
            _presentation?.EndSpeaking(true);
            _presentation?.RestoreIdle();
            _active = null;
        }

        Finish(transaction, reason, null);
    }

    private void FinishFailed(Transaction transaction, string failure)
    {
        transaction.Failure = failure;
        if (ReferenceEquals(_active, transaction))
        {
            _presentation?.EndSpeaking(true);
            _presentation?.RestoreIdle();
            _active = null;
        }

        Finish(transaction, null, failure);
    }

    private void Finish(
        Transaction transaction,
        string? cancelledReason,
        string? failure,
        bool pumpQueue = true)
    {
        if (transaction.Completion.Task.IsCompleted)
        {
            return;
        }

        if (ReferenceEquals(_active, transaction))
        {
            // A completed transaction must release the slot before the next
            // queued request can start. Cancellation paths already cleared it.
            _active = null;
        }

        transaction.Phase = failure is not null
            ? InteractionPhase.Failed
            : cancelledReason is not null
                ? InteractionPhase.Cancelled
                : InteractionPhase.Completed;
        transaction.FinishedAtMs = _now();
        _lastTransaction = transaction;
        if (!string.IsNullOrWhiteSpace(cancelledReason))
        {
            _lastCancellation = cancelledReason;
        }

        if (!string.IsNullOrWhiteSpace(failure))
        {
            _lastFailure = failure;
        }

        var result = ToResult(transaction);
        transaction.Completion.TrySetResult(result);
        InteractionFinished?.Invoke(result);
        GD.Print(
            $"character-interaction: finish {transaction.Request.InteractionId} " +
            $"phase={result.Phase} provider={result.DialogueProvider} " +
            $"voice={result.VoiceProvider} gen_ms={result.GenerationMs} " +
            $"voice_ms={result.VoicePreparationMs} play_ms={result.PlaybackMs} " +
            $"queue_ms={result.QueueDelayMs} first_audio_ms={result.TimeToFirstAudioMs} " +
            $"total_ms={result.TotalMs} " +
            $"cancel={result.CancelledReason ?? "none"} failure={result.Failure ?? "none"}");

        if (pumpQueue)
        {
            PumpQueue();
        }
    }

    private void PumpQueue()
    {
        if (_active is not null || _queue.Count == 0 || _shutdown)
        {
            return;
        }

        var next = _queue
            .OrderByDescending(item => item.Request.Priority)
            .ThenBy(item => item.Sequence)
            .First();
        _queue.Remove(next);
        _ = Start(next);
    }

    private void StopAudio(Transaction transaction)
    {
        _audio?.Stop();
        if (ReferenceEquals(_audioTransaction, transaction))
        {
            _audioTransaction = null;
        }

        transaction.AudioFinished?.TrySetResult(false);
    }

    private void OnAudioFinished()
    {
        if (_active is { } active && ReferenceEquals(_audioTransaction, active))
        {
            active.AudioFinished?.TrySetResult(true);
        }
    }

    private bool IsCurrentAudioTransaction() =>
        _active is { } active &&
        ReferenceEquals(_audioTransaction, active) &&
        active.Phase == InteractionPhase.Playing;

    private ICharacterDialogueProvider SelectProvider(CharacterDialogueRequest request)
    {
        var primary = _dialogueProvider;
        var fallback = _fallbackProvider;
        var selected = request.ProviderPreference switch
        {
            DialogueProviderPreference.Authored => _authoredProvider ?? fallback ?? primary,
            DialogueProviderPreference.Scripted => fallback ?? primary,
            DialogueProviderPreference.Model => primary ?? fallback,
            _ => primary ?? fallback,
        };
        return selected ?? throw new CharacterInteractionException("no-dialogue-provider");
    }

    private void EnsureCurrent(Transaction transaction)
    {
        if (transaction.Cancellation.IsCancellationRequested)
        {
            throw new OperationCanceledException(transaction.Cancellation.Token);
        }

        if (_shutdown)
        {
            throw new OperationCanceledException("coordinator shut down");
        }

        if (!ReferenceEquals(_active, transaction))
        {
            throw new OperationCanceledException("interaction superseded");
        }

        if (!string.Equals(transaction.Request.SessionId, _sessionId, StringComparison.Ordinal))
        {
            throw new OperationCanceledException("session changed");
        }

        if (transaction.Request.RequireCurrentRevision &&
            transaction.Request.BoardStateRevision != _latestRevision)
        {
            transaction.CancelledReason = "stale-board-revision";
            transaction.Cancellation.Cancel();
            throw new OperationCanceledException(
                "board revision advanced",
                transaction.Cancellation.Token);
        }
    }

    private Task<T> AwaitOnMainThread<T>(Task<T> task, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _ = task.ContinueWith(
            finished =>
            {
                Callable.From(() =>
                {
                    try
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            completion.TrySetCanceled(cancellationToken);
                            return;
                        }

                        if (finished.IsCanceled)
                        {
                            completion.TrySetCanceled();
                            return;
                        }

                        if (finished.IsFaulted)
                        {
                            completion.TrySetException(
                                finished.Exception!.InnerExceptions);
                            return;
                        }

                        completion.TrySetResult(finished.Result);
                    }
                    catch (Exception error)
                    {
                        completion.TrySetException(error);
                    }
                }).CallDeferred();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return completion.Task;
    }

    private async Task DelayAsync(double seconds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!double.IsFinite(seconds) || seconds <= 0)
        {
            return;
        }

        var deadline = (long)Time.GetTicksMsec() + (long)Math.Ceiling(seconds * 1000);
        while ((long)Time.GetTicksMsec() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private CharacterInteractionNotice Notice(Transaction transaction)
    {
        var validated = transaction.Validated
            ?? throw new CharacterInteractionException("missing-validated-response");
        return new CharacterInteractionNotice(
            transaction.Request.InteractionId,
            transaction.Request.SessionId,
            transaction.Request.Trigger,
            transaction.Request.QuestionKind,
            validated.Speech,
            validated.PoseId,
            validated.Cue,
            transaction.DialogueProvider,
            transaction.RawResponse?.FromModel == true,
            transaction.Request.AssistanceLevel);
    }

    private CharacterInteractionResult ToResult(Transaction transaction) =>
        new(
            transaction.Request.InteractionId,
            transaction.Request.SessionId,
            transaction.Request.Trigger,
            transaction.Request.QuestionKind,
            transaction.Phase,
            transaction.Phase == InteractionPhase.Completed,
            transaction.CancelledReason,
            transaction.Failure,
            transaction.Validated?.Speech,
            transaction.Validated?.PoseId,
            transaction.DialogueProvider,
            transaction.VoiceProvider,
            transaction.GenerationMs,
            transaction.VoicePreparationMs,
            transaction.PlaybackMs,
            QueueDelay(transaction),
            FirstAudioDelay(transaction),
            Total(transaction),
            AuthoredSourceId(transaction));

    private static string? AuthoredSourceId(Transaction transaction)
    {
        if (!transaction.PlaybackCompleted || transaction.DialogueProvider != "authored") return null;
        var speech = transaction.Validated?.Speech;
        return transaction.Request.ProviderContext switch
        {
            AuthoredBeatContext authored when string.Equals(speech, Caissa.Core.Dialogue.DialogueClient.Sanitise(authored.Beat.Text, transaction.Request.MaxSpeechCharacters), StringComparison.Ordinal) =>
                $"sequence:{authored.SequenceId}:{authored.Beat.BeatId}",
            AuthoredLessonContext lesson when lesson.Beat.Kind == Caissa.Core.Zero.ZeroConceptBeatKind.Introduction &&
                string.Equals(speech, Caissa.Core.Dialogue.DialogueClient.Sanitise(lesson.Beat.Text, transaction.Request.MaxSpeechCharacters), StringComparison.Ordinal) =>
                $"lesson:{lesson.ConceptId}:{lesson.Beat.BeatId}",
            _ => null,
        };
    }

    private static CharacterInteractionResult Denied(
        CharacterDialogueRequest request,
        string reason) =>
        new(
            request.InteractionId,
            request.SessionId,
            request.Trigger,
            request.QuestionKind,
            InteractionPhase.Denied,
            false,
            reason,
            null,
            null,
            null,
            "none",
            "none",
            0,
            0,
            0,
            0,
            0,
            0);

    private InteractionTransactionSnapshot? Snapshot(Transaction? transaction)
    {
        if (transaction is null)
        {
            return null;
        }

        var validated = transaction.Validated;
        return new InteractionTransactionSnapshot(
            transaction.Request.InteractionId,
            transaction.Request.CharacterId,
            transaction.Request.SessionId,
            transaction.Request.Trigger,
            transaction.Request.QuestionKind,
            transaction.Request.BoardStateRevision,
            transaction.Request.Priority,
            transaction.Phase,
            transaction.DialogueProvider,
            transaction.VoiceProvider,
            validated?.Speech,
            validated?.PoseId,
            validated?.Cue.Emotion ?? string.Empty,
            validated?.Cue.Intent ?? string.Empty,
            transaction.GenerationMs,
            transaction.VoicePreparationMs,
            transaction.PlaybackMs,
            QueueDelay(transaction),
            FirstAudioDelay(transaction),
            Total(transaction),
            transaction.AudioPrepared,
            transaction.PlaybackStarted,
            transaction.PlaybackCompleted,
            transaction.CancelledReason,
            transaction.Failure);
    }

    private static long QueueDelay(Transaction transaction) =>
        transaction.StartedAtMs > 0 && transaction.QueuedAtMs > 0
            ? Math.Max(0, transaction.StartedAtMs - transaction.QueuedAtMs)
            : 0;

    private static long FirstAudioDelay(Transaction transaction) =>
        transaction.FirstAudioAtMs > 0 && transaction.QueuedAtMs > 0
            ? Math.Max(0, transaction.FirstAudioAtMs - transaction.QueuedAtMs)
            : 0;

    private long Total(Transaction transaction)
    {
        if (transaction.QueuedAtMs <= 0)
        {
            return 0;
        }

        var end = transaction.FinishedAtMs > 0 ? transaction.FinishedAtMs : _now();
        return Math.Max(0, end - transaction.QueuedAtMs);
    }

    private string ShortSession()
    {
        var text = _sessionId;
        if (text.Length <= 8)
        {
            return text.Length == 0 ? "none" : text;
        }

        return text[^8..];
    }
}
