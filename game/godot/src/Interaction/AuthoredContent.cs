using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>The authored beat a provider was asked to speak.</summary>
public sealed record AuthoredBeatContext(
    string SequenceId,
    string ClipDirectory,
    AuthoredBeat Beat,
    bool TextOnly = false);

/// <summary>The authored reaction a provider was asked to speak.</summary>
public sealed record AuthoredReactionContext(AuthoredReaction Reaction, string ClipDirectory);

/// <summary>
/// One catalog-authored teaching beat. The controller owns selection and state;
/// the provider only speaks the exact selected line.
/// </summary>
public sealed record AuthoredLessonContext(
    string ConceptId,
    ZeroConceptBeat Beat,
    string ClipDirectory);

/// <summary>
/// Reads the runtime copies of the authored data. Loading is explicit: the
/// caller supplies the path, and malformed content fails loudly instead of
/// silently disabling the introduction.
/// </summary>
public static class AuthoredContentLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AuthoredSequence LoadSequence(
        string path,
        IReadOnlySet<string>? allowedPoseIds = null)
    {
        var sequence = Deserialize<AuthoredSequence>(path);
        var errors = sequence.Validate(allowedPoseIds);
        if (errors.Count > 0)
        {
            throw new InvalidDataException(
                $"{path}: " + string.Join("; ", errors));
        }

        return sequence;
    }

    public static AuthoredReactionRegistry LoadReactions(
        string path,
        IReadOnlySet<string>? allowedPoseIds = null)
    {
        var document = Deserialize<ReactionDocument>(path);
        if (string.IsNullOrWhiteSpace(document.ClipDirectory))
        {
            throw new InvalidDataException($"{path}: clip_directory is required");
        }

        try
        {
            return new AuthoredReactionRegistry(
                document.Reactions,
                document.ClipDirectory,
                allowedPoseIds);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException($"{path}: {error.Message}", error);
        }
    }

    private sealed class ScriptedLineDocument
    {
        public string ClipDirectory { get; init; } = string.Empty;
        public List<ScriptedLine> Lines { get; init; } = new();
    }

    private sealed class ScriptedLine
    {
        public string LineId { get; init; } = string.Empty;
        public string ClipId { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    /// Load the fixed scripted fallback lines. They are matched to voice clips by
    /// exact normalized text; a changed line falls back to live synthesis rather
    /// than playing the wrong recording.
    /// </summary>
    public static ScriptedVoicePack LoadScriptedVoice(string path)
    {
        var document = Deserialize<ScriptedLineDocument>(path);
        if (string.IsNullOrWhiteSpace(document.ClipDirectory))
        {
            throw new InvalidDataException($"{path}: clip_directory is required");
        }

        if (document.Lines is null || document.Lines.Count == 0)
        {
            throw new InvalidDataException($"{path}: scripted lines are empty");
        }

        var lineIds = new HashSet<string>(StringComparer.Ordinal);
        var clipIdsByText = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in document.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.LineId) || !lineIds.Add(line.LineId))
            {
                throw new InvalidDataException(
                    $"{path}: line_id is missing or duplicated");
            }

            if (string.IsNullOrWhiteSpace(line.ClipId) ||
                line.ClipId.Contains("..", StringComparison.Ordinal) ||
                line.ClipId.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                throw new InvalidDataException(
                    $"{path}: {line.LineId} has an unsafe clip_id");
            }

            if (string.IsNullOrWhiteSpace(line.Text) || line.Text.Length > 400)
            {
                throw new InvalidDataException(
                    $"{path}: {line.LineId} text must be 1-400 characters");
            }

            var key = ScriptedVoicePack.Normalize(line.Text);
            if (!clipIdsByText.TryAdd(key, line.ClipId))
            {
                throw new InvalidDataException(
                    $"{path}: duplicate scripted text at {line.LineId}");
            }
        }

        return new ScriptedVoicePack(document.ClipDirectory, clipIdsByText);
    }

    /// <summary>Approved clips are separate from generated candidates.</summary>
    private static string ApprovedClipPath(string directory, string clipId) =>
        $"{directory.TrimEnd('/')}/approved/{clipId}.wav";

    private static string CandidateClipPath(string directory, string clipId) =>
        $"{directory.TrimEnd('/')}/candidates/{clipId}.wav";

    /// <summary>
    /// Resolve the best available clip once. Callers use the same answer for
    /// logging and playback, so a logged status cannot disagree with the file
    /// that is actually loaded.
    /// </summary>
    public static (string Path, string Status) ResolveClip(
        string directory,
        string clipId,
        bool includeCandidates)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(clipId))
        {
            return (string.Empty, "missing");
        }

        var approved = ApprovedClipPath(directory, clipId);
        if (WavFile.Exists(approved))
        {
            return (approved, "approved");
        }

        if (includeCandidates)
        {
            var candidate = CandidateClipPath(directory, clipId);
            if (WavFile.Exists(candidate))
            {
                return (candidate, "candidate");
            }
        }

        return (string.Empty, "missing");
    }

    private static T Deserialize<T>(string path) where T : class
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("path is required", nameof(path));
        }

        if (!Godot.FileAccess.FileExists(path))
        {
            throw new FileNotFoundException($"authored data was not found: {path}");
        }

        var text = Godot.FileAccess.GetFileAsString(path);
        return JsonSerializer.Deserialize<T>(text, JsonOptions)
            ?? throw new InvalidDataException($"{path}: empty or null JSON document");
    }

    private sealed class ReactionDocument
    {
        public string ClipDirectory { get; init; } = string.Empty;
        public List<AuthoredReaction> Reactions { get; init; } = new();
    }
}

