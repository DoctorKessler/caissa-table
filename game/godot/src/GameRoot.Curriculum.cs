using System;
using System.Collections.Generic;
using System.Linq;
using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame;

/// <summary>
/// Phase 5.2 curriculum integration. Observations create opportunities; the
/// selector owns the decision; the existing lesson controller owns the lesson.
/// This file never mutates mastery and never starts a second dialogue state.
/// </summary>
public partial class GameRoot
{
    private ZeroCoachingSettings _coachingSettings = new();
    private ZeroCoachingSettingsStore? _coachingSettingsStore;
    private ZeroEducationalPacing? _educationalPacing;
    private readonly List<ZeroEducationalOpportunity> _pendingCurriculumOpportunities = new();
    private readonly HashSet<string> _consumedOpportunityIds = new(StringComparer.Ordinal);
    private ZeroEducationalOpportunity? _pendingConceptOpportunity;
    private ZeroEducationalOpportunity? _activeCurriculumOpportunity;
    private ZeroEducationalOpportunity? _unsolicitedLessonOpportunity;
    private int _playerMovesThisGame;
    private string? _lastCurriculumTrace;
    private string _educationFocusConceptId = ZeroConceptCatalog.EnPassantId;
    private string? _replayConceptId;
    private bool _strictAssessmentOrCompetitive;
    private readonly ZeroPracticalReinforcementPolicy _practicalReinforcementPolicy = new();
    private ZeroReceptivenessStore? _receptivenessStore;
    private ZeroReceptivenessStore? _productionReceptivenessStore;
    private ZeroReceptivenessStore? _debugReceptivenessStore;
    private string? _educationProductionDirectory;
    private Button? _dismissLessonButton;
    private string? _lastDismissControlTrace;

    /// <summary>Read the presentation registry's cue vocabulary for fail-closed validation.</summary>
    private static (HashSet<string> Emotions, HashSet<string> Intents) LoadRegisteredCueTags()
    {
        using var file = Godot.FileAccess.Open(
            "res://assets/poses/zero/registry.json",
            Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            throw new InvalidOperationException("the presentation cue registry is unavailable");
        }

        var json = new Json();
        if (json.Parse(file.GetAsText()) != Error.Ok ||
            json.Data.VariantType != Variant.Type.Dictionary)
        {
            throw new InvalidOperationException("the presentation cue registry is malformed");
        }

        var emotions = new HashSet<string>(StringComparer.Ordinal);
        var intents = new HashSet<string>(StringComparer.Ordinal);
        if (json.Data.AsGodotDictionary().TryGetValue("poses", out var poses) &&
            poses.VariantType == Variant.Type.Array)
        {
            foreach (var pose in poses.AsGodotArray())
            {
                if (pose.VariantType != Variant.Type.Dictionary)
                {
                    continue;
                }

                var dictionary = pose.AsGodotDictionary();
                AddTags(dictionary, "emotion_tags", emotions);
                AddTags(dictionary, "intent_tags", intents);
            }
        }

        if (emotions.Count == 0 || intents.Count == 0)
        {
            throw new InvalidOperationException("the presentation cue registry has no cue tags");
        }

        return (emotions, intents);
    }

    private static void AddTags(
        Godot.Collections.Dictionary dictionary,
        string key,
        HashSet<string> target)
    {
        if (!dictionary.TryGetValue(key, out var value) ||
            value.VariantType != Variant.Type.Array)
        {
            return;
        }

        foreach (var item in value.AsGodotArray())
        {
            var tag = item.AsString();
            if (!string.IsNullOrWhiteSpace(tag))
            {
                target.Add(tag);
            }
        }
    }

