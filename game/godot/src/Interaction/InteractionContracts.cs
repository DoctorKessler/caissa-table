using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using CaissaGame.Presentation.Characters;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>Why the application is asking a character to speak.</summary>
public enum DialogueTrigger
{
    SessionStart,
    PlayerMove,
    DirectQuestion,
    AssistanceRequest,
    MatchCompletion,
    Inactivity,
    AuthoredSequence,
    AuthoredReaction,
}

/// <summary>The player-facing training request kind. It is not a chess rules type.</summary>
public enum CharacterQuestionKind
{
    None,
    Freeform,
    Evaluation,
    Hint,
    LastMove,
    Performance,
    Tactics,
}

/// <summary>The explicit terminal and in-flight phases of one dialogue transaction.</summary>
public enum InteractionPhase
{
    Queued,
    Generating,
    PreparingVoice,
    Playing,
    Settling,
    Completed,
    Cancelled,
    Failed,
    Denied,
}

/// <summary>Provider preference for one request; policy still owns the final choice.</summary>
public enum DialogueProviderPreference
{
    Default,
    Scripted,
    Model,
    Authored,
}

/// <summary>
/// The referee-owned facts a character may use. Every value is copied from
/// <c>GameSession</c>, the match archive or the rating/training ledger; a provider
/// may interpret this object but never write back to it.
/// </summary>
public sealed record CharacterDialogueFacts(
    string CharacterName,
    string OpponentName,
    string Phase,
    int Ply,
    string? PlayerMove,
    string? OpponentMove,
    string? LastMove,
    int MaterialBalancePlayerPawns,
    bool PlayerInCheck,
    bool OpponentInCheck,
    string? Result,
    string? Termination,
    bool? PlayerWon,
    string? Evaluation,
    string? Hint,
    string? Performance,
    string? TrainingFocus,
    string? Greeting,
    string? Question,
    IReadOnlyCollection<string>? LegalMoves = null,
    IReadOnlyList<ZeroEvidenceFact>? Evidence = null,
    string? Tactics = null);

/// <summary>
/// One immutable dialogue request. The coordinator fills
/// <see cref="InteractionId"/>; the caller supplies the session, revision and
/// already-built referee facts. <see cref="ProviderContext"/> is opaque to the
/// coordinator and is owned by a provider stack (for example a prepared
/// <c>ZeroChatRequest</c>).
/// </summary>
public sealed record CharacterDialogueRequest(
    string InteractionId,
    string CharacterId,
    string SessionId,
    DialogueTrigger Trigger,
    CharacterQuestionKind QuestionKind,
    bool Significant,
    string PlayerQuestion,
    string LlmPrompt,
    int BoardStateRevision,
    CharacterDialogueFacts Facts,
    IReadOnlySet<string> AllowedPoseIds,
    IReadOnlySet<string> AllowedEmotionTags,
    IReadOnlySet<string> AllowedIntentTags,
    DialogueProviderPreference ProviderPreference,
    bool RequireCurrentRevision,
    string VoiceId,
    object? ProviderContext,
    int MaxSpeechWords = 0,
    int MaxSpeechCharacters = 280,
    ZeroAssistanceLevel AssistanceLevel = ZeroAssistanceLevel.None)
{
    /// <summary>Scheduling priority derived only from the trigger.</summary>
    public int Priority => PriorityFor(Trigger);

    /// <summary>True for a player-initiated question or assistance request.</summary>
    public bool IsQuestion => Trigger is DialogueTrigger.DirectQuestion or
        DialogueTrigger.AssistanceRequest;

    public static int PriorityFor(DialogueTrigger trigger) => trigger switch
    {
        DialogueTrigger.Inactivity => 10,
        DialogueTrigger.PlayerMove => 40,
        DialogueTrigger.SessionStart => 80,
        DialogueTrigger.AuthoredReaction => 55,
        DialogueTrigger.AuthoredSequence => 85,
        DialogueTrigger.MatchCompletion => 90,
        DialogueTrigger.AssistanceRequest => 95,
        DialogueTrigger.DirectQuestion => 100,
        _ => 0,
    };
}