/// <summary>
/// Exact-text lookup for fixed scripted fallback lines. Missing or unapproved
/// clips resolve to false, so the caller can use live synthesis.
/// </summary>
public sealed class ScriptedVoicePack
{
    private readonly IReadOnlyDictionary<string, string> _clipIdsByText;
    private readonly string _clipDirectory;

    internal ScriptedVoicePack(
        string clipDirectory,
        IReadOnlyDictionary<string, string> clipIdsByText)
    {
        _clipDirectory = clipDirectory;
        _clipIdsByText = clipIdsByText;
    }

    public int Count => _clipIdsByText.Count;

    public bool TryResolve(
        string speech,
        bool includeCandidates,
        out string clipId,
        out string path,
        out string status)
    {
        clipId = string.Empty;
        path = string.Empty;
        status = "missing";
        if (string.IsNullOrWhiteSpace(speech) ||
            !_clipIdsByText.TryGetValue(Normalize(speech), out var resolvedClip))
        {
            return false;
        }

        var clip = AuthoredContentLoader.ResolveClip(
            _clipDirectory,
            resolvedClip,
            includeCandidates);
        if (clip.Status == "missing")
        {
            return false;
        }

        clipId = resolvedClip;
        path = clip.Path;
        status = clip.Status;
        return true;
    }