    /// <summary>Load player frequency settings and the per-game pacing state.</summary>
    private void InitializeCurriculum(string directory, string productionDirectory)
    {
        _educationProductionDirectory = System.IO.Path.GetFullPath(productionDirectory);
        _coachingSettingsStore = new ZeroCoachingSettingsStore(
            System.IO.Path.Combine(directory, "education-settings.json"));
        try
        {
            _coachingSettings = _coachingSettingsStore.Load();
        }
        catch (Exception error)
        {
            GD.PushWarning(
                $"coaching settings ignored, using safe defaults: {error.Message}");
            _coachingSettings = new ZeroCoachingSettings();
        }

        var errors = _coachingSettings.Validate();
        if (errors.Count > 0)
        {
            _coachingSettings = new ZeroCoachingSettings();
        }

        _educationalPacing = new ZeroEducationalPacing(_coachingSettings);
        _productionReceptivenessStore = new ZeroReceptivenessStore(
            System.IO.Path.Combine(_educationProductionDirectory, "dismissal-events.json"),
            _conceptLedger?.PlayerProfileId ?? "unknown-profile");
        _receptivenessStore = _educationDebugProfileActive
            ? EnsureDebugReceptivenessStore()
            : _productionReceptivenessStore;
    }

    /// <summary>
    /// The disposable debug profile owns its own dismissal journal. Switching
    /// profiles swaps the store rather than sharing production reception state.
    /// </summary>
    private ZeroReceptivenessStore EnsureDebugReceptivenessStore()
    {
        if (!EducationDebugAvailable)
        {
            throw new InvalidOperationException("debug receptiveness is unavailable in release");
        }

        return _debugReceptivenessStore ??= new ZeroReceptivenessStore(
            System.IO.Path.Combine(EducationDebugDirectory, "dismissal-events.json"),
            EducationDebugProfileId);
    }

    private bool RecentlyDismissed()
    {
        if (_receptivenessStore is null || _conceptLedger is null)
        {
            return false;
        }

        try
        {
            return _receptivenessStore.SuppressesUnsolicited(_conceptLedger.CompletedGames);
        }
        catch (Exception error)
        {
            GD.PushWarning($"dismissal adaptation unavailable: {error.Message}");
            return false;
        }
    }

    /// <summary>Start a new game without carrying another game's pacing or candidates.</summary>
    private void ResetCurriculumForGame()
    {
        _playerMovesThisGame = 0;
        _educationalPacing?.ResetGame();
        _pendingCurriculumOpportunities.Clear();
        _consumedOpportunityIds.Clear();
        _pendingConceptOpportunity = null;
        _activeCurriculumOpportunity = null;
        _unsolicitedLessonOpportunity = null;
        _lastCurriculumTrace = null;
        _replayConceptId = null;
    }

    /// <summary>
    /// Observe a committed move. Only authoritative detectors produce candidates;
    /// a capture that is not a complete favorable exchange produces nothing.
    /// </summary>
    private void ObserveEducationalOpportunities(bool playerMove, MoveOutcome move)
    {
        if (_conceptLedger is null || _session is null)
        {
            return;
        }

        if (playerMove)
        {
            _playerMovesThisGame++;
            if (_strictAssessmentOrCompetitive)
            {
                // Strict assessment covers the unresolved decision only. Once the
                // player commits, retrospective teaching becomes eligible again.
                _strictAssessmentOrCompetitive = false;
                GD.Print(
                    "strict-assessment: decision committed; retrospective teaching eligible");
            }
        }

        var observations = new List<ZeroConceptObservation>();
        if (move.IsCastle)
        {
            var castling = ZeroConceptObservationEngine.DetectCastling(
                _matchId, _matchId, _session.Ply, _session.Ply, _session.Fen, move,
                playerMove);
            if (castling is not null) observations.Add(castling);
        }

        if (playerMove && move.IsCapture &&
            _fenBeforePlayerMove is { } preMoveFen &&
            _preMoveLegalMoves is { Count: > 0 } preMoveLegal)
        {
            var hanging = ZeroConceptObservationEngine.DetectHangingCapture(
                _matchId,
                _matchId,
                _session.Ply,
                _session.Ply,
                preMoveFen,
                _session.Fen,
                move,
                preMoveLegal);
            if (hanging is not null) observations.Add(hanging);
        }

        if (playerMove && move.Uci.Length >= 4)
        {
            var fork = ZeroConceptObservationEngine.DetectFork(
                _matchId,
                _matchId,
                _session.Ply,
                _session.Ply,
                _session.Fen,
                move,
                _session.LegalUciMoves.ToArray());
            if (fork is not null) observations.Add(fork);
        }

        foreach (var observation in observations)
        {
            ConsiderConceptObservation(observation);
        }
    }

