using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>
/// The time and authority scope of one fact supplied to a character. Current
/// scopes belong to this board revision; history and lore must never be phrased
/// as if they happened on the current move.
/// </summary>
public enum ZeroEvidenceScope
{
    CurrentPosition,
    CurrentMatch,
    CurrentSession,
    TrainingHistory,
    CharacterIdentity,
    RelationshipKnowledge,
    NarrativeKnowledge,
}

/// <summary>
/// One stable, referee-owned fact. The id and provenance are part of the
/// contract so a prompt can cite a fact without inventing a source.
/// </summary>
public sealed record ZeroEvidenceFact(
    string FactId,
    ZeroEvidenceScope Scope,
    string Statement,
    string Provenance,
    string? SessionId = null,
    int? BoardRevision = null)
{
    public bool IsCurrent => Scope is
        ZeroEvidenceScope.CurrentPosition or
        ZeroEvidenceScope.CurrentMatch or
        ZeroEvidenceScope.CurrentSession;
}

/// <summary>Wire names and validation for the evidence contract.</summary>
public static class ZeroEvidence
{
    public static string Wire(ZeroEvidenceScope scope) => scope switch
    {
        ZeroEvidenceScope.CurrentPosition => "current_position",
        ZeroEvidenceScope.CurrentMatch => "current_match",
        ZeroEvidenceScope.CurrentSession => "current_session",
        ZeroEvidenceScope.TrainingHistory => "training_history",
        ZeroEvidenceScope.CharacterIdentity => "character_identity",
        ZeroEvidenceScope.RelationshipKnowledge => "relationship_knowledge",
        ZeroEvidenceScope.NarrativeKnowledge => "narrative_knowledge",
        _ => "unknown",
    };

    /// <summary>Prompt-facing rule for a scope. It is guidance, never new data.</summary>
    public static string Guidance(ZeroEvidenceScope scope) => scope switch
    {
        ZeroEvidenceScope.CurrentPosition =>
            "Describes the current board only. It may change after a move.",
        ZeroEvidenceScope.CurrentMatch =>
            "Describes this match. Use it only when the game is actually over.",
        ZeroEvidenceScope.CurrentSession =>
            "Describes the training session, not the position.",
        ZeroEvidenceScope.TrainingHistory =>
            "Describes earlier completed games. Never present it as the current game, "
            + "the current move or a fresh result.",
        ZeroEvidenceScope.CharacterIdentity =>
            "Characterisation only. It is not a chess fact.",
        ZeroEvidenceScope.RelationshipKnowledge =>
            "Relationship context only. It is not evidence about the position.",
        ZeroEvidenceScope.NarrativeKnowledge =>
            "Audible lore only. Nothing outside the supplied narrative facts may be "
            + "confirmed or hinted at.",
        _ => "Unscoped evidence must not be used.",
    };

    /// <summary>
    /// Validate the scope invariants. Current facts carry the session and board
    /// revision they describe; historical and lore facts carry neither, so a
    /// stale fact cannot masquerade as current.
    /// </summary>
    public static IReadOnlyList<string> Validate(IEnumerable<ZeroEvidenceFact>? facts)
    {
        var errors = new List<string>();
        if (facts is null)
        {
            return errors;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in facts)
        {
            if (fact is null)
            {
                errors.Add("evidence contains a null fact");
                continue;
            }

            if (string.IsNullOrWhiteSpace(fact.FactId))
            {
                errors.Add("evidence fact_id is required");
            }
            else
            {
                ZeroCheck.SnakeCaseName(errors, "evidence.fact_id", fact.FactId);
                if (!ids.Add(fact.FactId))
                {
                    errors.Add($"duplicate evidence fact_id '{fact.FactId}'");
                }
            }

            if (string.IsNullOrWhiteSpace(fact.Statement))
            {
                errors.Add($"{fact.FactId}: statement is required");
            }

            if (string.IsNullOrWhiteSpace(fact.Provenance))
            {
                errors.Add($"{fact.FactId}: provenance is required");
            }

            if (fact.IsCurrent)
            {
                if (string.IsNullOrWhiteSpace(fact.SessionId))
                {
                    errors.Add($"{fact.FactId}: current facts require a session id");
                }

                if (fact.BoardRevision is null or < 0)
                {
                    errors.Add($"{fact.FactId}: current facts require a board revision");
                }
            }
            else if (fact.SessionId is not null || fact.BoardRevision is not null)
            {
                errors.Add(
                    $"{fact.FactId}: {Wire(fact.Scope)} must not carry a session id " +
                    "or board revision");
            }
        }

        return errors;
    }

    /// <summary>
    /// Validate scope plus the exact session and revision this request describes.
    /// An old position fact cannot be reused after a move even if its own shape
    /// is valid.
    /// </summary>
    public static IReadOnlyList<string> ValidateForCurrent(
        IEnumerable<ZeroEvidenceFact>? facts,
        string sessionId,
        long boardRevision)
    {
        var materialised = facts?.ToArray() ?? Array.Empty<ZeroEvidenceFact>();
        var errors = Validate(materialised).ToList();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            errors.Add("current evidence requires a request session id");
            return errors;
        }

        foreach (var fact in materialised.Where(fact => fact is { IsCurrent: true }))
        {
            if (!string.Equals(fact.SessionId, sessionId, StringComparison.Ordinal))
            {
                errors.Add(
                    $"{fact.FactId}: current fact belongs to session " +
                    $"'{fact.SessionId}', not '{sessionId}'");
            }

            if (fact.BoardRevision != boardRevision)
            {
                errors.Add(
                    $"{fact.FactId}: current fact is from board revision " +
                    $"{fact.BoardRevision}, not {boardRevision}");
            }
        }

        return errors;
    }

    /// <summary>
    /// Build a past-tense performance fact from completed games. Zero completed
    /// games means there is no assessment evidence and returns null rather than
    /// inventing a grade or a streak.
    /// </summary>
    public static ZeroEvidenceFact? PerformanceHistory(
        int gamesCompleted,
        int totalGames,
        int wins,
        int draws,
        int losses)
    {
        if (gamesCompleted <= 0)
        {
            return null;
        }

        var statement =
            "In earlier completed games in this training block: " +
            $"{gamesCompleted}/{totalGames} completed, {wins} wins, " +
            $"{draws} draws, {losses} losses.";

        return new ZeroEvidenceFact(
            "history_performance",
            ZeroEvidenceScope.TrainingHistory,
            statement,
            "training ledger:completed games");
    }

    /// <summary>
    /// Build narrative evidence from the audible lore ledger. Locked facts never
    /// enter the list, so a filter cannot leak their text by omission.
    /// </summary>
    public static IReadOnlyList<ZeroEvidenceFact> FromAudibleLore(
        IEnumerable<ZeroLoreFact>? facts) =>
        facts?
            .Where(fact => fact.PlayerMayHear)
            .Select(fact => new ZeroEvidenceFact(
                "narrative_" + Regex.Replace(
                    fact.FactId.ToLowerInvariant(),
                    "[^a-z0-9]+",
                    "_").Trim('_'),
                ZeroEvidenceScope.NarrativeKnowledge,
                fact.Text,
                "lore ledger:audible_facts"))
            .ToArray() ?? Array.Empty<ZeroEvidenceFact>();
}
