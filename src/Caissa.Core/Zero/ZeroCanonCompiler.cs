using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>
/// One fact as authored in <c>lore/zero/facts.json</c>. This is the archive
/// shape, not the runtime packet; the compiler translates it into
/// <see cref="ZeroLoreFact"/> only when the current phase permits it.
/// </summary>
public sealed record ZeroLoreLedgerFact(
    [property: JsonPropertyName("fact_id")] string? FactId,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("zero_knows_from")] NarrativePhase? ZeroKnowsFrom,
    [property: JsonPropertyName("player_may_hear_from")] NarrativePhase? PlayerMayHearFrom,
    [property: JsonPropertyName("reveal_milestone")] string? RevealMilestone,
    [property: JsonPropertyName("source_refs")] IReadOnlyList<string>? SourceRefs);

/// <summary>
/// The player-safe canon header. These fields are always supplied to Zero, so
/// they must not contain a secret, a late reveal or a locked ending premise.
/// </summary>
public sealed record ZeroLoreCanonHeader(
    [property: JsonPropertyName("identity")] string? Identity,
    [property: JsonPropertyName("role")] string? Role,
    [property: JsonPropertyName("motivation")] string? Motivation,
    [property: JsonPropertyName("source_refs")] IReadOnlyList<string>? SourceRefs);

/// <summary>
/// The hand-authored lore ledger. It is the source of truth for the compiler;
/// no identity, role, motivation, phase order or fact text is duplicated here.
/// </summary>
public sealed record ZeroLoreLedger(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("revision")] int Revision,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("canon")] ZeroLoreCanonHeader? Canon,
    [property: JsonPropertyName("phase_order")] IReadOnlyList<NarrativePhase>? PhaseOrder,
    [property: JsonPropertyName("facts")] IReadOnlyList<ZeroLoreLedgerFact>? Facts);

/// <summary>
/// One compilation. <see cref="Canon"/> is the only part that may be passed to
/// Zero. <see cref="BackendOnlyFacts"/> are canon facts Zero does not know; they
/// are exposed for backend scene construction and must never enter the model
/// packet.
/// </summary>
public sealed record ZeroCanonCompilation(
    [property: JsonPropertyName("canon")] ZeroCanonFacts Canon,
    [property: JsonPropertyName("backend_only_facts")]
    IReadOnlyList<ZeroLoreLedgerFact> BackendOnlyFacts,
    [property: JsonPropertyName("ledger_revision")] int LedgerRevision);

/// <summary>
/// Deterministically compiles the authored ledger into the bounded canon packet
/// for one narrative phase. The compiler is pure after loading: the caller owns
/// the phase and the set of completed reveal milestones.
/// </summary>
public static class ZeroCanonCompiler
{
    private static readonly NarrativePhase[] Phases =
    {
        NarrativePhase.Contact,
        NarrativePhase.Baseline,
        NarrativePhase.Coaching,
        NarrativePhase.Pressure,
        NarrativePhase.FinalAssessment,
    };

    private static readonly IReadOnlyList<NarrativePhase> PhaseOrder = Array.AsReadOnly(Phases);

    private static readonly HashSet<string> FactStatuses = new(StringComparer.Ordinal)
    {
        "canon",
        "draft",
        "retired",
    };

    private static readonly HashSet<string> NoMilestones = new(StringComparer.Ordinal);

    /// <summary>The fixed phase order the ledger must declare.</summary>
    public static IReadOnlyList<NarrativePhase> CanonicalPhaseOrder => PhaseOrder;

    /// <summary>Deserialize one ledger. The caller supplies the JSON text.</summary>
    public static ZeroLoreLedger Load(string json) => ZeroJson.Deserialize<ZeroLoreLedger>(json);