/// <summary>A provider's raw reply. It is untrusted until the coordinator validates it.</summary>
public sealed record CharacterDialogueResponse(
    string Speech,
    string Emotion,
    string Intent,
    string? PoseId,
    bool FromModel,
    string Source,
    string? Error,
    SpeechBeatPlan? ModelPlan = null)
{
    public static CharacterDialogueResponse Failed(string error) =>
        new(string.Empty, string.Empty, string.Empty, null, false, "failed", error);
}

/// <summary>One interchangeable dialogue source. Implementations must not touch scene nodes.</summary>
public interface ICharacterDialogueProvider
{
    string ProviderId { get; }

    Task<CharacterDialogueResponse> GenerateAsync(
        CharacterDialogueRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Audio ready to play, or a silent/text-only lifetime to wait out.</summary>
public sealed record VoicePreparedAudio(
    byte[]? Wav,
    double? DurationSeconds,
    string Source,
    bool IsSilent,
    string? Error)
{
    public bool HasAudio => Wav is { Length: > 44 };

    public static VoicePreparedAudio Spoken(byte[] wav, double? duration, string source) =>
        new(wav, duration, source, false, null);

    public static VoicePreparedAudio Silent(double duration) =>
        new(null, duration, "silent", true, null);

    public static VoicePreparedAudio Unavailable(string error) =>
        new(null, null, "unavailable", true, error);
}

/// <summary>One interchangeable voice source. Implementations must not start playback.</summary>
public interface ICharacterVoiceProvider
{
    string ProviderId { get; }

    Task<VoicePreparedAudio> PrepareAsync(
        CharacterDialogueRequest request,
        string speech,
        CancellationToken cancellationToken);
}

/// <summary>Policy result for one request. The coordinator never re-derives it.</summary>
public sealed record InteractionPolicyDecision(
    bool Allowed,
    string Reason,
    int Priority,
    long CooldownRemainingMs,
    bool InterruptsActive);

/// <summary>The public, immutable view of one in-flight or finished transaction.</summary>
public sealed record InteractionTransactionSnapshot(
    string InteractionId,
    string CharacterId,
    string SessionId,
    DialogueTrigger Trigger,
    CharacterQuestionKind QuestionKind,
    int BoardStateRevision,
    int Priority,
    InteractionPhase Phase,
    string DialogueProvider,
    string VoiceProvider,
    string? Speech,
    string? PoseId,
    string Emotion,
    string Intent,
    long GenerationMs,
    long VoicePreparationMs,
    long PlaybackMs,
    long QueueDelayMs,
    long TimeToFirstAudioMs,
    long TotalMs,
    bool AudioPrepared,
    bool PlaybackStarted,
    bool PlaybackCompleted,
    string? CancelledReason,
    string? Failure);

/// <summary>A validated line, emitted before voice preparation so text is immediate.</summary>
public sealed record CharacterInteractionNotice(
    string InteractionId,
    string SessionId,
    DialogueTrigger Trigger,
    CharacterQuestionKind QuestionKind,
    string Speech,
    string? PoseId,
    PresentationCue Cue,
    string DialogueProvider,
    bool FromModel,
    ZeroAssistanceLevel AssistanceLevel = ZeroAssistanceLevel.None);

/// <summary>Terminal outcome of one transaction.</summary>
public sealed record CharacterInteractionResult(
    string InteractionId,
    string SessionId,
    DialogueTrigger Trigger,
    CharacterQuestionKind QuestionKind,
    InteractionPhase Phase,
    bool Completed,
    string? CancelledReason,
    string? Failure,
    string? Speech,
    string? PoseId,
    string DialogueProvider,
    string VoiceProvider,
    long GenerationMs,
    long VoicePreparationMs,
    long PlaybackMs,
    long QueueDelayMs,
    long TimeToFirstAudioMs,
    long TotalMs,
    string? AuthoredSourceId = null)
{
    public bool Cancelled => Phase == InteractionPhase.Cancelled;
}

/// <summary>
/// The narrow presentation seam used by the coordinator. It is implemented by
/// the existing <see cref="CharacterPresentationController"/> and by test doubles.
/// </summary>
public interface IInteractionPresentation
{
    double SettleSeconds { get; }

    void BindVoice(AudioStreamPlayer? voice, Func<bool>? isCurrent);

    void BeginListening(PresentationCue cue);

    void BeginProcessing(PresentationCue cue);

    void BeginSpeaking(PresentationCue cue, string? poseId = null);

    void EndSpeaking(bool interrupted = false);

    void RestoreIdle();
}