    private void ConsiderConceptObservation(ZeroConceptObservation observation)
    {
        if (_conceptLedger is null)
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(observation.ConceptId);
        var record = _conceptLedger.Get(observation.ConceptId);
        if (concept is null || record is null)
        {
            return;
        }

        // Record observable application evidence even when the concept was never
        // introduced. Intent is not inferred: the move is evidence of behaviour.
        // An opponent's castling can trigger a retrospective explanation, but it
        // is never evidence of the player's application.
        if (observation.PlayerMove)
        {
            RecordNaturalApplication(observation, concept);
        }

        if (record.IntroducedAtUtc is not null)
        {
            // The introduction is historical. Repeated applications are evidence,
            // not a reason to repeat the introductory lesson.
            return;
        }

        var category = observation.ConceptId == ZeroConceptCatalog.CastlingId
            ? ZeroOpportunityCategory.ImmediateSpecialRule
            : ZeroOpportunityCategory.FirstExposure;
        var opportunity = new ZeroEducationalOpportunity(
            $"opportunity:{observation.ConceptId}:{_matchId}:{observation.Ply}:{category}",
            _conceptLedger.PlayerProfileId,
            observation.ConceptId,
            observation.ObservationId,
            observation.GameId,
            observation.SessionId,
            observation.Ply,
            observation.BoardRevision,
            observation.Fen,
            category,
            observation.EvidenceIds,
            ZeroAssistanceLevel.None,
            PositionDependent: false,
            ExpiresAtRevision: null,
            Retrospective: true,
            CouldAssistUnresolvedDecision: false,
            Severity: observation.Tactical?.HasVerifiedMaterialGain == true ? 2 : 1);
        EnqueueCurriculumCandidate(opportunity);
    }

    /// <summary>Add one candidate without starting dialogue; the tick selects it.</summary>
    private void EnqueueCurriculumCandidate(ZeroEducationalOpportunity opportunity)
    {
        if (_pendingCurriculumOpportunities.Any(item =>
            string.Equals(item.OpportunityId, opportunity.OpportunityId, StringComparison.Ordinal)))
        {
            return;
        }

        if (_pendingCurriculumOpportunities.Count >=
            (_coachingSettings.MaxQueuedUnsolicited + 2))
        {
            // Keep the oldest candidates; a bounded queue prevents observation
            // floods from becoming an instructional flood.
            return;
        }

        _pendingCurriculumOpportunities.Add(opportunity);
        if (EducationDebugAvailable)
        {
            GD.Print(
                $"curriculum-observation: concept={opportunity.ConceptId} " +
                $"category={opportunity.Category} ply={opportunity.Ply} " +
                $"evidence={string.Join(",", opportunity.EvidenceIds)}");
        }
    }

