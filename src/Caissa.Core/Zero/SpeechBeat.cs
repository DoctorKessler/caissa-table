using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>One spoken utterance with exactly one registered semantic pose.</summary>
public sealed record SpeechBeat(
    [property: JsonPropertyName("say")] string Say,
    [property: JsonPropertyName("pose_id")] string PoseId);

/// <summary>
/// The model's only successful output: one or two speech beats, an audit topic and
/// evidence ids from the supplied observation. Shape validation lives here; evidence
/// truth and lore checks belong to the Phase 3 validator.
/// </summary>
public sealed record SpeechBeatPlan(
    [property: JsonPropertyName("beats")] IReadOnlyList<SpeechBeat> Beats,
    [property: JsonPropertyName("evidence_ids")] IReadOnlyList<string> EvidenceIds,
    [property: JsonPropertyName("topic")] string Topic)
{
    public const int MinBeats = 1;
    public const int MaxBeats = 2;
    public const int MaxWordsPerBeat = 35;
    public const int MaxCharactersPerBeat = 280;

    /// <summary>
    /// Check the shape the game can enforce without trusting the model: beat count,
    /// word/character caps, plain speech, stable evidence ids and registered poses.
    /// </summary>
    /// <param name="registeredPoseIds">Semantic ids from the pose registry.</param>
    public IReadOnlyList<string> Validate(IReadOnlySet<string> registeredPoseIds)
    {
        ArgumentNullException.ThrowIfNull(registeredPoseIds);

        var errors = new List<string>();
        if (Beats is null)
        {
            errors.Add("beats is required");
        }
        else if (Beats.Count is < MinBeats or > MaxBeats)
        {
            errors.Add($"beats must contain {MinBeats}-{MaxBeats} entries, not {Beats.Count}");
        }
        else
        {
            for (var index = 0; index < Beats.Count; index++)
            {
                var beat = Beats[index];
                if (beat is null)
                {
                    errors.Add($"beats[{index}] must not be null");
                    continue;
                }

                ValidateSpeech(beat.Say, index, errors);

                if (string.IsNullOrWhiteSpace(beat.PoseId) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(
                        beat.PoseId, ZeroCheck.PoseIdPattern))
                {
                    errors.Add(
                        $"beats[{index}].pose_id must match {ZeroCheck.PoseIdPattern}");
                }
                else if (!registeredPoseIds.Contains(beat.PoseId))
                {
                    errors.Add(
                        $"beats[{index}].pose_id '{beat.PoseId}' is not registered");
                }
            }
        }

        if (EvidenceIds is null || EvidenceIds.Count == 0)
        {
            errors.Add("evidence_ids must contain at least one id");
        }
        else
        {
            foreach (var id in EvidenceIds)
            {
                ZeroCheck.StableId(errors, "evidence_ids[]", id);
            }

            if (!ZeroCheck.AllUnique(EvidenceIds))
            {
                errors.Add("evidence_ids must be unique");
            }
        }

        ZeroCheck.SnakeCaseName(errors, "topic", Topic);
        return errors;
    }

    /// <summary>Throw when the plan breaks the model output contract.</summary>
    /// <exception cref="ZeroContractException">One or more fields are invalid.</exception>
    public void EnsureValid(IReadOnlySet<string> registeredPoseIds)
    {
        var errors = Validate(registeredPoseIds);
        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(SpeechBeatPlan), errors);
        }
    }

    private static void ValidateSpeech(string? say, int index, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(say))
        {
            errors.Add($"beats[{index}].say is required");
            return;
        }

        if (say.Length > MaxCharactersPerBeat)
        {
            errors.Add(
                $"beats[{index}].say must be at most {MaxCharactersPerBeat} characters");
        }

        if (say.Any(char.IsControl))
        {
            errors.Add($"beats[{index}].say must not contain control characters");
        }

        if (say.IndexOfAny(['{', '}', '<', '>']) >= 0)
        {
            errors.Add($"beats[{index}].say must be plain speech, not markup or JSON");
        }

        var words = say.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > MaxWordsPerBeat)
        {
            errors.Add(
                $"beats[{index}].say must be at most {MaxWordsPerBeat} words, not {words.Length}");
        }
    }
}
