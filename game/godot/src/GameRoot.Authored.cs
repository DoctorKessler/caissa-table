using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

/// <summary>
/// Authored-flow integration: runtime content loading, the opening
/// introduction runner, player skip/resume, new-game authored reactions and the
/// scoped evidence ledger supplied to the live model. It reuses the coordinator,
/// its single voice player and the existing presentation host.
/// </summary>
public partial class GameRoot
{
    private const string AuthoredSequencePath = "res://assets/zero/opening.json";
    private const string AuthoredReactionPath = "res://assets/zero/reactions.json";
    private const string ScriptedLinesPath = "res://assets/zero/scripted-lines.json";

    private AuthoredSequence? _authoredSequence;
    private AuthoredReactionRegistry? _authoredReactions;
    private ScriptedVoicePack? _scriptedVoice;
    private AuthoredDialogueProvider? _authoredProvider;
    private AuthoredVoiceProvider? _authoredVoice;
    private AuthoredSequenceSession? _introSession;
    private string _introSessionId = string.Empty;
    private bool _introductionDelivered;
    private bool _introductionPlaying;
    private Button? _skipIntroButton;

    /// <summary>
    /// Posts awaited continuations back to Godot's main thread. The sequence
    /// runner must never touch a node from the thread that completed a provider
    /// task; the coordinator and presentation both assume the main thread.
    /// </summary>
    private sealed class GodotMainThreadContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) =>
            Callable.From(() => callback(state)).CallDeferred();
    }

    /// <summary>Load the runtime copies and fail loudly on bad authored data.</summary>
    private void LoadAuthoredContent()
    {
        try
        {
            var ids = AvailablePoseOptions()
                .Select(pose => pose.PoseId)
                .ToHashSet(StringComparer.Ordinal);
            IReadOnlySet<string>? allowed = ids.Count > 0 ? ids : null;
            _authoredSequence = AuthoredContentLoader.LoadSequence(
                AuthoredSequencePath,
                allowed);
            _authoredReactions = AuthoredContentLoader.LoadReactions(
                AuthoredReactionPath,
                allowed);
            _scriptedVoice = AuthoredContentLoader.LoadScriptedVoice(ScriptedLinesPath);
            _authoredVoice?.SetScriptedVoice(_scriptedVoice);
            GD.Print(
                $"authored: sequence={_authoredSequence.SequenceId} " +
                $"beats={_authoredSequence.Beats.Count} " +
                $"reactions={_authoredReactions.Reactions.Count} " +
                $"scripted_lines={_scriptedVoice.Count}");
        }
        catch (Exception error)
        {
            _authoredSequence = null;
            _authoredReactions = null;
            _scriptedVoice = null;
            _authoredVoice?.SetScriptedVoice(null);
            GD.PushWarning($"authored content unavailable: {error.Message}");
        }
    }

    private void CreateAuthoredProviders()
    {
        _authoredProvider = new AuthoredDialogueProvider();
        _authoredVoice = new AuthoredVoiceProvider
        {
            IncludeCandidates =
                System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUDITION") == "1",
        };
    }

    /// <summary>Route every live voice choice through the authored clip preference.</summary>
    private ICharacterVoiceProvider WrapVoice(ICharacterVoiceProvider? provider)
    {
        provider ??= _silentVoice ?? throw new InvalidOperationException(
            "voice providers are not initialized");
        if (_authoredVoice is null)
        {
            return provider;
        }

        _authoredVoice.SetFallback(provider);
        return _authoredVoice;
    }

    /// <summary>Start the first meeting, or the short new-game reaction.</summary>
    private async Task StartZeroConversationAsync()
    {
        if (_interactions is null || _finished)
        {
            return;
        }

        var replay = OS.IsDebugBuild() &&
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_REPLAY_INTRO") == "1";
        if (replay || ShouldPlayIntroduction())
        {
            await PlayZeroIntroductionAsync(replay);
            await MaybeStartDueConceptQuizAsync();
            return;
        }

        if (await TryPlayAuthoredReactionAsync(
            "session.new_game",
            new[] { "session.new_game" }))
        {
            await MaybeStartDueConceptQuizAsync();
            return;
        }

        await RequestZeroSessionStartAsync();
        await MaybeStartDueConceptQuizAsync();
    }

    /// <summary>
    /// Narrative eligibility: the full introduction belongs to the start of the
    /// training block. It plays once per run, not before every new game.
    /// </summary>
    private bool ShouldPlayIntroduction()
    {
        if (_authoredSequence is null ||
            _introductionDelivered ||
            _introductionPlaying ||
            _finished)
        {
            return false;
        }

        var mode = System.Environment.GetEnvironmentVariable("CAISSA_ZERO_INTRO");
        if (mode == "0")
        {
            return false;
        }

        if (mode == "1")
        {
            // Development/acceptance override: force the authored first
            // meeting even when the local training ledger already has games.
            return true;
        }

        return _narrative is null || _narrative.Progress.GamesCompleted == 0;
    }

    private async Task PlayZeroIntroductionAsync(bool replay)
    {
        if (_authoredSequence is not { } sequence ||
            _interactions is null ||
            _finished ||
            _introductionPlaying)
        {
            return;
        }

        if (!replay && !ShouldPlayIntroduction())
        {
            return;
        }

        var sessionId = _matchId;
        var session = new AuthoredSequenceSession(
            sequence,
            (beat, token) => PlayAuthoredBeatAsync(sequence, beat, sessionId, token),
            PauseAuthoredAsync);
        _introSession = session;
        _introSessionId = sessionId;
        GD.Print(
            $"authored-sequence: start id={sequence.SequenceId} beats={sequence.Beats.Count} " +
            $"replay={replay} session={sessionId}");
        _ = MaybeAutoSkipIntroductionAsync();
        await RunZeroIntroductionAsync(session, sessionId);
    }

    private async Task RunZeroIntroductionAsync(
        AuthoredSequenceSession session,
        string sessionId)
    {
        if (_introductionPlaying)
        {
            return;
        }

        _introductionPlaying = true;
        // Once a run has begun, a new game must not silently replay the whole
        // first meeting. Development replay still bypasses this.
        _introductionDelivered = true;
        SetSkipIntroVisible(true);
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new GodotMainThreadContext());
        try
        {
            var outcome = await session.RunAsync();
            if (!string.Equals(_matchId, sessionId, StringComparison.Ordinal))
            {
                GD.Print("authored-sequence: cancelled by a new session");
                return;
            }

            GD.Print(
                $"authored-sequence: outcome={outcome} beats={session.CompletedBeats}/" +
                $"{session.TotalBeats} session={sessionId}");
            switch (outcome)
            {
                case AuthoredSequenceOutcome.Completed:
                    _introSession = null;
                    AppendZeroNotice(
                        "Ask Zero about the position, a hint, your last move or your progress.");
                    break;
                case AuthoredSequenceOutcome.Skipped:
                    _introSession = null;
                    AppendZeroNotice(
                        "Introduction skipped. You can still ask Zero anything.");
                    break;
                case AuthoredSequenceOutcome.Interrupted:
                    // Keep the same session so the remaining beats can resume
                    // after the player's question finishes.
                    GD.Print("authored-sequence: interrupted; remaining beats are resumable");
                    break;
                case AuthoredSequenceOutcome.Failed:
                    _introSession = null;
                    AppendZeroNotice(
                        "The introduction could not finish. Zero is still available.");
                    await RequestZeroSessionStartAsync();
                    break;
                case AuthoredSequenceOutcome.Cancelled:
                    _introSession = null;
                    break;
            }
        }
        catch (Exception error)
        {
            _introSession = null;
            GD.PushWarning($"authored-sequence failed: {error.Message}");
            AppendZeroNotice("The introduction could not finish. Zero is still available.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            _introductionPlaying = false;
            SetSkipIntroVisible(false);
            TryCommitPendingBotMove();
        }
    }

    private async Task<AuthoredBeatOutcome> PlayAuthoredBeatAsync(
        AuthoredSequence sequence,
        AuthoredBeat beat,
        string sessionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_interactions is null ||
            _finished ||
            !string.Equals(_matchId, sessionId, StringComparison.Ordinal))
        {
            return AuthoredBeatOutcome.Cancelled;
        }

        var clip = AuthoredContentLoader.ResolveClip(
            sequence.ClipDirectory,
            beat.ClipId,
            _authoredVoice?.IncludeCandidates == true);
        GD.Print(
            $"authored-sequence: beat={beat.BeatId} clip={beat.ClipId} " +
            $"clip_status={clip.Status} pose={beat.PoseId ?? "fallback"} " +
            $"pause_after_ms={beat.PauseAfterMs} session={sessionId}");

        var request = BuildInteractionRequest(
            DialogueTrigger.AuthoredSequence,
            CharacterQuestionKind.None,
            beat.BeatId,
            beat.Text,
            significant: true,
            requireRevision: false) with
        {
            ProviderPreference = DialogueProviderPreference.Authored,
            ProviderContext = new AuthoredBeatContext(
                sequence.SequenceId,
                sequence.ClipDirectory,
                beat,
                TextOnly: beat.TextOnly),
            MaxSpeechWords = 0,
            // Authored exposition is not a model reply; it keeps its full
            // approved text instead of being truncated to the chat limit.
            MaxSpeechCharacters = 600,
        };
        var result = await _interactions.RequestAsync(request);
        if (!string.Equals(_matchId, sessionId, StringComparison.Ordinal))
        {
            return AuthoredBeatOutcome.Cancelled;
        }

        return result.Phase switch
        {
            InteractionPhase.Completed => AuthoredBeatOutcome.Completed,
            InteractionPhase.Cancelled => AuthoredBeatOutcome.Cancelled,
            _ => AuthoredBeatOutcome.Failed,
        };
    }

    /// <summary>Engine-owned pause between separately spoken beats.</summary>
    private async Task PauseAuthoredAsync(int milliseconds, CancellationToken cancellationToken)
    {
        var remaining = milliseconds;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_finished)
            {
                throw new OperationCanceledException();
            }

            var slice = Math.Min(remaining, 100);
            await ToSignal(
                GetTree().CreateTimer(slice / 1000.0),
                SceneTreeTimer.SignalName.Timeout);
            remaining -= slice;
        }
    }

    /// <summary>Player-facing skip. It stops the current clip and the remainder.</summary>
    /// <summary>Development-only skip trigger for the headless acceptance run.</summary>
    private async Task MaybeAutoSkipIntroductionAsync()
    {
        if (!OS.IsDebugBuild() ||
            System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_SKIP_INTRO") != "1")
        {
            return;
        }

        await ToSignal(GetTree().CreateTimer(2.0), SceneTreeTimer.SignalName.Timeout);
        SkipZeroIntroduction();
    }

    private void SkipZeroIntroduction()
    {
        if (!_introductionPlaying)
        {
            return;
        }

        _introSession?.Skip();
        _interactions?.CancelActive("authored-skip");
        SetSkipIntroVisible(false);
        GD.Print("authored-sequence: skipped by player");
    }

    private async Task ResumeZeroIntroductionAsync()
    {
        if (_introSession is not { IsResumable: true } session ||
            _introductionPlaying ||
            _finished ||
            !string.Equals(_introSessionId, _matchId, StringComparison.Ordinal))
        {
            return;
        }

        GD.Print("authored-sequence: resuming after interruption");
        await RunZeroIntroductionAsync(session, _introSessionId);
    }

    private void CancelZeroIntroductionForNewSession()
    {
        _introSession?.Cancel();
        _introSession = null;
        _introductionPlaying = false;
        SetSkipIntroVisible(false);
        SetZeroBusy(false);
    }

    /// <summary>Select and play one authored reaction without live inference.</summary>
    private async Task<bool> TryPlayAuthoredReactionAsync(
        string eventKey,
        IEnumerable<string> verifiedFactKeys,
        IEnumerable<string>? activeConditions = null)
    {
        if (_authoredReactions is not { } registry ||
            _interactions is null ||
            _finished)
        {
            return false;
        }

        var now = (long)Time.GetTicksMsec();
        var reaction = registry.Select(
            eventKey,
            verifiedFactKeys,
            activeConditions,
            _matchId,
            _boardRevision,
            now);
        if (reaction is null)
        {
            return false;
        }

        GD.Print(
            $"authored-reaction: event={eventKey} id={reaction.ReactionId} " +
            $"pose={reaction.PoseId} priority={reaction.Priority} session={_matchId}");
        var request = BuildInteractionRequest(
            DialogueTrigger.AuthoredReaction,
            CharacterQuestionKind.None,
            eventKey,
            reaction.Text,
            significant: false,
            requireRevision: false) with
        {
            ProviderPreference = DialogueProviderPreference.Authored,
            ProviderContext = new AuthoredReactionContext(
                reaction,
                registry.ClipDirectory),
            MaxSpeechWords = 0,
            MaxSpeechCharacters = 600,
        };
        var result = await _interactions.RequestAsync(request);
        if (!result.Completed)
        {
            return false;
        }

        registry.RecordDelivered(reaction, (long)Time.GetTicksMsec());
        return true;
    }

    private void SetSkipIntroVisible(bool visible)
    {
        if (_skipIntroButton is not null)
        {
            _skipIntroButton.Visible = visible;
        }
    }

    /// <summary>Development-only replay and skip keys; absent from release builds.</summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!OS.IsDebugBuild() ||
            @event is not InputEventKey { Pressed: true, Echo: false } key)
        {
            return;
        }

        if (key.Keycode == Key.F9)
        {
            GetViewport().SetInputAsHandled();
            _ = PlayZeroIntroductionAsync(replay: true);
        }
        else if (key.Keycode == Key.F11)
        {
            GetViewport().SetInputAsHandled();
            SkipZeroIntroduction();
        }
    }

    /// <summary>
    /// Build the scoped evidence ledger. Current facts carry this session and
    /// board revision; history never does. Training-history wording is explicit
    /// about earlier games so the model cannot report it as the current result.
    /// </summary>
    private IReadOnlyList<ZeroEvidenceFact> BuildDialogueEvidence(
        CharacterQuestionKind kind)
    {
        var evidence = new List<ZeroEvidenceFact>();
        var session = _matchId;
        var revision = _session.Ply;
        var over = _finished || _session.IsOver;
        var result = over ? _session.Result(_playerIsWhite) : null;
        var material = _session.MaterialBalance(_playerIsWhite);
        var phase = over
            ? "finished"
            : _session.Ply < 16
                ? "opening"
                : _session.Ply > 60 ? "endgame" : "middlegame";

        ZeroEvidenceFact Current(
            string factId,
            ZeroEvidenceScope scope,
            string statement,
            string provenance) => new(factId, scope, statement, provenance, session, revision);
        ZeroEvidenceFact Historical(
            string factId,
            ZeroEvidenceScope scope,
            string statement,
            string provenance) => new(factId, scope, statement, provenance);

        evidence.Add(Current(
            "position_ply",
            ZeroEvidenceScope.CurrentPosition,
            $"The current position is at ply {_session.Ply}.",
            "GameSession.Ply"));
        evidence.Add(Current(
            "position_material",
            ZeroEvidenceScope.CurrentPosition,
            material == 0
                ? "Material is even."
                : $"The player is {(material > 0 ? "ahead" : "behind")} by " +
                    $"{Math.Abs(material)} pawn(s).",
            "GameSession.MaterialBalance"));
        evidence.Add(Current(
            "position_check",
            ZeroEvidenceScope.CurrentPosition,
            _session.InCheck(_playerIsWhite)
                ? "The player's king is in check."
                : "The player's king is not in check.",
            "GameSession.InCheck"));
        evidence.Add(Current(
            "position_phase",
            ZeroEvidenceScope.CurrentPosition,
            $"The game phase is {phase}.",
            "GameSession.Ply"));
        if (_session.LegalSanMoves.Count > 0)
        {
            evidence.Add(Current(
                "position_legal_move_count",
                ZeroEvidenceScope.CurrentPosition,
                $"{_session.LegalSanMoves.Count} legal moves are available.",
                "GameSession.LegalSanMoves"));
        }

        if (ZeroTeachingPolicy.AllowsEvaluationNumber(_activeAssistanceLevel) &&
            BuildEvaluationSummary() is { } evaluation)
        {
            evidence.Add(Current(
                "position_evaluation",
                ZeroEvidenceScope.CurrentPosition,
                evaluation,
                "Stockfish:current-position"));
        }

        foreach (var observation in CurrentObservations()
            .Where(item => item.SessionId == _matchId && item.BoardRevision == _session.Ply)
            .Where(item => ZeroTeachingDisclosure.IsObservationVisible(
                item.Kind,
                _activeAssistanceLevel))
            .GroupBy(item => item.Kind)
            .Select(group => group.First()))
        {
            var observationKind = observation.Kind.ToString().ToLowerInvariant();
            evidence.Add(Current(
                "observation_" + observationKind,
                ZeroEvidenceScope.CurrentPosition,
                observation.Summary +
                    (observation.Status == ZeroObservationStatus.Geometric
                        ? " This is geometric evidence, not a successful tactic."
                        : string.Empty),
                observation.DetectionMethod));
        }

        var assessment = BuildPlayerAssessment();
        evidence.Add(Current(
            "player_assessment",
            ZeroEvidenceScope.CurrentSession,
            assessment.ToSummaryText(),
            "ZeroAssessmentBuilder"));
        evidence.Add(Current(
            "session_assistance_level",
            ZeroEvidenceScope.CurrentSession,
            $"The highest assistance disclosed this game is {_assistanceLevelThisGame}; " +
            $"the current request level is {_activeAssistanceLevel}.",
            "ZeroTeachingPolicy"));

        if (_resumedCurrentMatch)
        {
            evidence.Add(Current(
                "session_resumed",
                ZeroEvidenceScope.CurrentSession,
                _returnedAfterLongBreak
                    ? "The player returned to this saved match; its last checkpoint was at least seven days earlier. Actual time away is unknown."
                    : "The player returned to this saved match after leaving it.",
                "ActiveMatchCheckpoint"));
        }
        else if (_returnedToGame)
        {
            evidence.Add(Current(
                "session_returned",
                ZeroEvidenceScope.CurrentSession,
                "The player returned to the game after a previous session; this is a new match.",
                "ZeroVisitStore"));
        }

        evidence.Add(Current(
            "match_state",
            ZeroEvidenceScope.CurrentMatch,
            over ? "This match is finished." : "This match is in progress.",
            "GameSession.IsOver"));
        if (result is not null)
        {
            evidence.Add(Current(
                "match_result",
                ZeroEvidenceScope.CurrentMatch,
                $"This match ended {result.ResultText} by {result.Termination}.",
                "GameSession.Result"));
            evidence.Add(Current(
                "match_player_won",
                ZeroEvidenceScope.CurrentMatch,
                result.PlayerWon == true
                    ? "The player won this match."
                    : "The player did not win this match.",
                "GameSession.Result"));
        }

        if (_narrative?.Progress.Focus is { Length: > 0 } focus)
        {
            evidence.Add(Current(
                "session_training_focus",
                ZeroEvidenceScope.CurrentSession,
                $"The current training focus is: {focus}",
                "ZeroNarrativeBackend.Progress"));
        }

        // Historical facts deliberately omit the session and board revision.
        if (_narrative is { } narrative)
        {
            var progress = narrative.Progress;
            if (ZeroEvidence.PerformanceHistory(
                    progress.GamesCompleted,
                    progress.TotalGames,
                    progress.Wins,
                    progress.Draws,
                    progress.Losses) is { } performance)
            {
                evidence.Add(performance);
            }
        }

        if (_lastRatingSnapshot is { } snapshot)
        {
            evidence.Add(Historical(
                "history_rating_sample",
                ZeroEvidenceScope.TrainingHistory,
                $"In the rated sample from earlier games, {snapshot.RatedGames} game(s) " +
                $"are recorded and the estimate is " +
                $"{(snapshot.Provisional ? "provisional" : "established")}.",
                "rating ledger:snapshot"));
        }

        evidence.Add(Historical(
            "identity_character",
            ZeroEvidenceScope.CharacterIdentity,
            "Zero is Coty's assessment interlocutor and the player's chess trainer.",
            "lore/zero/canon.md"));
        evidence.Add(Historical(
            "relationship_uncle_rad",
            ZeroEvidenceScope.RelationshipKnowledge,
            "Zero addresses the player as Uncle Rad and treats Coty's trust as personal.",
            "lore/zero/personality.md"));

        var audibleEvidence = ZeroEvidence.FromAudibleLore(
            _narrative?.Disclosure.AudibleFacts);
        evidence.AddRange(audibleEvidence);

        var errors = ZeroEvidence.ValidateForCurrent(evidence, session, revision);
        if (errors.Count > 0)
        {
            GD.PushWarning(
                "zero evidence: " + string.Join("; ", errors) +
                $" (question_kind={kind})");
            return Array.Empty<ZeroEvidenceFact>();
        }

        return evidence;
    }
}