    /// <summary>
    /// Select at most one candidate when the interaction channel is free. Called
    /// once per frame; a deferred candidate stays queued and is retried later.
    /// </summary>
    private void TickCurriculum()
    {
        if (_pendingConceptIntroduction is not null)
        {
            if (!_lessonRequestInFlight &&
                !_lessonAnswerInFlight &&
                !LessonIsActive &&
                _lessonStage is null &&
                _interactions is { HasActive: false, QueueDepth: 0 })
            {
                _ = TryPlayPendingConceptIntroductionAsync();
            }

            return;
        }

        if (_conceptLedger is null ||
            _educationalPacing is null ||
            _session is null ||
            _pendingConceptIntroduction is not null ||
            LessonIsActive ||
            _lessonRequestInFlight ||
            _lessonAnswerInFlight ||
            _lessonStage is not null ||
            _session.WhiteToMove != _playerIsWhite ||
            _interactions is not { HasActive: false, QueueDepth: 0 })
        {
            // Do not start a revision-bound lesson between the player's move and
            // the opponent's reply: the reply would immediately stale it.
            return;
        }

        EnsurePracticalReinforcementCandidates();
        if (_pendingCurriculumOpportunities.Count == 0)
        {
            return;
        }

        var decision = ZeroCurriculumSelector.Select(
            _pendingCurriculumOpportunities,
            BuildCurriculumContext(),
            _educationalPacing);
        if (decision.Selected is not { } selected)
        {
            LogCurriculumDecision(decision);
            return;
        }

        if (selected.Category == ZeroOpportunityCategory.StructuredExerciseRecommendation)
        {
            if (!_educationalPacing.TryEnqueue())
            {
                _pendingCurriculumOpportunities.RemoveAll(item =>
                    string.Equals(item.OpportunityId, selected.OpportunityId, StringComparison.Ordinal));
                return;
            }

            _pendingConceptOpportunity = selected;
            _pendingCurriculumOpportunities.RemoveAll(item =>
                string.Equals(item.OpportunityId, selected.OpportunityId, StringComparison.Ordinal));
            LogCurriculumDecision(decision);
            _ = TryOfferPracticalRecommendationAsync(selected);
            return;
        }

        if (!QueueConceptIntroduction(selected.ConceptId))
        {
            _pendingCurriculumOpportunities.RemoveAll(item =>
                string.Equals(item.OpportunityId, selected.OpportunityId, StringComparison.Ordinal));
            return;
        }

        if (!_educationalPacing.TryEnqueue())
        {
            _pendingConceptIntroduction = null;
            _pendingCurriculumOpportunities.RemoveAll(item =>
                string.Equals(item.OpportunityId, selected.OpportunityId, StringComparison.Ordinal));
            return;
        }

        _pendingConceptOpportunity = selected;
        _pendingCurriculumOpportunities.RemoveAll(item =>
            string.Equals(item.OpportunityId, selected.OpportunityId, StringComparison.Ordinal));
        LogCurriculumDecision(decision);
        _ = TryPlayPendingConceptIntroductionAsync();
    }

    /// <summary>Used by the due-review path, which is position-independent.</summary>
    private ZeroEducationalOpportunity? SelectCurriculumOpportunity(
        ZeroEducationalOpportunity opportunity)
    {
        if (_conceptLedger is null || _educationalPacing is null)
        {
            return null;
        }

        var decision = ZeroCurriculumSelector.Select(
            new[] { opportunity },
            BuildCurriculumContext(),
            _educationalPacing);
        LogCurriculumDecision(decision);
        return decision.Selected;
    }