    /// <summary>
    /// Load one ledger from an explicit path. The compiler does not discover or
    /// hard-code repository paths; the narrative backend owns that decision.
    /// </summary>
    public static ZeroLoreLedger LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Load(File.ReadAllText(path));
    }

    /// <summary>Load and compile one ledger file for the current phase.</summary>
    public static ZeroCanonCompilation CompileFile(
        string path,
        NarrativePhase currentPhase,
        IReadOnlySet<string>? satisfiedMilestones = null) =>
        Compile(LoadFile(path), currentPhase, satisfiedMilestones);

    /// <summary>
    /// Compile only active canon facts whose <c>zero_knows_from</c> is at or
    /// before <paramref name="currentPhase"/>. Draft and retired entries are
    /// ignored. Facts Zero does not know are returned separately as backend-only
    /// facts. A known fact whose player gate is later, or whose milestone is not
    /// satisfied, is included with <c>player_may_hear = false</c> and added to
    /// <c>forbidden_spoiler_ids</c>.
    /// </summary>
    /// <exception cref="ZeroContractException">
    /// The ledger schema, header, phase order or fact metadata is invalid.
    /// </exception>
    public static ZeroCanonCompilation Compile(
        ZeroLoreLedger? ledger,
        NarrativePhase currentPhase,
        IReadOnlySet<string>? satisfiedMilestones = null)
    {
        if (!Enum.IsDefined(typeof(NarrativePhase), currentPhase))
        {
            throw new ArgumentOutOfRangeException(
                nameof(currentPhase),
                currentPhase,
                "Unknown narrative phase.");
        }

        var errors = Validate(ledger);
        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(ZeroLoreLedger), errors);
        }

        var value = ledger!;
        var header = value.Canon!;
        var currentIndex = PhaseIndex(currentPhase);
        var milestones = satisfiedMilestones ?? NoMilestones;
        var facts = new List<ZeroLoreFact>();
        var forbiddenIds = new List<string>();
        var backendOnly = new List<ZeroLoreLedgerFact>();

        foreach (var fact in value.Facts!)
        {
            if (!string.Equals(fact.Status, "canon", StringComparison.Ordinal))
            {
                continue;
            }

            if (fact.ZeroKnowsFrom is null)
            {
                backendOnly.Add(fact);
                continue;
            }

            if (PhaseIndex(fact.ZeroKnowsFrom.Value) > currentIndex)
            {
                continue;
            }

            var playerMayHear =
                fact.PlayerMayHearFrom is { } playerPhase &&
                PhaseIndex(playerPhase) <= currentIndex &&
                (fact.RevealMilestone is null || milestones.Contains(fact.RevealMilestone));

            facts.Add(new ZeroLoreFact(fact.FactId!, fact.Text!, true, playerMayHear));
            if (!playerMayHear)
            {
                forbiddenIds.Add(fact.FactId!);
            }
        }

        var canon = new ZeroCanonFacts(
            currentPhase,
            header.Identity!,
            header.Role!,
            header.Motivation!,
            facts.ToArray(),
            forbiddenIds.ToArray());

        return new ZeroCanonCompilation(canon, backendOnly.ToArray(), value.Revision);
    }

    private static List<string> Validate(ZeroLoreLedger? ledger)
    {
        var errors = new List<string>();
        if (ledger is null)
        {
            errors.Add("ledger is required");
            return errors;
        }

        if (!string.Equals(ledger.Schema, ZeroSchemas.Lore, StringComparison.Ordinal))
        {
            errors.Add($"schema must be '{ZeroSchemas.Lore}', not '{ledger.Schema ?? "<null>"}'");
        }

        if (ledger.Revision < 0)
        {
            errors.Add("revision must be a non-negative integer");
        }

        if (!string.Equals(ledger.Status, "active", StringComparison.Ordinal))
        {
            errors.Add("status must be 'active' before canon can be compiled");
        }

        if (ledger.Canon is null)
        {
            errors.Add("canon header is required");
        }
        else
        {
            ZeroCheck.NotBlank(errors, "canon.identity", ledger.Canon.Identity);
            ZeroCheck.NotBlank(errors, "canon.role", ledger.Canon.Role);
            ZeroCheck.NotBlank(errors, "canon.motivation", ledger.Canon.Motivation);
            ValidateSourceRefs(errors, "canon.source_refs", ledger.Canon.SourceRefs);
        }

        if (ledger.PhaseOrder is null || !ledger.PhaseOrder.SequenceEqual(Phases))
        {
            errors.Add(
                "phase_order must be exactly contact -> baseline -> coaching -> " +
                "pressure -> final_assessment");
        }

        if (ledger.Facts is null)
        {
            errors.Add("facts is required (use an empty array)");
            return errors;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < ledger.Facts.Count; index++)
        {
            var fact = ledger.Facts[index];
            if (fact is null)
            {
                errors.Add($"facts[{index}] must be an object");
                continue;
            }

            var label = $"facts[{index}]";
            ZeroCheck.StableId(errors, $"{label}.fact_id", fact.FactId);
            if (!string.IsNullOrWhiteSpace(fact.FactId) && !ids.Add(fact.FactId))
            {
                errors.Add($"{label}.fact_id duplicates '{fact.FactId}'");
            }

            ZeroCheck.NotBlank(errors, $"{label}.text", fact.Text);

            if (fact.Status is null || !FactStatuses.Contains(fact.Status))
            {
                errors.Add($"{label}.status must be 'draft', 'canon' or 'retired'");
            }

            var zeroPhase = fact.ZeroKnowsFrom;
            var playerPhase = fact.PlayerMayHearFrom;
            if (zeroPhase is { } zero && PhaseIndex(zero) < 0)
            {
                errors.Add($"{label}.zero_knows_from is not a known narrative phase");
            }

            if (playerPhase is { } player && PhaseIndex(player) < 0)
            {
                errors.Add($"{label}.player_may_hear_from is not a known narrative phase");
            }

            if (zeroPhase is null && playerPhase is not null)
            {
                errors.Add(
                    $"{label}.player_may_hear_from must be null when zero_knows_from is null");
            }
            else if (zeroPhase is { } zeroValue &&
                playerPhase is { } playerValue &&
                PhaseIndex(zeroValue) >= 0 &&
                PhaseIndex(playerValue) >= 0 &&
                PhaseIndex(playerValue) < PhaseIndex(zeroValue))
            {
                errors.Add($"{label}.player_may_hear_from cannot precede zero_knows_from");
            }

            if (fact.RevealMilestone is not null)
            {
                ZeroCheck.StableId(errors, $"{label}.reveal_milestone", fact.RevealMilestone);
                if (!string.Equals(fact.Status, "canon", StringComparison.Ordinal) ||
                    fact.PlayerMayHearFrom is null)
                {
                    errors.Add(
                        $"{label}.reveal_milestone requires an active canon fact with a " +
                        "player gate; draft, retired and never-audible facts cannot own one");
                }
            }

            ValidateSourceRefs(errors, $"{label}.source_refs", fact.SourceRefs);
        }

        return errors;
    }

    private static void ValidateSourceRefs(
        List<string> errors,
        string field,
        IReadOnlyList<string>? sourceRefs)
    {
        if (sourceRefs is null || sourceRefs.Count == 0)
        {
            errors.Add($"{field} must be a non-empty array");
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < sourceRefs.Count; index++)
        {
            var reference = sourceRefs[index];
            if (string.IsNullOrWhiteSpace(reference))
            {
                errors.Add($"{field}[{index}] must be a non-empty string");
            }
            else if (!seen.Add(reference))
            {
                errors.Add($"{field}[{index}] duplicates '{reference}'");
            }
        }
    }

    private static int PhaseIndex(NarrativePhase phase) => Array.IndexOf(Phases, phase);
}