    internal static string Normalize(string text) =>
        string.Join(
            ' ',
            (text ?? string.Empty)
                .Trim()
                .ToLowerInvariant()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// Model-free provider for authored beats and reactions. The request owns the
/// exact line; this provider never rewrites, summarizes or improvises it.
/// </summary>
public sealed class AuthoredDialogueProvider : ICharacterDialogueProvider
{
    public string ProviderId => "authored";

    public Task<CharacterDialogueResponse> GenerateAsync(
        CharacterDialogueRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(request.ProviderContext switch
        {
            AuthoredBeatContext beat => new CharacterDialogueResponse(
                beat.Beat.Text,
                beat.Beat.Emotion,
                beat.Beat.Intent,
                Pose(beat.Beat.PoseId, request),
                false,
                $"authored:sequence:{beat.SequenceId}:{beat.Beat.BeatId}",
                null),
            AuthoredReactionContext reaction => new CharacterDialogueResponse(
                reaction.Reaction.Text,
                reaction.Reaction.Emotion,
                reaction.Reaction.Intent,
                Pose(reaction.Reaction.PoseId, request),
                false,
                $"authored:reaction:{reaction.Reaction.ReactionId}",
                null),
            AuthoredLessonContext lesson => new CharacterDialogueResponse(
                lesson.Beat.Text,
                lesson.Beat.Emotion,
                lesson.Beat.Intent,
                Pose(lesson.Beat.PoseId, request),
                false,
                $"authored:lesson:{lesson.ConceptId}:{lesson.Beat.BeatId}",
                null),
            _ => CharacterDialogueResponse.Failed(
                "authored provider requires authored beat, reaction or lesson context"),
        });
    }

    private static string? Pose(string? poseId, CharacterDialogueRequest request) =>
        !string.IsNullOrWhiteSpace(poseId) && request.AllowedPoseIds.Contains(poseId)
            ? poseId
            : null;
}

/// <summary>
/// Prefers an approved authored or fixed scripted clip, then (only in audition
/// mode) a generated candidate, then the live voice provider. It never starts
/// playback; the coordinator remains the single audio authority.
/// </summary>
public sealed class AuthoredVoiceProvider : ICharacterVoiceProvider
{
    private ICharacterVoiceProvider? _fallback;
    private ScriptedVoicePack? _scripted;

    public bool IncludeCandidates { get; init; }

    public string ProviderId =>
        _fallback is { } fallback ? $"authored+{fallback.ProviderId}" : "authored";

    public void SetFallback(ICharacterVoiceProvider? fallback) => _fallback = fallback;

    public void SetScriptedVoice(ScriptedVoicePack? scripted) => _scripted = scripted;

    public async Task<VoicePreparedAudio> PrepareAsync(
        CharacterDialogueRequest request,
        string speech,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.ProviderContext is AuthoredBeatContext { TextOnly: true })
            return VoicePreparedAudio.Silent(SpeechTiming.EstimateSeconds(speech));
        if (request.ProviderContext is AuthoredLessonContext { Beat.TextOnly: true })
            return VoicePreparedAudio.Silent(SpeechTiming.EstimateSeconds(speech));
        var (directory, clipId) = request.ProviderContext switch
        {
            AuthoredBeatContext beat => (beat.ClipDirectory, beat.Beat.ClipId),
            AuthoredReactionContext reaction =>
                (reaction.ClipDirectory, reaction.Reaction.ClipId ?? string.Empty),
            AuthoredLessonContext lesson =>
                (lesson.ClipDirectory, lesson.Beat.BeatId),
            _ => (string.Empty, string.Empty),
        };

        var clip = AuthoredContentLoader.ResolveClip(
            directory,
            clipId,
            IncludeCandidates);
        if (clip.Status != "missing" && WavFile.TryLoad(clip.Path, out var wav))
        {
            return VoicePreparedAudio.Spoken(
                wav,
                null,
                $"authored:{clip.Status}:{clipId}");
        }

        var authored = request.ProviderContext is
            AuthoredBeatContext or AuthoredReactionContext or AuthoredLessonContext;
        if (!authored &&
            _scripted is { } scripted &&
            scripted.TryResolve(
                speech,
                IncludeCandidates,
                out var scriptedClip,
                out var scriptedPath,
                out var scriptedStatus) &&
            WavFile.TryLoad(scriptedPath, out var scriptedWav))
        {
            GD.Print($"scripted-voice: clip={scriptedClip} status={scriptedStatus}");
            return VoicePreparedAudio.Spoken(
                scriptedWav,
                null,
                $"scripted:{scriptedStatus}:{scriptedClip}");
        }

        if (_fallback is null)
        {
            return VoicePreparedAudio.Silent(SpeechTiming.EstimateSeconds(speech));
        }

        return await _fallback.PrepareAsync(request, speech, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>Deterministic source choice; the model is never allowed to choose itself.</summary>
public enum DialogueSourceKind
{
    Silence,
    AuthoredNarrative,
    AuthoredInstructional,
    AuthoredReaction,
    ScriptedFacts,
    LiveModel,
}

public sealed record DialogueSourceQuery(
    DialogueTrigger Trigger,
    bool IsQuestion,
    bool AuthoredSequenceEligible,
    bool AuthoredReactionEligible,
    bool HasVerifiedFacts,
    bool ModelReady,
    bool HintLike);

/// <summary>
/// The ordering is fixed: authored narrative, authored instruction, verified
/// authored reaction, scripted facts, live model, silence. Hints always stay
/// scripted so a model cannot invent a move. Unsolicited commentary with no
/// verified fact is silence.
/// </summary>
public static class DialogueSourceSelector
{
    public static DialogueSourceKind Select(DialogueSourceQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AuthoredSequenceEligible)
        {
            return DialogueSourceKind.AuthoredNarrative;
        }

        if (query.HintLike)
        {
            return DialogueSourceKind.ScriptedFacts;
        }

        if (query.AuthoredReactionEligible && query.HasVerifiedFacts)
        {
            return DialogueSourceKind.AuthoredReaction;
        }

        if (query.IsQuestion)
        {
            return query.ModelReady
                ? DialogueSourceKind.LiveModel
                : DialogueSourceKind.ScriptedFacts;
        }

        if (!query.HasVerifiedFacts)
        {
            return DialogueSourceKind.Silence;
        }

        return query.ModelReady
            ? DialogueSourceKind.LiveModel
            : DialogueSourceKind.ScriptedFacts;
    }
}