    private ZeroCurriculumContext BuildCurriculumContext()
    {
        var knowledge = (_conceptLedger?.Concepts ?? Array.Empty<ZeroConceptRecord>())
            .GroupBy(item => item.ConceptId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var attempts = _conceptLedger?.Attempts ?? Array.Empty<ZeroConceptAttempt>();
        var knowledgeEvidence = knowledge.Values.ToDictionary(
            record => record.ConceptId,
            record => ZeroConceptKnowledge.From(record, attempts),
            StringComparer.Ordinal);
        return new ZeroCurriculumContext(
            _conceptLedger?.PlayerProfileId ?? string.Empty,
            _session?.Fen ?? string.Empty,
            _session?.Ply ?? 0,
            _playerMovesThisGame,
            DateTimeOffset.UtcNow,
            _playerMoveAssistanceLevel,
            StrictAssessmentOrCompetitive: _strictAssessmentOrCompetitive,
            ChannelAvailable: !LessonIsActive &&
                !_lessonRequestInFlight &&
                _pendingConceptIntroduction is null &&
                _lessonStage is null &&
                _interactions is { HasActive: false, QueueDepth: 0 },
            PromotionOpen: false,
            HigherPriorityInteractionActive: false,
            PlayerRecentlyDismissed: RecentlyDismissed(),
            UnderTimePressure: false,
            SameConceptRecentlyExplained: false,
            QueuedUnsolicited: _educationalPacing?.QueuedUnsolicited ?? 0,
            Settings: _coachingSettings,
            Knowledge: knowledge,
            ConsumedOpportunityIds: _consumedOpportunityIds,
            KnowledgeEvidence: knowledgeEvidence);
    }

    /// <summary>
    /// Build practical recommendations from durable failures. This method only
    /// queues an opportunity; the selector and normal lesson path decide whether
    /// and how it is delivered. It is called from the idle curriculum tick.
    /// </summary>
    private void EnsurePracticalReinforcementCandidates()
    {
        if (_conceptLedger is null || _session is null)
        {
            return;
        }

        foreach (var concept in ZeroConceptCatalog.All)
        {
            var record = _conceptLedger.Get(concept.ConceptId);
            if (record is null)
            {
                continue;
            }

            var assessment = ZeroPracticalReinforcement.Evaluate(
                concept,
                record,
                _conceptLedger.Attempts,
                _practicalReinforcementPolicy);
            if (!assessment.Eligible ||
                assessment.Exercise is null ||
                assessment.RecommendationId is null)
            {
                continue;
            }

            var latest = assessment.QualifyingFailures.LastOrDefault();
            if (latest is null)
            {
                continue;
            }

            var opportunity = new ZeroEducationalOpportunity(
                $"opportunity:{assessment.RecommendationId}",
                _conceptLedger.PlayerProfileId,
                concept.ConceptId,
                $"ledger:practical:{concept.ConceptId}:{latest.AttemptId}",
                _matchId,
                _matchId,
                _session.Ply,
                _session.Ply,
                _session.Fen,
                ZeroOpportunityCategory.StructuredExerciseRecommendation,
                assessment.QualifyingFailures
                    .Select(item => item.AttemptId)
                    .ToArray(),
                ZeroAssistanceLevel.None,
                PositionDependent: false,
                Retrospective: true,
                CouldAssistUnresolvedDecision: false,
                Severity: 4);
            EnqueueCurriculumCandidate(opportunity);
        }
    }

    /// <summary>
    /// Route a selected practical recommendation into the existing authored
    /// exercise controller. This is the only delivery entry point for the
    /// recommendation category; it never starts a fresh introduction.
    /// </summary>
    private async System.Threading.Tasks.Task TryOfferPracticalRecommendationAsync(
        ZeroEducationalOpportunity opportunity)
    {
        if (!RevalidateQueuedOpportunity(opportunity))
        {
            _pendingConceptOpportunity = null;
            _activeCurriculumOpportunity = null;
            _educationalPacing?.RemoveQueued();
            GD.Print(
                $"curriculum: practical-revalidation-rejected concept={opportunity.ConceptId}");
            return;
        }

        var concept = ZeroConceptCatalog.Get(opportunity.ConceptId);
        if (concept is null || _conceptLedger is null)
        {
            _pendingConceptOpportunity = null;
            _educationalPacing?.RemoveQueued();
            return;
        }

        var assessment = ZeroPracticalReinforcement.Evaluate(
            concept,
            _conceptLedger.Get(concept.ConceptId) ?? new ZeroConceptRecord(
                concept.ConceptId,
                concept.Revision),
            _conceptLedger.Attempts,
            _practicalReinforcementPolicy);
        if (!assessment.Eligible || assessment.Exercise is null)
        {
            _pendingConceptOpportunity = null;
            _educationalPacing?.RemoveQueued();
            return;
        }

        if (_lessonState is null ||
            !string.Equals(_lessonState.ConceptId, concept.ConceptId, StringComparison.Ordinal))
        {
            _lessonState = EnsureLessonState(concept);
        }

        if (_lessonState is null)
        {
            _pendingConceptOpportunity = null;
            _educationalPacing?.RemoveQueued();
            return;
        }

        if (_lessonState.Node is ZeroLessonNode.Complete or ZeroLessonNode.ReviewDue)
        {
            _lessonState = _lessonState with
            {
                Node = ZeroLessonNode.Deferred,
                DeferredReason = "practical-reinforcement",
            };
        }

        if (_lessonState.Node is not (ZeroLessonNode.Deferred or
                ZeroLessonNode.Partial or
                ZeroLessonNode.Ambiguous))
        {
            _pendingConceptOpportunity = null;
            _educationalPacing?.RemoveQueued();
            GD.Print(
                $"curriculum: practical-deferred concept={concept.ConceptId} node={_lessonState.Node}");
            return;
        }

        _activeCurriculumOpportunity = opportunity;
        _unsolicitedLessonOpportunity = opportunity;
        _pendingConceptOpportunity = null;
        try
        {
            await MaybeOfferStructuredExerciseAsync(
                concept,
                assessment.Exercise.ExerciseId,
                opportunity);
        }
        catch (Exception error)
        {
            _activeCurriculumOpportunity = null;
            _educationalPacing?.RemoveQueued();
            GD.PushWarning($"practical exercise delivery failed: {error.Message}");
        }
    }

    private bool RevalidateQueuedOpportunity(ZeroEducationalOpportunity? opportunity)
    {
        if (opportunity is null)
        {
            return true;
        }

        if (_conceptLedger is null || _session is null)
        {
            return false;
        }

        if (!string.Equals(
                opportunity.PlayerProfileId,
                _conceptLedger.PlayerProfileId,
                StringComparison.Ordinal) ||
            ZeroConceptCatalog.Get(opportunity.ConceptId) is not { IsActive: true })
        {
            return false;
        }

        if (opportunity.PositionDependent &&
            !opportunity.IsCurrentFor(
                _matchId,
                _session.Ply,
                _session.Fen))
        {
            return false;
        }

        if (_strictAssessmentOrCompetitive &&
            opportunity.CouldAssistUnresolvedDecision)
        {
            return false;
        }

        if (opportunity.RequiredAssistanceLevel > _playerMoveAssistanceLevel &&
            opportunity.CouldAssistUnresolvedDecision)
        {
            return false;
        }

        return !RecentlyDismissed() ||
            opportunity.ExplicitRequest ||
            opportunity.Category == ZeroOpportunityCategory.ExplicitRequest;
    }

    private void LogCurriculumDecision(ZeroCurriculumDecision decision)
    {
        var changed = !string.Equals(
            _lastCurriculumTrace, decision.Trace, StringComparison.Ordinal);
        _lastCurriculumTrace = decision.Trace;
        if (decision.Selected is null)
        {
            // Rejection reasons are part of the auditable curriculum contract,
            // not a debug-only surface. The throttle keeps a parked candidate
            // from writing one line per frame.
            if (changed)
            {
                GD.Print("curriculum: " + decision.Trace.Replace("\n", " | "));
            }
            return;
        }

        GD.Print(
            $"curriculum: selected={decision.Selected.ConceptId} " +
            $"category={decision.Selected.Category} reason={decision.Reason}");
        if (EducationDebugAvailable)
        {
            GD.Print("curriculum: " + decision.Trace.Replace("\n", " | "));
        }
    }

    private void RecordNaturalApplication(
        ZeroConceptObservation observation,
        ZeroConceptDefinition concept)
    {
        if (_conceptLedger is null || _session is null)
        {
            return;
        }

        var assisted = _playerMoveAssistanceLevel != ZeroAssistanceLevel.None ||
            _activeAssistanceLevel != ZeroAssistanceLevel.None;
        var attempt = new ZeroConceptAttempt(
            $"application-{_matchId}-{observation.Ply}-{observation.ConceptId}",
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            _matchId,
            _conceptLedger.CompletedGames + 1,
            observation.ObservationId,
            ZeroConceptAttemptResult.Correct,
            ZeroConceptEvidenceMode.ObservedGameplay,
            assisted,
            assisted ? new[] { $"assistance:{_playerMoveAssistanceLevel}" } : null,
            PlayerProfileId: _conceptLedger.PlayerProfileId,
            SessionId: _matchId,
            LessonId: "gameplay-observation",
            InputOrigin: NaturalApplicationOrigin(),
            EvidenceKind: ZeroConceptEvidenceKind.Application,
            SubmittedAnswer: observation.MoveUci,
            LessonTransition: "observed",
            ApplicationContext: ZeroApplicationContext.NaturalGameplay);
        try
        {
            _conceptLedger.RecordAttempt(concept, attempt);
            GD.Print(
                $"curriculum-evidence: concept={concept.ConceptId} kind=application " +
                $"move={observation.MoveUci} assisted={assisted} origin={attempt.InputOrigin}");
        }
        catch (Exception error)
        {
            GD.PushWarning(
                $"curriculum application evidence rejected: {error.Message}");
        }
    }

    private ZeroAnswerOrigin NaturalApplicationOrigin()
    {
        if (EducationDebugAvailable &&
            (_autopilotMode.Length > 0 ||
                !string.IsNullOrWhiteSpace(
                    System.Environment.GetEnvironmentVariable("CAISSA_ZERO_AUTO_MOVE"))))
        {
            return ZeroAnswerOrigin.AutomatedAcceptance;
        }

        return EducationDebugAvailable && _educationDebugProfileActive
            ? ZeroAnswerOrigin.DebugPlayer
            : ZeroAnswerOrigin.ProductionPlayer;
    }

    /// <summary>Consume an unsolicited budget only when authored content is exposed.</summary>
    /// <summary>
    /// Record only a deliberate player dismissal of an unsolicited interaction.
    /// Board changes, new sessions, shutdown, provider failure, interruption,
    /// debug automation, suspension and explicit requests never call this method.
    /// </summary>
    private void DismissActiveLesson()
    {
        if (_lessonState is not { } lessonState ||
            !ZeroLessonController.AllowsPlayerDismissal(lessonState) ||
            _unsolicitedLessonOpportunity is not { } opportunity ||
            opportunity.ExplicitRequest ||
            opportunity.Category == ZeroOpportunityCategory.ExplicitRequest)
        {
            return;
        }

        var interaction = _lessonInteractionId ?? _lessonInstanceId ??
            _lessonState?.SessionId ?? $"unknown-{_matchId}-{_session?.Ply ?? 0}";
        var eventId = $"dismissal:{opportunity.OpportunityId}:{interaction}";
        try
        {
            _receptivenessStore?.RecordIntentionalDismissal(new ZeroDismissalEvent(
                eventId,
                _conceptLedger?.PlayerProfileId ?? string.Empty,
                _matchId,
                (_conceptLedger?.CompletedGames ?? 0) + 1,
                opportunity.ConceptId,
                interaction,
                DateTimeOffset.UtcNow.ToString("O")));
            GD.Print(
                $"curriculum-dismissal: concept={opportunity.ConceptId} " +
                $"category={opportunity.Category} interaction={interaction} " +
                $"event={eventId}");
        }
        catch (Exception error)
        {
            GD.PushWarning($"dismissal could not be recorded: {error.Message}");
        }

        if (_lessonState is not null)
        {
            _lessonState = ZeroLessonController.Skip(_lessonState);
        }

        _lessonInteractionId = null;
        _lessonStage = null;
        _lessonRequestInFlight = false;
        _lessonAnswerInFlight = false;
        _pendingConceptIntroduction = null;
        _pendingConceptOpportunity = null;
        _activeCurriculumOpportunity = null;
        _unsolicitedLessonOpportunity = null;
        _educationalPacing?.RemoveQueued();
        ClearLessonCheckpoint();
        _checkpointRestoreAttempted = true;
        _interactions?.CancelActive("player-dismissed");
        AppendZeroNotice("Lesson dismissed. You can ask for it again whenever you want.");
        UpdateEducationControls();
    }

    /// <summary>Show the dismissal control only for an unsolicited live lesson.</summary>
    private void UpdateEducationControls()
    {
        UpdateExerciseBoard();
        if (_dismissLessonButton is null)
        {
            return;
        }

        var visible =
            ZeroLessonController.AllowsPlayerDismissal(_lessonState) &&
            _unsolicitedLessonOpportunity is { } opportunity &&
            !opportunity.ExplicitRequest &&
            opportunity.Category != ZeroOpportunityCategory.ExplicitRequest;
        _dismissLessonButton.Visible = visible;

        if (!EducationDebugAvailable)
        {
            return;
        }

        var trace =
            $"visible={visible} node={_lessonState?.Node.ToString() ?? "none"} " +
            $"unsolicited={_unsolicitedLessonOpportunity?.OpportunityId ?? "-"}";
        if (string.Equals(trace, _lastDismissControlTrace, StringComparison.Ordinal))
        {
            return;
        }

        _lastDismissControlTrace = trace;
        GD.Print($"education-dismiss-control: {trace}");
    }

    private void RecordCurriculumDelivery()
    {
        if (_activeCurriculumOpportunity is not { } opportunity ||
            _educationalPacing is null)
        {
            return;
        }

        _educationalPacing.RecordDelivered(opportunity, _playerMovesThisGame);
        _consumedOpportunityIds.Add(opportunity.OpportunityId);
        GD.Print(
            $"curriculum-delivery: concept={opportunity.ConceptId} " +
            $"category={opportunity.Category} introductions={_educationalPacing.IntroductionsThisGame} " +
            $"retention={_educationalPacing.RetentionThisGame}");
        _activeCurriculumOpportunity = null;
    }

    /// <summary>
    /// A player can explicitly ask for an authored concept. The request bypasses
    /// frequency pacing but never assistance or assessment restrictions.
    /// </summary>
    private bool TryHandleEducationRequest(string answer, ZeroAnswerOrigin origin)
    {
        if (_conceptLedger is null || _session is null)
        {
            return false;
        }

        var originalText = (answer ?? string.Empty).Trim();
        var text = originalText.ToLowerInvariant();
        if (text.Length == 0 ||
            !new[] { "teach", "explain", "lesson", "show me", "remind", "what is", "what are" }
                .Any(phrase => text.Contains(phrase, StringComparison.Ordinal)))
        {
            return false;
        }

        var concept = ZeroConceptCatalog.All.FirstOrDefault(item =>
            text.Contains(item.Title.ToLowerInvariant(), StringComparison.Ordinal) ||
            text.Contains(item.ConceptId.Replace('.', ' '), StringComparison.Ordinal) ||
            text.Contains(item.ConceptId.Split('.')[1].Replace('_', ' '), StringComparison.Ordinal));
        if (concept is null)
        {
            return false;
        }

        if (origin == ZeroAnswerOrigin.ProductionPlayer)
        {
            AppendZeroLine("You", originalText);
            RememberPlayerText(_matchId, originalText);
        }

        if (_strictAssessmentOrCompetitive)
        {
            // An explicit lesson request must not bypass a strict assessment. The
            // request can be repeated after the player commits the decision.
            GD.Print(
                $"strict-assessment: request deferred concept={concept.ConceptId} " +
                "reason=decision-uncommitted");
            AppendZeroNotice(
                "Strict assessment is active. I can revisit that after you commit your move.");
            return true;
        }

        var record = _conceptLedger.Get(concept.ConceptId);
        if (record?.IntroducedAtUtc is not null)
        {
            // Re-deliver the authored introduction without creating a second
            // introduction receipt or consuming an unsolicited budget.
            _replayConceptId = concept.ConceptId;
            _pendingConceptIntroduction = concept.ConceptId;
            GD.Print(
                $"curriculum-request: replay concept={concept.ConceptId} origin={origin}");
            _ = TryPlayPendingConceptIntroductionAsync();
            return true;
        }

        var opportunity = new ZeroEducationalOpportunity(
            $"opportunity:request:{concept.ConceptId}:{_matchId}:{_session.Ply}",
            _conceptLedger.PlayerProfileId,
            concept.ConceptId,
            $"player-request:{_matchId}:{_session.Ply}",
            _matchId,
            _matchId,
            _session.Ply,
            _session.Ply,
            _session.Fen,
            ZeroOpportunityCategory.ExplicitRequest,
            new[] { $"request:{_matchId}:{_session.Ply}" },
            ZeroAssistanceLevel.None,
            PositionDependent: false,
            Retrospective: true,
            ExplicitRequest: true,
            CouldAssistUnresolvedDecision: _strictAssessmentOrCompetitive,
            Severity: 5);
        EnqueueCurriculumCandidate(opportunity);
        TickCurriculum();
        GD.Print(
            $"curriculum-request: concept={concept.ConceptId} origin={origin} " +
            $"queued={_pendingConceptIntroduction is not null}");
        return true;
    }

    private void OnCoachingModeSelected(long index)
    {
        var mode = index switch
        {
            1 => ZeroCoachingMode.Reduced,
            2 => ZeroCoachingMode.RequestedOnly,
            _ => ZeroCoachingMode.Normal,
        };
        _coachingSettings = _coachingSettings with { Mode = mode };
        _educationalPacing?.UpdateSettings(_coachingSettings);
        try
        {
            _coachingSettingsStore?.Save(_coachingSettings);
        }
        catch (Exception error)
        {
            GD.PushWarning($"coaching settings could not be saved: {error.Message}");
        }

        GD.Print($"curriculum: coaching_mode={mode}");
        RefreshEducationDebug();
    }
}
