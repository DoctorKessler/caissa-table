using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>Stable trigger ids. New triggers may be added without changing the contract.</summary>
public static class ZeroTriggers
{
    public const string MoveCommitted = "move_committed";
    public const string Capture = "capture";
    public const string Check = "check";
    public const string GameEnd = "game_end";
    public const string UserQuestion = "user_question";
    public const string IdleTurn = "idle_turn";
    public const string OpeningTransition = "opening_transition";
}

/// <summary>Scheduler priority; critical outranks low.</summary>
public enum CommentaryPriority
{
    Critical,
    High,
    Medium,
    Low,
}

/// <summary>
/// A candidate moment to speak, produced by the game's scheduler before any model
/// call. It names the position it belongs to, the evidence that justifies it and
/// when it stops being useful; it never carries speech or a pose.
/// </summary>
public sealed record CommentaryOpportunity(
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("opportunity_id")] string OpportunityId,
    [property: JsonPropertyName("trigger")] string Trigger,
    [property: JsonPropertyName("priority")] CommentaryPriority Priority,
    [property: JsonPropertyName("position_version")] long PositionVersion,
    [property: JsonPropertyName("created_at_ms")] long CreatedAtMs,
    [property: JsonPropertyName("expires_at_ms")] long ExpiresAtMs,
    [property: JsonPropertyName("evidence_ids")] IReadOnlyList<string> EvidenceIds,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("user_directed")] bool UserDirected)
{
    /// <summary>Every contract violation, in a stable order.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        ZeroCheck.Schema(
            errors, nameof(CommentaryOpportunity), Schema, ZeroSchemas.CommentaryOpportunity);
        ZeroCheck.StableId(errors, "opportunity_id", OpportunityId);
        ZeroCheck.StableId(errors, "trigger", Trigger);
        ZeroCheck.NotBlank(errors, "reason", Reason);
        ZeroCheck.NonNegative(errors, "position_version", PositionVersion);

        if (CreatedAtMs <= 0)
        {
            errors.Add("created_at_ms must be a positive Unix epoch millisecond value");
        }

        if (ExpiresAtMs <= CreatedAtMs)
        {
            errors.Add("expires_at_ms must be later than created_at_ms");
        }

        if (EvidenceIds is null || EvidenceIds.Count == 0)
        {
            errors.Add("evidence_ids must contain at least one id");
            return errors;
        }

        foreach (var id in EvidenceIds)
        {
            ZeroCheck.StableId(errors, "evidence_ids[]", id);
        }

        if (!ZeroCheck.AllUnique(EvidenceIds))
        {
            errors.Add("evidence_ids must be unique");
        }

        return errors;
    }

    /// <summary>Throw when the opportunity is not usable by the scheduler.</summary>
    /// <exception cref="ZeroContractException">One or more fields are invalid.</exception>
    public void EnsureValid()
    {
        var errors = Validate();
        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(CommentaryOpportunity), errors);
        }
    }
}
