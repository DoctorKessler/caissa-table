using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Chess;
using Caissa.Core.Zero;
using CaissaGame.Presentation.Characters;
using CaissaGame.Runtime;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>
/// Headless acceptance harness for the Phase 3 interaction layer. It exercises
/// policy cooldowns and interruption, transaction terminal states, stale
/// callbacks, provider failure recovery, response validation, the silent and
/// prerecorded voice paths, and a complete chess match driven by scripted
/// dialogue. No LLM or Chatterbox model is required.
/// </summary>
/// <remarks>
/// Run from the repository root:
/// <code>
/// Godot_v4.7.2-stable_mono_win64_console.exe --headless --path game/godot \
///   res://scenes/dev/InteractionSmoke.tscn
/// </code>
/// The prerecorded case needs a real audio device; run the same scene windowed
/// if the headless dummy driver does not emit AudioStreamPlayer.Finished.
/// </remarks>
public partial class InteractionSmoke : Node
{
    private static readonly string[] PoseIds =
    {
        "neutral_1", "neutral_2", "thinking", "eureka", "arms_folded",
        "hands_clasped", "talking_1", "talking_2", "talking_3", "talking_4",
        "talking_5",
    };

    private long _clock = 1_000;
    private int _frames;

    public override void _Ready() => _ = RunAsync();

    public override void _Process(double delta) => _frames++;

    private async Task RunAsync()
    {
        try
        {
            if (OS.IsDebugBuild() && System.Environment.GetEnvironmentVariable("CAISSA_RECALL_SMOKE_ONLY") == "1")
            {
                await LessonPathAsync();
                GD.Print("interaction-smoke: PASS recall lesson path");
                GetTree().Quit(0);
                return;
            }
            if (OS.IsDebugBuild() && System.Environment.GetEnvironmentVariable("CAISSA_JOURNAL_DELIVERY_ONLY") == "1")
            {
                await JournalDeliveryAsync();
                GD.Print("interaction-smoke: PASS completed and interrupted authored delivery receipts");
                GetTree().Quit(0);
                return;
            }
            if (OS.IsDebugBuild() && System.Environment.GetEnvironmentVariable("CAISSA_STAGE_MIRROR_ONLY") == "1")
            {
                await StageMirrorAsync();
                GD.Print("interaction-smoke: PASS stage mirror and piece picking");
                GetTree().Quit(0);
                return;
            }
            await PolicyAndValidationAsync();
            if (OS.IsDebugBuild() && System.Environment.GetEnvironmentVariable("CAISSA_INTERACTION_POLICY_ONLY") == "1")
            {
                GD.Print("interaction-smoke: PASS policy and validation");
                GetTree().Quit(0);
                return;
            }
            await RuntimeContractsAsync();
            await ScriptedTransactionAsync();
            await QuestionKindsAsync();
            await FailureAndCancellationAsync();
            await FullScriptedMatchAsync();
            await StageMirrorAsync();
            await AuthoredContentAsync();
            await LessonPathAsync();
            await PrerecordedAudioAsync();

            GD.Print(
                "interaction-smoke: PASS policy/cooldown/interrupt/validation/" +
                "transactions/questions/failure/cancellation/stale-revision/" +
                "full-match/stage-mirror/authored-content/lesson-path/prerecorded");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"interaction-smoke: FAIL: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task PolicyAndValidationAsync()
    {
        var policy = new DialogueEventPolicy(new DialoguePolicySettings(
            PlayerMoveCooldownMs: 100,
            InactivityIdleMs: 50,
            InactivityCooldownMs: 100,
            InactivityEnabled: true,
            InterruptMargin: 5,
            MaxQueueDepth: 2));
        policy.BeginSession("policy", _clock);

        var routine = await RequestWithPolicy(
            policy,
            DialogueTrigger.PlayerMove,
            significant: false,
            "policy");
        Check(routine.Allowed == false && routine.Reason == "routine-move",
            "routine move selection is denied by policy");

        var first = await RequestWithPolicy(
            policy,
            DialogueTrigger.PlayerMove,
            significant: true,
            "policy");
        Check(first.Allowed, "significant move is allowed");
        policy.RecordDelivered(DialogueTrigger.PlayerMove, _clock);
        var cooling = await RequestWithPolicy(
            policy,
            DialogueTrigger.PlayerMove,
            significant: true,
            "policy");
        Check(cooling.Allowed == false && cooling.Reason == "player-move-cooldown",
            "player-move cooldown suppresses a second comment");

        _clock += 150;
        var warmed = await RequestWithPolicy(
            policy,
            DialogueTrigger.PlayerMove,
            significant: true,
            "policy");
        Check(warmed.Allowed, "player-move cooldown expires");

        var question = await RequestWithPolicy(
            policy,
            DialogueTrigger.DirectQuestion,
            significant: false,
            "policy");
        Check(question.Allowed && question.Priority == 100,
            "direct question bypasses commentary cooldown");
        Check(question.InterruptsActive == false,
            "no active transaction means no interruption flag");

        var interrupt = policy.Evaluate(
            Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform),
            activePriority: 40,
            _clock);
        Check(interrupt.Allowed && interrupt.InterruptsActive,
            "direct question interrupts lower-priority commentary");

        var loreDisclosure = new ZeroDisclosureState(null, false, 0, 1, 1, 5,
            NarrativePhase.Contact, new[]
            {
                new ZeroLoreFact("coty-001", "Coty created Zero.", true, true),
                new ZeroLoreFact("chich-002", "They knew each other through Coty.", true, true),
            }, 0, 0, 0, 0, 0, 0, 0, ZeroPlayerResult.Unknown);
        var loreRequest = Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)
            with
            {
                PlayerQuestion = "Who created you?",
                ProviderContext = new ZeroChatRequest("Who created you?", null!, null!, null!, loreDisclosure),
            };
        var scriptedLore = await new ScriptedDialogueProvider().GenerateAsync(loreRequest, CancellationToken.None);
        Check(scriptedLore.Speech.Contains("Coty", StringComparison.Ordinal),
            "offline direct question uses unlocked lore");
        var lockedRequest = loreRequest with
        {
            ProviderContext = ((ZeroChatRequest)loreRequest.ProviderContext!) with
            {
                Disclosure = loreDisclosure with { AudibleFacts = Array.Empty<ZeroLoreFact>() },
            },
        };
        var lockedReply = await new ScriptedDialogueProvider().GenerateAsync(lockedRequest, CancellationToken.None);
        Check(!lockedReply.Speech.Contains("Coty", StringComparison.Ordinal),
            "offline direct question does not reveal locked lore");

        var bad = new CharacterDialogueResponse(
            "A line.",
            "not_registered",
            "not_registered",
            "not_a_pose",
            false,
            "test",
            null);
        var badValidation = CharacterResponseValidator.Validate(
            bad,
            Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform));
        Check(badValidation.Ok, "valid speech survives response validation");
        Check(badValidation.Value!.PoseId is null, "unregistered pose is removed");
        Check(badValidation.Value.Cue.Emotion.Length == 0 &&
            badValidation.Value.Cue.Intent.Length == 0,
            "unregistered semantic tags are removed");

        var rated = new CharacterDialogueResponse(
            "Your rating is 1200.",
            "neutral",
            "explain",
            "neutral_1",
            false,
            "test",
            null);
        var ratedValidation = CharacterResponseValidator.Validate(
            rated,
            Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform));
        Check(!ratedValidation.Ok, "rating-bearing speech is rejected");

        var misleading = new CharacterDialogueResponse(
            "You just lost. Focus on the next game.",
            "neutral",
            "explain",
            "neutral_1",
            true,
            "test",
            null);
        Check(
            !CharacterResponseValidator.Validate(
                misleading,
                Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)).Ok,
            "unsupported game-result claim is rejected");
        var losingStreak = misleading with { Speech = "You've lost twice in a row. Focus on solid play." };
        Check(
            !CharacterResponseValidator.Validate(
                losingStreak,
                Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)).Ok,
            "unsupported losing-streak claim is rejected");

        var fabricatedCheck = new CharacterDialogueResponse(
            "You are in check; defend your king.",
            "neutral",
            "coach",
            "neutral_1",
            true,
            "test",
            null);
        Check(
            !CharacterResponseValidator.Validate(
                fabricatedCheck,
                Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)).Ok,
            "unsupported check claim is rejected");

        var fabricatedTactic = new CharacterDialogueResponse(
            "There is a fork on e5; you win a rook.",
            "confident",
            "coach",
            "talking_1",
            true,
            "test",
            null);
        var evaluationRequest = Request(
            "policy", DialogueTrigger.AssistanceRequest, CharacterQuestionKind.Evaluation);
        var generalFork = Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)
            with { PlayerQuestion = "What is a fork in chess?" };
        Check(CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "A fork is a move that attacks two pieces at once." },
            generalFork).Ok, "a general fork definition is allowed");
        Check(!CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "Your knight has a fork here." },
            generalFork).Ok, "a position-specific fork claim remains blocked");
        var notation = Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)
            with { PlayerQuestion = "What does Nf3 mean?", Facts = generalFork.Facts with { PlayerMove = "e4", LastMove = "e4" } };
        Check(CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "Nf3 means the knight moves to f3." }, notation).Ok,
            "an explicitly requested notation example is allowed");
        Check(!CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "Play e4." }, notation).Ok,
            "a notation question does not permit a move recommendation");
        Check(!CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "Nf3 means knight to f3 and is a great move here." }, notation).Ok,
            "a notation explanation cannot make unverified position claims");
        Check(!CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "Nf3 means the knight moves to f3." },
            notation with { PlayerQuestion = "What does Nf3 mean in this position?" }).Ok,
            "position-specific notation remains subject to the square gate");
        Check(!CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "Your knight is on f3." },
            notation with { PlayerQuestion = "What is on f3?" }).Ok,
            "a board-square question does not bypass position gates");
        Check(CharacterResponseValidator.Validate(
            fabricatedTactic with { Speech = "You played Nf3: the knight moves to f3." },
            notation with { Facts = notation.Facts with { PlayerMove = "Nf3", LastMove = "Nf3" } }).Ok,
            "the destination of the verified played move can be explained");
        Check(
            CharacterResponseValidator.Validate(
                fabricatedTactic,
                evaluationRequest with
                {
                    Facts = evaluationRequest.Facts with { Hint = "fork" },
                }).Error == "model-position-claim",
            "model cannot turn a tactic keyword in another fact into a claim");
        Check(
            CharacterResponseValidator.Validate(
                fabricatedTactic with { Speech = evaluationRequest.Facts.Evaluation! },
                evaluationRequest).Error == "model-position-claim",
            "the evaluation wording belongs to the backend even when the model repeats the score");

        var illegalMove = new CharacterDialogueResponse(
            "Play Qh8 and you will win.",
            "confident",
            "coach",
            "talking_1",
            true,
            "test",
            null);
        var illegalRequest = Request(
            "policy",
            DialogueTrigger.DirectQuestion,
            CharacterQuestionKind.Freeform) with
        {
            Facts = Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)
                .Facts with { LegalMoves = new[] { "Nf3", "e4" } },
        };
        Check(!CharacterResponseValidator.Validate(illegalMove, illegalRequest).Ok,
            "illegal move recommendation is rejected");

        var disclosureRequest = Request(
            "policy",
            DialogueTrigger.DirectQuestion,
            CharacterQuestionKind.Freeform) with
        {
            Facts = Request("policy", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform)
                .Facts with { LegalMoves = new[] { "Nf3", "e4" }, Hint = "Nf3" },
        };
        var disclosedMove = new CharacterDialogueResponse(
            "Play Nf3 to develop the knight.",
            "neutral",
            "coach",
            "neutral_1",
            true,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(disclosedMove, disclosureRequest).Ok,
            "move disclosure below the recommended-move level is rejected");
        Check(CharacterResponseValidator.Validate(
            disclosedMove,
            disclosureRequest with { AssistanceLevel = ZeroAssistanceLevel.RecommendedMove }).Ok,
            "recommended-move disclosure permits a legal move recommendation");

        var directionalTactic = new CharacterDialogueResponse(
            "There is a fork on e5.",
            "confident",
            "coach",
            "talking_1",
            true,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(
            directionalTactic,
            disclosureRequest with { AssistanceLevel = ZeroAssistanceLevel.DirectionalHint }).Ok,
            "directional hint cannot name a tactic");

        var authoredLesson = LessonRequest(
            "policy",
            ZeroConceptCatalog.Castling,
            ZeroConceptCatalog.Castling.Beats.First(beat =>
                beat.Kind == ZeroConceptBeatKind.Introduction)) with
        {
            Facts = disclosureRequest.Facts with { PlayerMove = "e4", LastMove = "e4" },
        };
        var authoredTactic = new CharacterDialogueResponse(
            "A fork is a useful pattern.",
            "neutral",
            "explain",
            "neutral_1",
            false,
            "test",
            null);
        Check(CharacterResponseValidator.Validate(authoredTactic, authoredLesson).Ok,
            "authored lesson may name its curated concept");
        var forgedLesson = authoredLesson with
        {
            ProviderContext = new AuthoredLessonContext(
                ZeroConceptCatalog.Castling.ConceptId,
                new ZeroConceptBeat(
                    "forged.beat",
                    ZeroConceptBeatKind.Introduction,
                    "There is a fork."),
                "res://assets/voice/zero/lessons"),
        };
        var forgedTactic = new CharacterDialogueResponse(
            "There is a fork.",
            "neutral",
            "explain",
            "neutral_1",
            false,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(forgedTactic, forgedLesson).Ok,
            "forged authored context cannot bypass the tactic gate");
        var authoredSquare = new CharacterDialogueResponse(
            "Look at e5 and tell me what you see.",
            "neutral",
            "explain",
            "neutral_1",
            true,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(authoredSquare, authoredLesson).Ok,
            "authored lesson cannot disclose an unplayed square");
        var authoredNextMove = new CharacterDialogueResponse(
            "You played e4. Now play Nf3.",
            "neutral",
            "coach",
            "neutral_1",
            true,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(authoredNextMove, authoredLesson).Ok,
            "authored historical explanation cannot name the next move");

        var guidingSquare = new CharacterDialogueResponse(
            "Look at e5 and tell me what you see.",
            "neutral",
            "coach",
            "talking_1",
            true,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(
            guidingSquare,
            disclosureRequest with { AssistanceLevel = ZeroAssistanceLevel.GuidingQuestion }).Ok,
            "guiding question cannot name an exact square");

        var directionalEvaluation = new CharacterDialogueResponse(
            "The evaluation is +0.50 pawns.",
            "measured",
            "explain",
            "talking_1",
            true,
            "test",
            null);
        Check(!CharacterResponseValidator.Validate(
            directionalEvaluation,
            disclosureRequest with { AssistanceLevel = ZeroAssistanceLevel.DirectionalHint }).Ok,
            "directional hint cannot disclose an evaluation number");

        var insufficientRequest = Request(
            "policy",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.Performance) with
        {
            Facts = Request("policy", DialogueTrigger.AssistanceRequest, CharacterQuestionKind.Performance)
                .Facts with { Performance = null },
        };
        var insufficient = await new ScriptedDialogueProvider().GenerateAsync(
            insufficientRequest,
            CancellationToken.None);
        Check(insufficient.Speech.Contains("not invent", StringComparison.Ordinal),
            "insufficient assessment evidence produces an honest refusal");
    }

    private Task RuntimeContractsAsync()
    {
        var readiness = new RuntimeReadiness();
        readiness.Mark("llm", RuntimeServiceState.Starting, "bundled");
        Check(readiness.Summary.Contains("llm starting", StringComparison.Ordinal),
            "readiness exposes starting state");
        readiness.Mark("llm", RuntimeServiceState.Ready, "model and schema");
        Check(readiness.IsReady("llm"), "readiness exposes ready state");
        readiness.Mark("tts", RuntimeServiceState.Degraded, "text-only fallback");
        Check(readiness.Summary.Contains("tts degraded", StringComparison.Ordinal),
            "readiness exposes degraded state");

        var cache = new CharacterVoiceCache(maxEntries: 2, maxBytes: 100_000);
        var audio = VoicePreparedAudio.Spoken(
            PrerecordedVoiceProvider.ToneWav(0.2),
            0.2,
            "cache-test");
        cache.Put("a", audio);
        Check(cache.TryGet("a", out var hit) && hit.HasAudio && cache.Hits == 1,
            "voice cache returns a bounded in-memory entry");
        cache.Put("b", audio);
        cache.Put("c", audio);
        Check(cache.Count == 2 && !cache.TryGet("a", out _),
            "voice cache evicts by its entry limit");
        Check(CharacterVoiceCache.IsCacheable(DialogueTrigger.PlayerMove) &&
            !CharacterVoiceCache.IsCacheable(DialogueTrigger.DirectQuestion),
            "voice cache excludes private free-form questions");
        Check(
            CharacterVoiceCache.Key("zero", "sam", "chatterbox", "m", "cfg", "Hello  world") ==
            CharacterVoiceCache.Key("zero", "sam", "chatterbox", "m", "cfg", "hello world"),
            "voice cache normalizes text for its key");
        return Task.CompletedTask;
    }

    private async Task ScriptedTransactionAsync()
    {
        var presentation = new RecordingPresentation();
        var coordinator = await CreateCoordinatorAsync(
            presentation,
            new ScriptedDialogueProvider(),
            new SilentVoiceProvider());
        coordinator.BeginSession("scripted");
        _clock = 2_000;
        var lineEvents = new List<string>();
        coordinator.ResponseReady += _ => lineEvents.Add("ready");
        coordinator.PlaybackStarted += _ => lineEvents.Add("playback");

        var start = await coordinator.RequestAsync(
            Request("scripted", DialogueTrigger.SessionStart, CharacterQuestionKind.None));
        Check(start.Completed && start.Phase == InteractionPhase.Completed,
            "scripted session start completes");
        Check(lineEvents.SequenceEqual(new[] { "ready", "playback" }),
            "text fallback displays only at playback start");
        Check(!string.IsNullOrWhiteSpace(start.Speech), "session start has speech");
        Check(presentation.Events.Contains("listening") == false,
            "session start does not enter Listening");
        Check(presentation.Events.Contains("processing"), "generation enters Processing");
        Check(presentation.Events.Any(item => item.StartsWith("speaking:", StringComparison.Ordinal)),
            "validated line enters Speaking");
        Check(presentation.Events.Contains("end-speaking"), "text lifetime ends Speaking");
        Check(presentation.Events[^1] == "idle", "settled transaction restores Idle");

        var question = await coordinator.RequestAsync(
            Request("scripted", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform));
        Check(question.Completed, "direct question completes without a model");
        Check(presentation.Events.Contains("listening"), "direct question enters Listening");
        Check(coordinator.QueueDepth == 0, "queue drains after completion");

        var evaluate = await coordinator.RequestAsync(
            Request("scripted", DialogueTrigger.AssistanceRequest, CharacterQuestionKind.Evaluation));
        Check(evaluate.Completed && evaluate.Speech!.Contains("Stockfish", StringComparison.Ordinal),
            "evaluation uses the supplied engine fact");
        var hint = await coordinator.RequestAsync(
            Request(
                "scripted",
                DialogueTrigger.AssistanceRequest,
                CharacterQuestionKind.Hint,
                providerPreference: DialogueProviderPreference.Scripted));
        Check(hint.Completed && hint.Speech!.Contains("first choice", StringComparison.Ordinal),
            "hint uses the supplied engine fact");

        var denied = await coordinator.RequestAsync(
            Request("scripted", DialogueTrigger.PlayerMove, CharacterQuestionKind.None, significant: false));
        Check(denied.Phase == InteractionPhase.Denied && denied.CancelledReason == "policy:routine-move",
            "routine move never starts a transaction");

        coordinator.Shutdown();
        coordinator.QueueFree();
        await NextFrame();
    }

    private async Task QuestionKindsAsync()
    {
        var presentation = new RecordingPresentation();
        var coordinator = await CreateCoordinatorAsync(
            presentation,
            new ScriptedDialogueProvider(),
            new SilentVoiceProvider());
        coordinator.BeginSession("questions");
        _clock = 2_000;

        var evaluation = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.Evaluation));
        Check(evaluation.Completed && evaluation.Speech!.Contains("+0.20", StringComparison.Ordinal),
            "evaluation answers from the supplied engine fact");

        var tacticRequest = Request(
            "questions", DialogueTrigger.AssistanceRequest, CharacterQuestionKind.Tactics);
        const string tacticLine = "The piece on e2 is pinned to its king. It has no legal move off that line.";
        var tactics = await coordinator.RequestAsync(tacticRequest with
        {
            Facts = tacticRequest.Facts with { Tactics = tacticLine },
        });
        Check(tactics.Completed && tactics.Speech == tacticLine,
            "tactics speaks the backend wording without model inference");

        var hint = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.Hint,
            providerPreference: DialogueProviderPreference.Scripted));
        Check(hint.Completed && hint.Speech!.Contains("Nf3", StringComparison.Ordinal),
            "hint answers from the supplied engine candidate");

        var last = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.LastMove));
        Check(last.Completed && last.Speech!.Contains("Nf3", StringComparison.Ordinal),
            "last-move explanation names the player's move");

        var performance = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.Performance));
        Check(performance.Completed &&
            performance.Speech!.Contains("1/30", StringComparison.Ordinal),
            "performance answers from the completed-game ledger fact");

        var withoutEvidence = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.Performance) with
        {
            Facts = Request(
                "questions",
                DialogueTrigger.AssistanceRequest,
                CharacterQuestionKind.Performance).Facts with
            {
                Performance = null,
            },
        });
        Check(withoutEvidence.Completed &&
            withoutEvidence.Speech!.Contains("not have enough", StringComparison.Ordinal),
            "performance without evidence refuses to invent an assessment");

        var withoutLastMove = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.AssistanceRequest,
            CharacterQuestionKind.LastMove) with
        {
            Facts = Request(
                "questions",
                DialogueTrigger.AssistanceRequest,
                CharacterQuestionKind.LastMove).Facts with
            {
                LastMove = null,
            },
        });
        Check(withoutLastMove.Completed &&
            withoutLastMove.Speech!.Contains("not made a move", StringComparison.Ordinal),
            "last-move explanation handles an empty player history");

        var freeform = await coordinator.RequestAsync(Request(
            "questions",
            DialogueTrigger.DirectQuestion,
            CharacterQuestionKind.Freeform));
        Check(freeform.Completed &&
            freeform.Speech!.Contains("can't answer that from the facts", StringComparison.Ordinal),
            "free-form question completes through the scripted provider");

        coordinator.Shutdown();
        coordinator.QueueFree();
        await NextFrame();
    }

    private async Task StageMirrorAsync()
    {
        var view = new GameStageView
        {
            Name = "StageMirrorSmoke",
            CustomMinimumSize = new Vector2(320, 240),
        };
        AddChild(view);
        await NextFrame();
        await NextFrame();
        Check(view.Stage is not null, "playable stage loads the blockout");
        if (OS.IsDebugBuild() && System.Environment.GetEnvironmentVariable("CAISSA_TEST_TAA_ON") == "1")
            view.Stage!.ShotViewport.UseTaa = true;
        Check(view.Projection is not null, "playable stage mounts Zero under its anchor");
        Check(view.Projection!.ModelRenderer is not null && view.Projection.CrossfadeRenderer is { Visible: false },
            "playable Zero uses the 3D model instead of a sprite");
        view.Projection.SetTransitionSeconds(0);
        foreach (var pose in view.Projection.Registry!.Poses)
        {
            Check(view.Projection.InspectPose(pose.PoseId), $"3D pose {pose.PoseId} is selectable");
            Check(view.Projection.ModelRenderer!.TargetPoseId == pose.PoseId &&
                Mathf.IsEqualApprox(view.Projection.ModelRenderer.PoseWeight(pose.PoseId),
                    pose.PoseId == "neutral_1" ? 0f : 1f),
                $"3D pose {pose.PoseId} applies the intended morph");
        }
        view.Projection.InspectPose("neutral_1");
        view.Projection.SetTransitionSeconds(0.22);
        view.Projection.InspectPose("thinking");
        await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
        var thinkingWeight = view.Projection.ModelRenderer!.PoseWeight("thinking");
        Check(view.Projection.ModelRenderer.IsBusy && thinkingWeight > 0f && thinkingWeight < 1f,
            "3D pose transition blends instead of snapping");
        view.Projection.InspectPose("talking_2");
        Check(Mathf.IsEqualApprox(view.Projection.ModelRenderer.PoseWeight("thinking"), thinkingWeight),
            "interrupting a 3D pose transition preserves its current shape");
        await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
        Check(Mathf.IsEqualApprox(view.Projection.ModelRenderer.PoseWeight("talking_2"), 1f) &&
            Mathf.IsZeroApprox(view.Projection.ModelRenderer.PoseWeight("thinking")),
            "interrupted 3D pose transition reaches the new pose");
        view.Projection.SetTransitionSeconds(0);
        view.Projection.InspectPose("neutral_1");
        view.Projection.SetTransitionSeconds(0.22);
        Check(view.Stage!.ShotViewport.PositionalShadowAtlasSize == 4096 &&
            view.Stage.ShotViewport.PositionalShadowAtlasQuad0 == Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv1 &&
            view.Stage.ShotViewport.PositionalShadowAtlasQuad1 == Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            "the spotlight has a dedicated high-resolution shadow atlas quadrant");
        var spotlight = view.Stage.ShotViewport.FindChild("PendantCone", true, false) as SpotLight3D;
        Check(spotlight is { ShadowEnabled: true, LightSize: 0f },
            "the moving spotlight avoids stochastic area-light shadows");

        var session = new GameSession();
        view.SyncBoard(session);
        Check(view.Stage!.StagePieceCount == 32,
            "playable stage mirrors the starting referee occupancy");

        var profilePath = System.Environment.GetEnvironmentVariable("CAISSA_SCENE_PROFILE_JSON");
        if (!string.IsNullOrWhiteSpace(profilePath)) await ProfileSceneAsync(view.Stage, profilePath);

        await CameraTransitionAsync(view.Stage);

        // Find a screen point on Zero that is not obscured by the board, then
        // exercise the same click handler used by the playable stage.
        view.Size = new Vector2(1280, 720);
        view.Stage.ResizeShotViewport(view.Size);
        await NextFrame();
        Vector2? zeroPoint = null;
        for (var y = 0; y < 720 && zeroPoint is null; y += 4)
            for (var x = 0; x < 1280; x += 4)
            {
                var point = new Vector2(x, y);
                if (!view.Stage.TryPickSquare(point, out _) && view.Stage.TryPickZero(point))
                { zeroPoint = point; break; }
            }
        Check(zeroPoint is not null, "Zero is reachable from the board camera");
        var conversationRequests = 0;
        var boardRequests = 0;
        var squareRequests = 0;
        view.ConversationRequested += () => conversationRequests++;
        view.BoardRequested += () => boardRequests++;
        view.SquarePressed += _ => squareRequests++;
        view._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = zeroPoint!.Value });
        Check(conversationRequests == 1 && view.Stage.CurrentPov == StagePov.SeatedTrainer,
            "clicking Zero opens conversation view");
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        var boardPoint = view.Stage.ProjectSquareCenter(28);
        view._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = boardPoint });
        Check(boardRequests == 1 && squareRequests == 0 && view.Stage.CurrentPov == StagePov.SeatedBoard,
            "clicking the board returns to play without moving a piece");
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);

        session.ApplyUci("e2e4");
        session.ApplyUci("d7d5");
        session.ApplyUci("e4d5");
        view.SyncBoard(session);
        Check(view.Stage.StagePieceCount == 31,
            "playable stage removes a captured piece after the referee move");

        view.Stage.SyncBoard(new[] { new Blockout.StageBoardPiece(1, 'N', true) });
        var pieceCenter = view.Stage.ProjectPieceCenter(1);
        Check(view.Stage.TryPickPiece(pieceCenter, out var picked) && picked == 1,
            "camera ray picks the visible knight mesh");
        Check(view.Stage.TryPickSquare(pieceCenter, out picked) && picked == 1,
            "clicking a piece selects its own square");
        view.Stage.SetHoveredPiece(1, new[] { 16, 18 });
        await NextFrame();
        var capturePath = System.Environment.GetEnvironmentVariable("CAISSA_STAGE_HOVER_CAPTURE");
        if (!string.IsNullOrWhiteSpace(capturePath))
        {
            for (var frame = 0; frame < 8; frame++) await NextFrame();
            var error = view.Stage.ShotViewport.GetTexture().GetImage().SavePng(capturePath);
            Check(error == Error.Ok, "hover capture saved");
        }
        view.Stage.SetHoveredPiece(null, Array.Empty<int>());

        view.QueueFree();
        await NextFrame();
    }

    private async Task ProfileSceneAsync(Blockout stage, string outputPath)
    {
        stage.ResizeShotViewport(new Vector2(1280, 820));
        var rid = stage.ShotViewport.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        for (var frame = 0; frame < 120; frame++) await NextFrame();
        var elapsed = new List<double>();
        var gpu = new List<double>();
        var cpu = new List<double>();
        var previous = Time.GetTicksUsec();
        for (var frame = 0; frame < 180; frame++)
        {
            await NextFrame();
            var now = Time.GetTicksUsec();
            elapsed.Add((now - previous) / 1000.0);
            previous = now;
            gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid));
            cpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid));
        }
        elapsed.Sort(); gpu.Sort(); cpu.Sort();
        var report = new
        {
            experiment_id = "pocket-dimension-forward-plus-scene-v1",
            renderer = RenderingServer.GetCurrentRenderingMethod(),
            gpu = RenderingServer.GetVideoAdapterName(),
            temporal_aa_enabled = stage.ShotViewport.UseTaa,
            resolution_pixels = new[] { 1280, 820 },
            sample_count = elapsed.Count,
            warmup_frames = 120,
            frame_milliseconds_median = elapsed[elapsed.Count / 2],
            frame_milliseconds_p95 = elapsed[(int)(elapsed.Count * 0.95)],
            frame_milliseconds_max = elapsed[^1],
            stage_render_gpu_milliseconds_median = gpu[gpu.Count / 2],
            stage_render_gpu_milliseconds_p95 = gpu[(int)(gpu.Count * 0.95)],
            stage_render_cpu_milliseconds_median = cpu[cpu.Count / 2],
            draw_calls_last_frame = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame),
            video_memory_bytes_last_frame = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed),
            scope = "Development stage scene; GPU/CPU times cover the stage viewport only. No baseline captured."
        };
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputPath)!);
        System.IO.File.WriteAllText(outputPath, System.Text.Json.JsonSerializer.Serialize(report,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        RenderingServer.ViewportSetMeasureRenderTime(rid, false);
        GD.Print($"scene-profile: saved {outputPath}");
    }

    private async Task CameraTransitionAsync(Blockout stage)
    {
        var camera = stage.ShotViewport.GetNode<Camera3D>("PovCamera");
        var initial = camera.Transform;
        var initialFov = camera.Fov;
        var skyPrefix = System.Environment.GetEnvironmentVariable("CAISSA_SKY_CAPTURE_PREFIX");
        if (!string.IsNullOrWhiteSpace(skyPrefix))
        {
            stage.ResizeShotViewport(new Vector2(960, 600));
            // Above the pendant shade, so the six sky views are not taken from
            // inside the lamp's solid mesh.
            camera.Position = new Vector3(0, 3.5f, -1.0f);
            camera.Fov = 90f;
            var views = new (string Name, Vector3 Direction, Vector3 Up)[]
            {
                ("north", Vector3.Forward, Vector3.Up), ("south", Vector3.Back, Vector3.Up),
                ("east", Vector3.Right, Vector3.Up), ("west", Vector3.Left, Vector3.Up),
                ("up", Vector3.Up, Vector3.Back), ("down", Vector3.Down, Vector3.Forward),
            };
            foreach (var (name, direction, up) in views)
            {
                camera.LookAt(camera.Position + direction, up);
                for (var frame = 0; frame < 6; frame++) await NextFrame();
                stage.ShotViewport.GetTexture().GetImage().SavePng(skyPrefix + $"-{name}.png");
            }
            camera.Transform = initial;
            camera.Fov = initialFov;
        }
        Check(camera.Projection == Camera3D.ProjectionType.Perspective,
            "board and trainer use a continuous perspective projection");
        var capturePrefix = System.Environment.GetEnvironmentVariable("CAISSA_CAMERA_CAPTURE_PREFIX");
        if (!string.IsNullOrWhiteSpace(capturePrefix))
        {
            stage.ResizeShotViewport(new Vector2(1280, 820));
            for (var frame = 0; frame < 8; frame++) await NextFrame();
            stage.ShotViewport.GetTexture().GetImage().SavePng(capturePrefix + "-board.png");
        }
        var shadowPrefix = System.Environment.GetEnvironmentVariable("CAISSA_SHADOW_CAPTURE_PREFIX");
        if (!string.IsNullOrWhiteSpace(shadowPrefix))
        {
            stage.ResizeShotViewport(new Vector2(1280, 820));
            for (var frame = 0; frame < 20; frame++)
            {
                await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
                stage.ShotViewport.GetTexture().GetImage().SavePng(shadowPrefix + $"-{frame:D2}.png");
            }
            var light = (SpotLight3D)stage.ShotViewport.FindChild("PendantCone", true, false)!;
            var contacts = (Node3D)stage.ShotViewport.FindChild("PieceContactShadows", true, false)!;
            light.ShadowEnabled = false;
            contacts.Visible = false;
            for (var frame = 0; frame < 5; frame++) await NextFrame();
            stage.ShotViewport.GetTexture().GetImage().SavePng(shadowPrefix + "-off.png");
            light.ShadowEnabled = true;
            contacts.Visible = true;
        }
        stage.SetPov(StagePov.SeatedTrainer);
        Check(camera.Transform.IsEqualApprox(initial) && Mathf.IsEqualApprox(camera.Fov, initialFov),
            "switching view does not jump at the start");
        for (var step = 1; step <= 7; step++)
        {
            await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
            if (!string.IsNullOrWhiteSpace(capturePrefix))
                stage.ShotViewport.GetTexture().GetImage().SavePng(capturePrefix + $"-{step}.png");
        }
        Check(camera.Fov > initialFov && !camera.Transform.IsEqualApprox(initial),
            "trainer transition animates the lens and pose");
        var posePrefix = System.Environment.GetEnvironmentVariable("CAISSA_POSE_CAPTURE_PREFIX");
        if (!string.IsNullOrWhiteSpace(posePrefix) && stage.Projection is { Registry: { } registry } projection)
        {
            projection.SetTransitionSeconds(0);
            foreach (var pose in registry.Poses)
            {
                projection.InspectPose(pose.PoseId);
                for (var frame = 0; frame < 8; frame++) await NextFrame();
                stage.ShotViewport.GetTexture().GetImage().SavePng(posePrefix + $"-{pose.PoseId}.png");
            }
            projection.InspectPose("neutral_1");
            projection.SetTransitionSeconds(0.22);
        }
        stage.SetPov(StagePov.SeatedBoard);
        await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
        var interrupted = camera.Transform;
        var interruptedFov = camera.Fov;
        stage.SetPov(StagePov.SeatedTrainer);
        Check(camera.Transform.IsEqualApprox(interrupted) && Mathf.IsEqualApprox(camera.Fov, interruptedFov),
            "reversing a transition keeps the current camera state");
        stage.SetPov(StagePov.SeatedBoard);
        await ToSignal(GetTree().CreateTimer(0.7), SceneTreeTimer.SignalName.Timeout);
        Check(camera.Transform.IsEqualApprox(initial) && Mathf.IsEqualApprox(camera.Fov, initialFov),
            "return transition reaches the board pose");
    }

    private async Task FailureAndCancellationAsync()
    {
        var presentation = new RecordingPresentation();
        var failing = await CreateCoordinatorAsync(
            presentation,
            new FailingDialogueProvider(),
            new SilentVoiceProvider(),
            fallback: null);
        failing.BeginSession("failure");
        _clock = 3_000;
        var failed = await failing.RequestAsync(
            Request("failure", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform));
        Check(failed.Phase == InteractionPhase.Failed, "provider failure is terminal");
        Check(failing.LastFailure.Contains("provider-response", StringComparison.Ordinal),
            "provider failure is recorded");
        Check(presentation.Events[^1] == "idle", "failure restores Idle");
        failing.Shutdown();
        failing.QueueFree();
        await NextFrame();

        var slowPresentation = new RecordingPresentation();
        var slow = await CreateCoordinatorAsync(
            slowPresentation,
            new SlowDialogueProvider(),
            new SilentVoiceProvider());
        slow.BeginSession("session-a");
        _clock = 4_000;
        var pending = slow.RequestAsync(
            Request("session-a", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform));
        await NextFrame();
        var framesBefore = _frames;
        await Task.Delay(150);
        Check(_frames > framesBefore,
            "generation yields to the Godot frame loop");
        slow.BeginSession("session-b");
        var superseded = await pending;
        Check(superseded.Phase == InteractionPhase.Cancelled,
            "new session cancels the active transaction");
        Check(superseded.CancelledReason == "new-session",
            "new session records the cancellation reason");
        Check(slowPresentation.Events[^1] == "idle",
            "new session restores a valid presentation");

        var oldSession = await slow.RequestAsync(
            Request("session-a", DialogueTrigger.DirectQuestion, CharacterQuestionKind.Freeform));
        Check(oldSession.Phase == InteractionPhase.Denied &&
            oldSession.CancelledReason == "session-mismatch",
            "an old session cannot submit after a new session begins");

        slow.BeginSession("session-c");
        _clock = 5_000;
        var stale = slow.RequestAsync(Request(
            "session-c",
            DialogueTrigger.PlayerMove,
            CharacterQuestionKind.None,
            significant: true,
            revision: 1,
            requireRevision: true));
        await NextFrame();
        slow.UpdateBoardRevision(2);
        var staleResult = await stale;
        Check(staleResult.Phase == InteractionPhase.Cancelled &&
            staleResult.CancelledReason == "stale-board-revision",
            "revision-sensitive commentary is cancelled by a newer board");

        slow.Shutdown();
        slow.QueueFree();
        await NextFrame();
    }

    private async Task FullScriptedMatchAsync()
    {
        var session = new GameSession();
        var presentation = new RecordingPresentation();
        var coordinator = await CreateCoordinatorAsync(
            presentation,
            new ScriptedDialogueProvider(),
            new SilentVoiceProvider());
        coordinator.BeginSession("match");
        _clock = 6_000;

        var revision = 0;
        await coordinator.RequestAsync(Request(
            "match",
            DialogueTrigger.SessionStart,
            CharacterQuestionKind.None,
            revision: 0));

        foreach (var uci in new[] { "f2f3", "e7e5", "g2g4", "d8h4" })
        {
            var move = session.ApplyUci(uci);
            revision++;
            coordinator.UpdateBoardRevision(revision);
            if (move.Ply % 2 == 1)
            {
                _clock += 200;
                var commentary = await coordinator.RequestAsync(MatchRequest(
                    "match",
                    session,
                    move,
                    revision,
                    playerMove: true));
                Check(commentary.Completed,
                    $"player commentary completes at ply {move.Ply}");
            }
        }

        Check(session.IsOver, "the scripted full match reaches a terminal position");
        var result = session.Result(playerIsWhite: true);
        Check(result.Termination == "checkmate", "Fool's mate is checkmate");
        Check(result.PlayerWon == false, "the player loses the scripted mate");

        var closing = await coordinator.RequestAsync(MatchRequest(
            "match",
            session,
            session.MoveHistory[^1],
            revision,
            playerMove: false,
            completion: result));
        Check(closing.Completed, "match completion completes");
        Check(closing.Speech!.Contains(result.ResultText, StringComparison.Ordinal),
            "match completion repeats the referee result");
        Check(presentation.Events.Count(item => item == "idle") >= 3,
            "each completed transaction restores Idle");

        coordinator.Shutdown();
        coordinator.QueueFree();
        await NextFrame();
    }

    private async Task PrerecordedAudioAsync()
    {
        var presentation = new RecordingPresentation();
        var coordinator = await CreateCoordinatorAsync(
            presentation,
            new ScriptedDialogueProvider(),
            new PrerecordedVoiceProvider("res://assets/voice"));
        coordinator.BeginSession("prerecorded");
        _clock = 7_000;
        var result = await coordinator.RequestAsync(
            Request("prerecorded", DialogueTrigger.SessionStart, CharacterQuestionKind.None));
        Check(result.Completed, "prerecorded voice completes the transaction");
        Check(result.VoiceProvider == "prerecorded", "prerecorded provider is reported");
        Check(coordinator.LastSnapshot is
        {
            AudioPrepared: true,
            PlaybackStarted: true,
            PlaybackCompleted: true,
        }, "prerecorded WAV reaches the audio player and completes");
        Check(result.PlaybackMs >= 0, "transaction records a playback duration");
        Check(presentation.AudioGate?.Invoke() == false,
            "audio callback gate closes after the transaction");
        GD.Print(
            $"interaction-smoke: prerecorded play_ms={result.PlaybackMs} " +
            $"audio_prepared={coordinator.LastSnapshot?.AudioPrepared} " +
            $"playback_completed={coordinator.LastSnapshot?.PlaybackCompleted}");
        coordinator.Shutdown();
        coordinator.QueueFree();
        await NextFrame();
    }

    private async Task<CharacterInteractionCoordinator> CreateCoordinatorAsync(
        RecordingPresentation presentation,
        ICharacterDialogueProvider provider,
        ICharacterVoiceProvider voice,
        ICharacterDialogueProvider? fallback = null)
    {
        var coordinator = new CharacterInteractionCoordinator
        {
            Name = $"Coordinator_{Guid.NewGuid().ToString("N")[..6]}",
        };
        AddChild(coordinator);
        coordinator.Configure(new CharacterInteractionCoordinatorOptions(
            CharacterId: "zero",
            SessionId: string.Empty,
            Policy: new DialogueEventPolicy(new DialoguePolicySettings(
                PlayerMoveCooldownMs: 100,
                InactivityIdleMs: 50,
                InactivityCooldownMs: 100,
                InactivityEnabled: true,
                InterruptMargin: 5,
                MaxQueueDepth: 2)),
            DialogueProvider: provider,
            FallbackDialogueProvider: fallback,
            AuthoredProvider: null,
            VoiceProvider: voice,
            Presentation: presentation,
            NowMs: () => (long)Time.GetTicksMsec()));
        await NextFrame();
        return coordinator;
    }

    private async Task<InteractionPolicyDecision> RequestWithPolicy(
        DialogueEventPolicy policy,
        DialogueTrigger trigger,
        bool significant,
        string session)
    {
        await Task.CompletedTask;
        return policy.Evaluate(
            Request(session, trigger, CharacterQuestionKind.None, significant: significant),
            activePriority: 0,
            _clock);
    }

    private static CharacterDialogueRequest Request(
        string session,
        DialogueTrigger trigger,
        CharacterQuestionKind kind,
        bool significant = false,
        int revision = 0,
        bool requireRevision = false,
        DialogueProviderPreference providerPreference = DialogueProviderPreference.Default)
    {
        var facts = new CharacterDialogueFacts(
            "Zero",
            "Smoke Bot",
            "middlegame",
            revision,
            "Nf3",
            "Nf6",
            "Nf3",
            0,
            false,
            false,
            null,
            null,
            null,
            "Stockfish at depth 12 (20000 nodes) rates the position at +0.20 pawns for you.",
            "Stockfish's first choice is Nf3 at depth 12 (20000 nodes, +0.21 pawns for you).",
            "You have 1/30 completed games, 1 wins, 0 draws, 0 losses.",
            "Contact",
            "I'm here, Uncle Rad.",
            "A smoke-test question.");
        return new CharacterDialogueRequest(
            InteractionId: string.Empty,
            CharacterId: "zero",
            SessionId: session,
            Trigger: trigger,
            QuestionKind: kind,
            Significant: significant,
            PlayerQuestion: "A smoke-test question.",
            LlmPrompt: "A smoke-test question.",
            BoardStateRevision: revision,
            Facts: facts,
            AllowedPoseIds: new HashSet<string>(PoseIds, StringComparer.Ordinal),
            AllowedEmotionTags: new HashSet<string>(
                new[]
                {
                    "neutral", "calm", "dry", "confident", "measured", "concerned",
                    "pleased", "patient", "warm",
                },
                StringComparer.Ordinal),
            AllowedIntentTags: new HashSet<string>(
                new[] { "statement", "explain", "coach", "reassure", "wait", "speak", "process" },
                StringComparer.Ordinal),
            ProviderPreference: providerPreference,
            RequireCurrentRevision: requireRevision,
            VoiceId: "zero",
            ProviderContext: null,
            AssistanceLevel: kind switch
            {
                CharacterQuestionKind.Hint => ZeroAssistanceLevel.RecommendedMove,
                CharacterQuestionKind.Evaluation or CharacterQuestionKind.Tactics or
                    CharacterQuestionKind.LastMove =>
                    ZeroAssistanceLevel.TacticalExplanation,
                _ => ZeroAssistanceLevel.None,
            });
    }

    private static CharacterDialogueRequest MatchRequest(
        string session,
        GameSession game,
        MoveOutcome move,
        int revision,
        bool playerMove,
        GameResult? completion = null)
    {
        var result = completion ?? (game.IsOver ? game.Result(true) : null);
        var facts = new CharacterDialogueFacts(
            "Zero",
            "Smoke Bot",
            game.IsOver ? "finished" : "opening",
            game.Ply,
            playerMove ? move.San : null,
            playerMove ? null : move.San,
            move.San,
            game.MaterialBalance(true),
            game.InCheck(true),
            game.InCheck(false),
            result?.ResultText,
            result?.Termination,
            result?.PlayerWon,
            null,
            null,
            null,
            "Contact",
            "I'm here, Uncle Rad.",
            move.San);
        return new CharacterDialogueRequest(
            InteractionId: string.Empty,
            CharacterId: "zero",
            SessionId: session,
            Trigger: completion is null
                ? DialogueTrigger.PlayerMove
                : DialogueTrigger.MatchCompletion,
            QuestionKind: CharacterQuestionKind.None,
            Significant: playerMove,
            PlayerQuestion: move.San,
            LlmPrompt: $"React to {move.San}.",
            BoardStateRevision: revision,
            Facts: facts,
            AllowedPoseIds: new HashSet<string>(PoseIds, StringComparer.Ordinal),
            AllowedEmotionTags: new HashSet<string>(
                new[] { "neutral", "calm", "dry", "confident", "measured", "concerned", "pleased" },
                StringComparer.Ordinal),
            AllowedIntentTags: new HashSet<string>(
                new[] { "statement", "explain", "coach", "reassure", "wait", "speak", "process" },
                StringComparer.Ordinal),
            ProviderPreference: DialogueProviderPreference.Default,
            RequireCurrentRevision: completion is null,
            VoiceId: "zero",
            ProviderContext: null);
    }

    private async Task AuthoredContentAsync()
    {
        var poses = new HashSet<string>(PoseIds, StringComparer.Ordinal);
        var sequence = AuthoredContentLoader.LoadSequence(
            "res://assets/zero/opening.json",
            poses);
        Check(sequence.Beats.Count == 13, "authored intro has 13 beats");
        Check(
            sequence.Beats.Select(beat => beat.ClipId).Distinct().Count() == 13,
            "authored intro has one clip id per beat");
        Check(
            sequence.Beats.Select(beat => beat.PoseId).SequenceEqual(new[]
            {
                "eureka", "talking_2", "talking_5", "talking_1", "talking_1",
                "talking_5", "arms_folded", "hands_clasped", "neutral_1",
                "talking_2", "talking_2",
            }),
            "authored intro resolves the approved pose mapping");

        var reactions = AuthoredContentLoader.LoadReactions(
            "res://assets/zero/reactions.json",
            poses);
        Check(reactions.Reactions.Count == 20, "authored reaction registry has 20 gates");

        var scripted = AuthoredContentLoader.LoadScriptedVoice(
            "res://assets/zero/scripted-lines.json");
        Check(scripted.Count == 9, "scripted voice pack has 9 fixed lines");
        Check(
            scripted.TryResolve(
                "I can see the board, but I can't answer that from the facts I have. " +
                "Ask me for an evaluation, a hint, your last move, or your progress.",
                includeCandidates: true,
                out var scriptedClip,
                out _,
                out var scriptedStatus),
            "fixed direct-question line resolves to a voice clip");
        Check(
            scriptedClip == "zero_scripted_direct_question" &&
            scriptedStatus == "candidate",
            "scripted line resolves to its candidate clip");
        reactions.BeginSession("authored-smoke", 0);
        Check(
            reactions.Select(
                "session.new_game",
                Array.Empty<string>(),
                Array.Empty<string>(),
                "authored-smoke",
                0,
                1_000) is null,
            "authored reaction is dormant without its verified fact");
        var newGame = reactions.Select(
            "session.new_game",
            new[] { "session.new_game" },
            Array.Empty<string>(),
            "authored-smoke",
            0,
            1_000);
        Check(
            newGame?.ReactionId == "new_game",
            "new-game reaction fires only with the session fact");

        var facts = new CharacterDialogueFacts(
            "Zero",
            "Smoke Bot",
            "opening",
            0,
            null,
            null,
            null,
            0,
            false,
            false,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            "Uncle Rad!",
            null,
            null);
        var request = new CharacterDialogueRequest(
            InteractionId: string.Empty,
            CharacterId: "zero",
            SessionId: "authored-smoke",
            Trigger: DialogueTrigger.AuthoredSequence,
            QuestionKind: CharacterQuestionKind.None,
            Significant: true,
            PlayerQuestion: string.Empty,
            LlmPrompt: string.Empty,
            BoardStateRevision: 0,
            Facts: facts,
            AllowedPoseIds: poses,
            AllowedEmotionTags: new HashSet<string>(StringComparer.Ordinal),
            AllowedIntentTags: new HashSet<string>(StringComparer.Ordinal),
            ProviderPreference: DialogueProviderPreference.Authored,
            RequireCurrentRevision: false,
            VoiceId: "zero",
            ProviderContext: new AuthoredBeatContext(
                sequence.SequenceId,
                sequence.ClipDirectory,
                sequence.Beats[0]));
        var provider = new AuthoredDialogueProvider();
        var response = await provider.GenerateAsync(request, CancellationToken.None);
        Check(response.Speech == sequence.Beats[0].Text, "authored text is verbatim");
        Check(response.PoseId == "eureka", "authored pose resolves against the registry");
        Check(
            response.Source.StartsWith("authored:sequence:", StringComparison.Ordinal),
            "authored source is identified");

        Check(
            DialogueSourceSelector.Select(new DialogueSourceQuery(
                DialogueTrigger.SessionStart,
                IsQuestion: false,
                AuthoredSequenceEligible: true,
                AuthoredReactionEligible: false,
                HasVerifiedFacts: false,
                ModelReady: true,
                HintLike: false)) == DialogueSourceKind.AuthoredNarrative,
            "authored narrative outranks the model");
        Check(
            DialogueSourceSelector.Select(new DialogueSourceQuery(
                DialogueTrigger.AssistanceRequest,
                IsQuestion: true,
                AuthoredSequenceEligible: false,
                AuthoredReactionEligible: false,
                HasVerifiedFacts: true,
                ModelReady: true,
                HintLike: true)) == DialogueSourceKind.ScriptedFacts,
            "hints stay scripted");
        Check(
            DialogueSourceSelector.Select(new DialogueSourceQuery(
                DialogueTrigger.PlayerMove,
                IsQuestion: false,
                AuthoredSequenceEligible: false,
                AuthoredReactionEligible: false,
                HasVerifiedFacts: false,
                ModelReady: true,
                HintLike: false)) == DialogueSourceKind.Silence,
            "no verified fact produces silence, not a model line");
    }

    /// <summary>
    /// End-to-end educational path: the authored introduction is delivered through
    /// the real coordinator, the ledger records it, then wrong, assisted and
    /// independent answers travel through the shared lesson flow and authored
    /// feedback. No model is involved and no UI is simulated.
    /// </summary>
    private async Task JournalDeliveryAsync()
    {
        var voice = new AuthoredVoiceProvider();
        voice.SetFallback(new SilentVoiceProvider());
        var coordinator = await CreateCoordinatorAsync(new RecordingPresentation(), new AuthoredDialogueProvider(), voice);
        coordinator.BeginSession("journal-delivery");
        var concept = ZeroConceptCatalog.EnPassant;
        var intro = concept.Beats.First(beat => beat.Kind == ZeroConceptBeatKind.Introduction);
        var completed = await coordinator.RequestAsync(LessonRequest("journal-delivery", concept, intro));
        Check(completed.Completed && completed.AuthoredSourceId == "lesson:rule.en_passant:en-passant.intro",
            "completed authored introduction provides a verified source id");
        var sequence = AuthoredContentLoader.LoadSequence("res://assets/zero/opening.json");
        var opening = Request("journal-delivery", DialogueTrigger.AuthoredSequence, CharacterQuestionKind.None,
            providerPreference: DialogueProviderPreference.Authored) with
        {
            ProviderContext = new AuthoredBeatContext(sequence.SequenceId, sequence.ClipDirectory, sequence.Beats[0]),
            MaxSpeechWords = 0, MaxSpeechCharacters = 600,
        };
        var openingResult = await coordinator.RequestAsync(opening);
        Check(openingResult.Completed && openingResult.AuthoredSourceId == "sequence:zero-introduction:intro-01",
            "completed authored opening has its own delivery source id");
        var story = opening with
        {
            ProviderContext = new AuthoredBeatContext("prologue-story", "", new AuthoredBeat
            {
                BeatId = "EP-HIST-09", ClipId = "EP-HIST-09", Text = "I don't necessarily agree with everything Dad believes.",
                Emotion = "neutral", Intent = "statement"
            }, TextOnly: true),
        };
        voice.SetFallback(new FailingVoiceProvider());
        var storyResult = await coordinator.RequestAsync(story);
        Check(storyResult.Completed && storyResult.AuthoredSourceId == "sequence:prologue-story:EP-HIST-09",
            "text-only prologue completes with a source id without using the voice fallback");
        var neutral = concept.Beats.First(item => item.BeatId == "en-passant.clarify-neutral");
        var neutralResult = await coordinator.RequestAsync(LessonRequest("journal-delivery", concept, neutral));
        Check(neutralResult.Completed && neutral.TextOnly && !neutral.AnswerBearing,
            "neutral clarification is text-only and does not expose an answer");
        voice.SetFallback(new SilentVoiceProvider());
        var pending = coordinator.RequestAsync(LessonRequest("journal-delivery", concept, intro));
        await NextFrame();
        coordinator.CancelActive("journal-test-interrupted");
        var interrupted = await pending;
        Check(interrupted.Cancelled && interrupted.AuthoredSourceId is null,
            "interrupted authored introduction does not provide a delivery source id");
        coordinator.Shutdown(); coordinator.QueueFree(); await NextFrame();
    }

    private async Task LessonPathAsync()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "caissa-lesson-smoke",
            Guid.NewGuid().ToString("N"));
        var coordinator = await CreateCoordinatorAsync(
            new RecordingPresentation(),
            new AuthoredDialogueProvider(),
            new SilentVoiceProvider());
        try
        {
            var concept = ZeroConceptCatalog.EnPassant;
            var ledger = new ZeroConceptLedger(
                Path.Combine(directory, "profile.json"),
                "smoke-profile");
            ledger.EnsureConcept(concept);
            for (var game = 1; game <= 3; game++)
            {
                ledger.RecordCompletedGame($"game-{game}");
            }

            coordinator.BeginSession("lesson-smoke");
            var intro = concept.Beats.First(beat =>
                beat.Kind == ZeroConceptBeatKind.Introduction);
            var state = ZeroLessonController.Start("lesson-intro", concept, "board-1", 3);
            var introResult = await coordinator.RequestAsync(
                LessonRequest("lesson-smoke", concept, intro));
            Check(
                introResult.Completed &&
                introResult.Speech == intro.Text &&
                introResult.DialogueProvider.StartsWith("authored", StringComparison.Ordinal),
                "en passant introduction completes verbatim through the authored provider");

            state = ZeroLessonController.IntroExposed(state);
            state = ZeroLessonController.IntroCompleted(state);
            var introduced = ledger.RecordIntroduction(
                concept.ConceptId,
                "game-3",
                "smoke-intro",
                3);
            Check(
                introduced.RecallStatus == ZeroConceptRecallStatus.Introduced,
                "completed introduction writes the introduced milestone");

            ledger.RecordCompletedGame("game-4");
            ledger.RecordCompletedGame("game-5");
            Check(
                ledger.DueConcepts(1).Single().ConceptId == concept.ConceptId,
                "introduced concept becomes due after the review boundary");

            state = ZeroLessonController.BeginQuiz(state, "q-wrong");
            state = ZeroLessonController.QuizExposed(state);
            var quiz = concept.Beats.First(beat => beat.Kind == ZeroConceptBeatKind.Quiz);
            var quizResult = await coordinator.RequestAsync(
                LessonRequest("lesson-smoke", concept, quiz));
            Check(
                quizResult.Completed && quizResult.Speech == quiz.Text,
                "authored en passant quiz completes verbatim");

            var wrongGrade = ZeroConceptGrader.Grade(
                concept,
                "I can take it whenever I want, even later.");
            Check(
                wrongGrade.Result == ZeroConceptGradeResult.Incorrect,
                "a contradiction is graded incorrect by the rubric");
            var wrongRecord = ledger.RecordAttempt(
                concept,
                LessonAttempt(
                    concept,
                    "attempt-wrong",
                    ZeroLessonFlow.ToAttemptResult(wrongGrade.Result, assisted: false),
                    assisted: false,
                    ledger.CompletedGames + 1));
            var wrong = ZeroLessonFlow.ApplyAnswer(
                state,
                concept,
                wrongGrade,
                assisted: false,
                reviewEligible: true,
                attemptId: "attempt-wrong");
            state = wrong.State;
            Check(
                wrong.Beat?.Kind == ZeroConceptBeatKind.Correction &&
                state.Node == ZeroLessonNode.ReinforcementScheduled &&
                wrongRecord.RecallStatus == ZeroConceptRecallStatus.NeedsReinforcement,
                "wrong answer plays correction and schedules reinforcement");
            var correctionResult = await coordinator.RequestAsync(
                LessonRequest("lesson-smoke", concept, wrong.Beat!));
            Check(
                correctionResult.Completed && correctionResult.Speech == wrong.Beat!.Text,
                "authored correction completes verbatim");

            ledger.RecordCompletedGame("game-6");
            var correctText =
                "The pawn moved two squares from its starting square and landed beside mine. " +
                "I capture it on the passed-over square on my next move, if it is legal.";
            var correctGrade = ZeroConceptGrader.Grade(concept, correctText);
            Check(
                correctGrade.Result == ZeroConceptGradeResult.Correct,
                "complete natural-language answer satisfies every rubric criterion");

            var assistedRecord = ledger.RecordAttempt(
                concept,
                LessonAttempt(
                    concept,
                    "attempt-assisted",
                    ZeroLessonFlow.ToAttemptResult(correctGrade.Result, assisted: true),
                    assisted: true,
                    ledger.CompletedGames + 1));
            var assisted = ZeroLessonFlow.ApplyAnswer(
                AwaitingLesson(concept, "q-assisted"),
                concept,
                correctGrade,
                assisted: true,
                reviewEligible: true,
                attemptId: "attempt-assisted");
            Check(
                assisted.Beat?.BeatId ==
                    ZeroConceptCatalog.EnPassantAssistedConfirmationBeatId &&
                assisted.State.Node == ZeroLessonNode.Complete &&
                !assisted.AwardedIndependentCredit,
                "assisted correct answer uses the practice confirmation, not recall");
            Check(
                assistedRecord.RecallStatus != ZeroConceptRecallStatus.RecallDemonstrated &&
                assistedRecord.LastQualifiedRecallAtUtc is null,
                "assisted answer never awards independent recall");
            var assistedResult = await coordinator.RequestAsync(
                LessonRequest("lesson-smoke", concept, assisted.Beat!));
            Check(
                assistedResult.Completed && assistedResult.Speech == assisted.Beat!.Text,
                "assisted confirmation completes verbatim");

            var exposedState = ZeroLessonController.AnswerExposed(AwaitingLesson(concept, "q-exposed"));
            var practice = ZeroLessonFlow.ApplyAnswer(exposedState, concept, correctGrade,
                assisted: false, reviewEligible: true, attemptId: "attempt-exposed");
            var practiceRecord = ledger.RecordAttempt(concept,
                LessonAttempt(concept, "attempt-exposed", ZeroConceptAttemptResult.Correct,
                    assisted: false, ledger.CompletedGames + 1) with
                { IndependentRecallEligible = practice.IndependentAssessmentEligible });
            Check(!practice.AwardedIndependentCredit && !practice.IndependentAssessmentEligible &&
                practice.Beat?.BeatId == concept.AssistedConfirmationBeatId &&
                practiceRecord.LastQualifiedRecallAtUtc is null,
                "answer exposed before correct response remains practice in feedback and ledger");

            ledger.RecordCompletedGame("game-7");
            var independentRecord = ledger.RecordAttempt(
                concept,
                LessonAttempt(
                    concept,
                    "attempt-independent",
                    ZeroLessonFlow.ToAttemptResult(correctGrade.Result, assisted: false),
                    assisted: false,
                    ledger.CompletedGames + 1));
            var independent = ZeroLessonFlow.ApplyAnswer(
                AwaitingLesson(concept, "q-independent"),
                concept,
                correctGrade,
                assisted: false,
                reviewEligible: true,
                attemptId: "attempt-independent");
            Check(
                independent.State.Node == ZeroLessonNode.Complete &&
                independent.AwardedIndependentCredit &&
                independentRecord.RecallStatus == ZeroConceptRecallStatus.RecallDemonstrated,
                "independent correct answer awards recall through the same flow");
            Check(
                !ledger.DueConcepts(1).Any(),
                "demonstrated recall moves the next review boundary forward");
        }
        finally
        {
            coordinator.Shutdown();
            coordinator.QueueFree();
            await NextFrame();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static ZeroLessonState ReconstructedLesson(ZeroConceptDefinition concept)
    {
        var state = ZeroLessonController.Start("lesson-reconstructed", concept, "board-1", 3);
        state = ZeroLessonController.IntroExposed(state);
        return ZeroLessonController.IntroCompleted(state);
    }

    private static ZeroLessonState AwaitingLesson(
        ZeroConceptDefinition concept,
        string questionId)
    {
        var state = ZeroLessonController.BeginQuiz(
            ReconstructedLesson(concept),
            questionId);
        return ZeroLessonController.QuizExposed(state);
    }

    private static CharacterDialogueRequest LessonRequest(
        string session,
        ZeroConceptDefinition concept,
        ZeroConceptBeat beat) =>
        Request(
            session,
            DialogueTrigger.AuthoredReaction,
            CharacterQuestionKind.None,
            providerPreference: DialogueProviderPreference.Authored) with
        {
            ProviderContext = new AuthoredLessonContext(
                concept.ConceptId,
                beat,
                "res://assets/voice/zero/lessons"),
            MaxSpeechWords = 0,
            MaxSpeechCharacters = 600,
        };

    private static ZeroConceptAttempt LessonAttempt(
        ZeroConceptDefinition concept,
        string attemptId,
        ZeroConceptAttemptResult result,
        bool assisted,
        int gameNumber) =>
        new(
            attemptId,
            concept.ConceptId,
            concept.Revision,
            concept.RubricVersion,
            $"game-{gameNumber}",
            gameNumber,
            "smoke-question",
            result,
            ZeroConceptEvidenceMode.Deterministic,
            assisted,
            PlayerProfileId: "smoke-profile",
            SessionId: "smoke-session",
            LessonId: "smoke-lesson",
            InputOrigin: ZeroAnswerOrigin.AutomatedAcceptance,
            EvidenceKind: ZeroConceptEvidenceKind.VerbalRecall,
            SubmittedAnswer: "smoke answer",
            LessonTransition: "test",
            IndependentRecallEligible: !assisted);

    private async Task NextFrame() =>
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static void Check(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }

        GD.Print($"interaction-smoke: ok: {label}");
    }

    private sealed class RecordingPresentation : IInteractionPresentation
    {
        public readonly List<string> Events = new();
        public Func<bool>? AudioGate { get; private set; }

        public double SettleSeconds => 0.02;

        public void BindVoice(AudioStreamPlayer? voice, Func<bool>? isCurrent)
        {
            AudioGate = isCurrent;
        }

        public void BeginListening(PresentationCue cue) => Events.Add("listening");

        public void BeginProcessing(PresentationCue cue) => Events.Add("processing");

        public void BeginSpeaking(PresentationCue cue, string? poseId = null) =>
            Events.Add($"speaking:{poseId ?? "cue"}");

        public void EndSpeaking(bool interrupted = false)
        {
            Events.Add(interrupted ? "interrupt" : "end-speaking");
            // The real controller holds Settling for SettleSeconds and then
            // returns to Idle; record the terminal face of that transition.
            Events.Add("idle");
        }

        public void RestoreIdle() => Events.Add("idle");
    }

    private sealed class FailingDialogueProvider : ICharacterDialogueProvider
    {
        public string ProviderId => "failing";

        public Task<CharacterDialogueResponse> GenerateAsync(
            CharacterDialogueRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(CharacterDialogueResponse.Failed("boom"));
    }

    private sealed class FailingVoiceProvider : ICharacterVoiceProvider
    {
        public string ProviderId => "must-not-be-called";
        public Task<VoicePreparedAudio> PrepareAsync(CharacterDialogueRequest request, string speech, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Text-only lines must not synthesize voice.");
    }

    private sealed class SlowDialogueProvider : ICharacterDialogueProvider
    {
        private readonly ScriptedDialogueProvider _inner = new();

        public string ProviderId => "slow-scripted";

        public async Task<CharacterDialogueResponse> GenerateAsync(
            CharacterDialogueRequest request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(400, cancellationToken);
            return await _inner.GenerateAsync(request, cancellationToken);
        }
    }
}
