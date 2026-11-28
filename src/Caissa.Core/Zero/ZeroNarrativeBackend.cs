using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>
/// The persisted state of the 30-game training iteration. It holds progress,
/// game results, disclosure-task progress, interaction counters, provenance and
/// satisfied disclosure milestones; canon identity, phases and facts stay in the
/// ledger and are compiled by <see cref="ZeroCanonCompiler"/>.
/// </summary>
public sealed record ZeroTrainingState(
    [property: JsonPropertyName("schema")] string? Schema,
    [property: JsonPropertyName("games_completed")] int GamesCompleted,
    [property: JsonPropertyName("last_match_id")] string? LastMatchId,
    [property: JsonPropertyName("updated_at_utc")] string? UpdatedAtUtc,
    [property: JsonPropertyName("satisfied_milestones")]
    IReadOnlyList<string>? SatisfiedMilestones = null,
    [property: JsonPropertyName("task_index")] int TaskIndex = 0,
    [property: JsonPropertyName("task_reflections")] int TaskReflections = 0,
    [property: JsonPropertyName("task_insights")] int TaskInsights = 0,
    [property: JsonPropertyName("questions_asked")] int QuestionsAsked = 0,
    [property: JsonPropertyName("lore_requests")] int LoreRequests = 0,
    [property: JsonPropertyName("insight_requests")] int InsightRequests = 0,
    [property: JsonPropertyName("reflections")] int Reflections = 0,
    [property: JsonPropertyName("wins")] int Wins = 0,
    [property: JsonPropertyName("draws")] int Draws = 0,
    [property: JsonPropertyName("losses")] int Losses = 0,
    [property: JsonPropertyName("last_result")]
    ZeroPlayerResult LastResult = ZeroPlayerResult.Unknown,
    [property: JsonPropertyName("baseline_wins")] int BaselineWins = 0,
    [property: JsonPropertyName("baseline_draws")] int BaselineDraws = 0,
    [property: JsonPropertyName("baseline_losses")] int BaselineLosses = 0,
    [property: JsonPropertyName("pressure_wins")] int PressureWins = 0,
    [property: JsonPropertyName("pressure_draws")] int PressureDraws = 0,
    [property: JsonPropertyName("pressure_losses")] int PressureLosses = 0);

/// <summary>An immutable view of the training arc at one point in time.</summary>
public sealed record ZeroTrainingProgress(
    int GamesCompleted,
    int TotalGames,
    NarrativePhase Phase,
    int GamesRemaining,
    bool IsComplete,
    string Focus,
    int Wins = 0,
    int Draws = 0,
    int Losses = 0);

/// <summary>
/// The result of a backend operation. <see cref="Recorded"/> is true only when a
/// completed game advanced the count. <see cref="PhaseAdvanced"/> is true when
/// that game crossed into a new training phase. <see cref="MilestoneRecorded"/>
/// is true only when a disclosure milestone was newly satisfied.
/// <see cref="TaskAdvanced"/> is true when interaction or a game completed the
/// pending disclosure task.
/// </summary>
public sealed record ZeroNarrativeSnapshot(
    ZeroTrainingProgress Progress,
    ZeroCanonCompilation Compilation,
    bool Recorded,
    bool PhaseAdvanced = false,
    bool MilestoneRecorded = false,
    bool TaskAdvanced = false,
    ZeroDisclosureState? Disclosure = null,
    ZeroFinalAssessment? FinalAssessment = null);

/// <summary>
/// File-backed narrative backend for the 30-game training iteration. It owns the
/// games-completed counter, game result tallies, disclosure tasks, interaction
/// counters and satisfied disclosure milestones, derives the phase with
/// <see cref="ZeroTrainingIteration"/> and asks <see cref="ZeroCanonCompiler"/>
/// for the packet at that phase.
///
/// The ledger is the source of truth: this class never copies a fact, identity,
/// role, motivation or player-facing gate decision into its state file; it stores
/// only progress, provenance, counters, task position and satisfied milestone
/// ids. It loads the ledger once at construction, so edits require a restart.
/// </summary>
public sealed class ZeroNarrativeBackend
{
    private readonly string _statePath;
    private readonly ZeroLoreLedger _ledger;
    private readonly IReadOnlyDictionary<string, NarrativePhase> _ledgerMilestones;
    private readonly IReadOnlyDictionary<string, NarrativePhase> _factPhases;
    private readonly Func<DateTimeOffset> _clock;
    private ZeroTrainingState _state;
    private ZeroCanonCompilation _compilation;

    /// <summary>
    /// Load the ledger and any existing progress. A missing state file starts a
    /// fresh iteration at <see cref="NarrativePhase.Contact"/> with no tasks
    /// completed.
    /// </summary>
    /// <exception cref="ArgumentException">A path is blank.</exception>
    /// <exception cref="InvalidDataException">The ledger or state JSON is malformed.</exception>
    /// <param name="clock">UTC timestamp source; inject a fixed clock in tests.</param>
    /// <exception cref="ZeroContractException">
    /// The ledger violates its contract, the state is out of range, has malformed
    /// task or milestone data, or a milestone predates its player gate.
    /// </exception>
    public ZeroNarrativeBackend(
        string ledgerPath,
        string statePath,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ledgerPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(statePath);

        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _statePath = Path.GetFullPath(statePath);
        _ledger = ZeroCanonCompiler.LoadFile(Path.GetFullPath(ledgerPath));
        _ledgerMilestones = CollectMilestones(_ledger);
        _factPhases = CollectFactPhases(_ledger);
        _state = LoadState(_statePath, _ledgerMilestones);
        _compilation = Compile(_state.GamesCompleted);

        var audit = AuditMilestones();
        if (audit.Count > 0)
        {
            throw new ZeroContractException(nameof(ZeroTrainingState), audit);
        }
    }

    /// <summary>The current training progress, derived from games completed.</summary>
    public ZeroTrainingProgress Progress => Describe(_state);

    /// <summary>The canon packet for the current phase and satisfied milestones.</summary>
    public ZeroCanonCompilation Compilation => _compilation;

    /// <summary>
    /// The task-gated disclosure view. Only facts unlocked by completed tasks and
    /// currently audible under the ledger are exposed in
    /// <see cref="ZeroDisclosureState.AudibleFacts"/>.
    /// </summary>
    public ZeroDisclosureState Disclosure => BuildDisclosure();

    /// <summary>
    /// The typed end-of-iteration assessment once all thirty games are complete;
    /// optional disclosure task progress is reported without blocking it. It is derived from
    /// game-owned results and interaction counts, never from the model or a
    /// gameplay-memory entry.
    /// </summary>
    public ZeroFinalAssessment? FinalAssessment => ZeroFinalAssessment.TryBuild(
        Progress,
        Disclosure,
        new ZeroResultTally(
            _state.BaselineWins,
            _state.BaselineDraws,
            _state.BaselineLosses),
        new ZeroResultTally(
            _state.PressureWins,
            _state.PressureDraws,
            _state.PressureLosses));

    /// <summary>The next pending task, or null when all five are complete.</summary>
    public ZeroDisclosureTask? CurrentTask => ZeroDisclosureTrack.ForIndex(_state.TaskIndex);

    /// <summary>
    /// Ledger-declared disclosure milestones the player has satisfied, sorted by
    /// id. These are player-encounter state, not canon facts.
    /// </summary>
    public IReadOnlyList<string> SatisfiedMilestones =>
        _state.SatisfiedMilestones ?? Array.Empty<string>();

    /// <summary>
    /// Check the persisted milestone set against the ledger and current phase.
    /// The result lists every inconsistency and is empty for a valid save. The
    /// constructor rejects a non-empty result; expose this for diagnostics.
    /// </summary>
    public IReadOnlyList<string> AuditMilestones()
    {
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var milestone in _state.SatisfiedMilestones ?? Array.Empty<string>())
        {
            if (!seen.Add(milestone))
            {
                errors.Add($"satisfied milestone '{milestone}' appears more than once");
                continue;
            }

            if (!_ledgerMilestones.TryGetValue(milestone, out var gate))
            {
                errors.Add(
                    $"satisfied milestone '{milestone}' is not declared by an active canon " +
                    "fact with a player gate");
                continue;
            }

            if (ZeroTrainingIteration.PhaseIndex(Progress.Phase) <
                ZeroTrainingIteration.PhaseIndex(gate))
            {
                errors.Add(
                    $"satisfied milestone '{milestone}' belongs to player gate '{gate}' " +
                    $"but the save is at '{Progress.Phase}'");
            }
        }

        return errors;
    }

    /// <summary>The current progress, packet and disclosure view without changing state.</summary>
    public ZeroNarrativeSnapshot Snapshot() =>
        new(
            Progress,
            _compilation,
            false,
            Disclosure: Disclosure,
            FinalAssessment: FinalAssessment);

    /// <summary>
    /// Record one completed game and its referee result. The same match id is
    /// idempotent; once game 30 is recorded, later games do not advance the
    /// iteration. State is saved before the in-memory state changes, so a failed
    /// write does not lose the old count.
    /// </summary>
    /// <param name="result">
    /// The player's result from the referee. Use <see cref="ZeroPlayerResult.Unknown"/>
    /// only when the caller has no result; it does not increment W/D/L.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="matchId"/> is blank.</exception>
    /// <exception cref="IOException">The state file cannot be written.</exception>
    public ZeroNarrativeSnapshot RecordCompletedGame(
        string matchId,
        ZeroPlayerResult result = ZeroPlayerResult.Unknown)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(matchId);
        if (!Enum.IsDefined(typeof(ZeroPlayerResult), result))
        {
            throw new ArgumentOutOfRangeException(nameof(result), result, "Unknown game result.");
        }

        if (string.Equals(_state.LastMatchId, matchId, StringComparison.Ordinal) ||
            _state.GamesCompleted >= ZeroTrainingIteration.TotalGames)
        {
            return Snapshot();
        }

        var previousPhase = Progress.Phase;
        var gameNumber = _state.GamesCompleted + 1;
        var baseline = gameNumber <= ZeroTrainingIteration.BaselineGames;
        var pressurePhase = ZeroTrainingIteration.Describe(NarrativePhase.Pressure);
        var pressure = gameNumber >= pressurePhase.FirstGamesCompleted &&
            gameNumber <= pressurePhase.LastGamesCompleted;
        var next = _state with
        {
            Schema = ZeroSchemas.TrainingState,
            GamesCompleted = gameNumber,
            LastMatchId = matchId,
            UpdatedAtUtc = _clock().ToString("O"),
            Wins = _state.Wins + (result == ZeroPlayerResult.Win ? 1 : 0),
            Draws = _state.Draws + (result == ZeroPlayerResult.Draw ? 1 : 0),
            Losses = _state.Losses + (result == ZeroPlayerResult.Loss ? 1 : 0),
            LastResult = result,
            BaselineWins = _state.BaselineWins +
                (baseline && result == ZeroPlayerResult.Win ? 1 : 0),
            BaselineDraws = _state.BaselineDraws +
                (baseline && result == ZeroPlayerResult.Draw ? 1 : 0),
            BaselineLosses = _state.BaselineLosses +
                (baseline && result == ZeroPlayerResult.Loss ? 1 : 0),
            PressureWins = _state.PressureWins +
                (pressure && result == ZeroPlayerResult.Win ? 1 : 0),
            PressureDraws = _state.PressureDraws +
                (pressure && result == ZeroPlayerResult.Draw ? 1 : 0),
            PressureLosses = _state.PressureLosses +
                (pressure && result == ZeroPlayerResult.Loss ? 1 : 0),
        };
        next = AdvanceTasks(next, out var taskAdvanced);

        Save(next);
        _state = next;
        _compilation = Compile(_state.GamesCompleted);
        var progress = Progress;
        return new ZeroNarrativeSnapshot(
            progress,
            _compilation,
            true,
            progress.Phase != previousPhase,
            TaskAdvanced: taskAdvanced,
            Disclosure: Disclosure,
            FinalAssessment: FinalAssessment);
    }

    /// <summary>
    /// Track one player chat request and, when applicable, progress the pending
    /// disclosure task. A reflection counts only for a reflection task; an
    /// insight request counts only for an insight task. Global counters always
    /// increment so Zero can discuss the player's actual interaction history.
    /// </summary>
    /// <param name="intent">Deterministic tracking label from the question.</param>
    /// <param name="reflection">
    /// True when the game classified the message as a reflection using
    /// <see cref="ZeroChatIntentClassifier.LooksLikeReflection"/>.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="intent"/> is unknown.</exception>
    /// <exception cref="IOException">The state file cannot be written.</exception>
    public ZeroNarrativeSnapshot RecordChatRequest(
        ZeroChatIntent intent,
        bool reflection = false)
    {
        if (!Enum.IsDefined(typeof(ZeroChatIntent), intent))
        {
            throw new ArgumentOutOfRangeException(nameof(intent), intent, "Unknown chat intent.");
        }

        var task = CurrentTask;
        var taskAvailable = task is not null &&
            _state.GamesCompleted >= task.RequiredGamesCompleted;
        var next = _state with
        {
            Schema = ZeroSchemas.TrainingState,
            QuestionsAsked = _state.QuestionsAsked + 1,
            LoreRequests = _state.LoreRequests + (intent == ZeroChatIntent.Lore ? 1 : 0),
            InsightRequests = _state.InsightRequests + (intent == ZeroChatIntent.Insight ? 1 : 0),
            Reflections = _state.Reflections + (reflection ? 1 : 0),
            TaskReflections = _state.TaskReflections +
                (taskAvailable && reflection && task!.Kind == ZeroDisclosureTaskKind.Reflection ? 1 : 0),
            TaskInsights = _state.TaskInsights +
                (taskAvailable && intent == ZeroChatIntent.Insight &&
                    task!.Kind == ZeroDisclosureTaskKind.Insight ? 1 : 0),
            UpdatedAtUtc = _clock().ToString("O"),
        };
        next = AdvanceTasks(next, out var taskAdvanced);

        Save(next);
        _state = next;
        return new ZeroNarrativeSnapshot(
            Progress,
            _compilation,
            false,
            TaskAdvanced: taskAdvanced,
            Disclosure: Disclosure,
            FinalAssessment: FinalAssessment);
    }

    /// <summary>
    /// Mark one ledger-declared disclosure milestone as satisfied. The milestone
    /// must be named by an active canon fact with a player gate, and the save must
    /// already be in a phase at or after that player gate. Calling this again with
    /// the same id is idempotent.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The id is blank or malformed, not declared by the ledger, or its player gate
    /// has not been reached.
    /// </exception>
    /// <exception cref="IOException">The state file cannot be written.</exception>
    public ZeroNarrativeSnapshot RecordMilestone(string milestoneId)
    {
        var errors = new List<string>();
        ZeroCheck.StableId(errors, "milestone_id", milestoneId);
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join("; ", errors), nameof(milestoneId));
        }

        if (!_ledgerMilestones.TryGetValue(milestoneId, out var gate))
        {
            throw new ArgumentException(
                $"milestone '{milestoneId}' is not declared by an active canon fact " +
                "with a player gate in the ledger.",
                nameof(milestoneId));
        }

        if (ZeroTrainingIteration.PhaseIndex(Progress.Phase) <
            ZeroTrainingIteration.PhaseIndex(gate))
        {
            throw new ArgumentException(
                $"milestone '{milestoneId}' has player gate '{gate}' and cannot be " +
                $"satisfied at '{Progress.Phase}'.",
                nameof(milestoneId));
        }

        var satisfied = _state.SatisfiedMilestones ?? Array.Empty<string>();
        if (satisfied.Contains(milestoneId, StringComparer.Ordinal))
        {
            return Snapshot();
        }

        var milestones = new List<string>(satisfied) { milestoneId };
        milestones.Sort(StringComparer.Ordinal);
        var next = _state with
        {
            Schema = ZeroSchemas.TrainingState,
            SatisfiedMilestones = milestones,
            UpdatedAtUtc = _clock().ToString("O"),
        };

        Save(next);
        _state = next;
        _compilation = Compile(_state.GamesCompleted);
        return new ZeroNarrativeSnapshot(
            Progress,
            _compilation,
            false,
            MilestoneRecorded: true,
            Disclosure: Disclosure,
            FinalAssessment: FinalAssessment);
    }

    private ZeroCanonCompilation Compile(int gamesCompleted)
    {
        var phase = ZeroTrainingIteration.PhaseForGamesCompleted(gamesCompleted);
        var satisfied = new HashSet<string>(
            _state.SatisfiedMilestones ?? Array.Empty<string>(),
            StringComparer.Ordinal);
        return ZeroCanonCompiler.Compile(_ledger, phase, satisfied);
    }

    private ZeroDisclosureState BuildDisclosure()
    {
        var task = CurrentTask;
        var taskAvailable = task is not null &&
            _state.GamesCompleted >= task.RequiredGamesCompleted;
        var unlockedPhase = ZeroDisclosureTrack.UnlockedPhase(_state.TaskIndex);
        var audible = new List<ZeroLoreFact>();

        if (unlockedPhase is { } unlocked)
        {
            var unlockedIndex = ZeroTrainingIteration.PhaseIndex(unlocked);
            foreach (var fact in _compilation.Canon.Facts)
            {
                if (!fact.PlayerMayHear ||
                    !_factPhases.TryGetValue(fact.FactId, out var gate))
                {
                    continue;
                }

                if (ZeroTrainingIteration.PhaseIndex(gate) <= unlockedIndex)
                {
                    audible.Add(fact);
                }
            }
        }

        var taskProgress = task?.Kind switch
        {
            ZeroDisclosureTaskKind.Reflection => _state.TaskReflections,
            ZeroDisclosureTaskKind.Insight => _state.TaskInsights,
            _ => 0,
        };

        return new ZeroDisclosureState(
            task,
            taskAvailable,
            taskProgress,
            task is null ? 0 : 1,
            _state.TaskIndex,
            ZeroDisclosureTrack.TotalTasks,
            unlockedPhase,
            audible.ToArray(),
            _state.QuestionsAsked,
            _state.LoreRequests,
            _state.InsightRequests,
            _state.Reflections,
            _state.Wins,
            _state.Draws,
            _state.Losses,
            _state.LastResult);
    }

    private static ZeroTrainingProgress Describe(ZeroTrainingState state)
    {
        var phase = ZeroTrainingIteration.PhaseForGamesCompleted(state.GamesCompleted);
        var phaseInfo = ZeroTrainingIteration.Describe(phase);
        return new ZeroTrainingProgress(
            state.GamesCompleted,
            ZeroTrainingIteration.TotalGames,
            phase,
            ZeroTrainingIteration.TotalGames - state.GamesCompleted,
            state.GamesCompleted >= ZeroTrainingIteration.TotalGames,
            phaseInfo.Focus,
            state.Wins,
            state.Draws,
            state.Losses);
    }

    private static ZeroTrainingState AdvanceTasks(
        ZeroTrainingState state,
        out bool advanced)
    {
        advanced = false;
        while (true)
        {
            var task = ZeroDisclosureTrack.ForIndex(state.TaskIndex);
            if (task is null || state.GamesCompleted < task.RequiredGamesCompleted)
            {
                break;
            }

            var progress = task.Kind switch
            {
                ZeroDisclosureTaskKind.Reflection => state.TaskReflections,
                ZeroDisclosureTaskKind.Insight => state.TaskInsights,
                _ => 0,
            };
            if (progress < 1)
            {
                break;
            }

            state = state with
            {
                TaskIndex = state.TaskIndex + 1,
                TaskReflections = 0,
                TaskInsights = 0,
            };
            advanced = true;
        }

        return state;
    }

    private static ZeroTrainingState LoadState(
        string path,
        IReadOnlyDictionary<string, NarrativePhase> ledgerMilestones)
    {
        if (!File.Exists(path))
        {
            return new ZeroTrainingState(
                ZeroSchemas.TrainingState,
                0,
                null,
                null,
                Array.Empty<string>());
        }

        var state = ZeroJson.Deserialize<ZeroTrainingState>(File.ReadAllText(path));
        var errors = new List<string>();
        var isCurrent = string.Equals(
            state.Schema, ZeroSchemas.TrainingState, StringComparison.Ordinal);
        var isV2 = string.Equals(
            state.Schema, ZeroSchemas.TrainingStateV2, StringComparison.Ordinal);
        var isV1 = string.Equals(
            state.Schema, ZeroSchemas.TrainingStateV1, StringComparison.Ordinal);

        if (!isCurrent && !isV2 && !isV1)
        {
            errors.Add(
                $"schema must be '{ZeroSchemas.TrainingState}', legacy " +
                $"'{ZeroSchemas.TrainingStateV2}' or legacy " +
                $"'{ZeroSchemas.TrainingStateV1}', not '{state.Schema ?? "<null>"}'");
        }

        if (state.GamesCompleted is < 0 or > ZeroTrainingIteration.TotalGames)
        {
            errors.Add(
                $"games_completed must be between 0 and {ZeroTrainingIteration.TotalGames}, " +
                $"not {state.GamesCompleted}");
        }

        if (state.GamesCompleted == 0 && state.LastMatchId is not null)
        {
            errors.Add("last_match_id must be null when games_completed is 0");
        }

        if (state.GamesCompleted > 0 && string.IsNullOrWhiteSpace(state.LastMatchId))
        {
            errors.Add("last_match_id is required once a game has been recorded");
        }

        var milestones = state.SatisfiedMilestones ?? Array.Empty<string>();
        if (isV1 && milestones.Count > 0)
        {
            errors.Add(
                $"satisfied_milestones is not part of legacy schema " +
                $"'{ZeroSchemas.TrainingStateV1}'");
        }

        var seenMilestones = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < milestones.Count; index++)
        {
            var label = $"satisfied_milestones[{index}]";
            var milestone = milestones[index];
            if (string.IsNullOrWhiteSpace(milestone))
            {
                errors.Add($"{label} is required");
                continue;
            }

            ZeroCheck.StableId(errors, label, milestone);
            if (!seenMilestones.Add(milestone))
            {
                errors.Add($"{label} duplicates '{milestone}'");
                continue;
            }

            if (ledgerMilestones.TryGetValue(milestone, out var gate) &&
                state.GamesCompleted is >= 0 and <= ZeroTrainingIteration.TotalGames)
            {
                var phase = ZeroTrainingIteration.PhaseForGamesCompleted(state.GamesCompleted);
                if (ZeroTrainingIteration.PhaseIndex(phase) <
                    ZeroTrainingIteration.PhaseIndex(gate))
                {
                    errors.Add(
                        $"{label} '{milestone}' belongs to player gate '{gate}' " +
                        $"but games_completed {state.GamesCompleted} is phase '{phase}'");
                }
            }
        }

        if (state.TaskIndex is < 0 || state.TaskIndex > ZeroDisclosureTrack.TotalTasks)
        {
            errors.Add(
                $"task_index must be between 0 and {ZeroDisclosureTrack.TotalTasks}, " +
                $"not {state.TaskIndex}");
        }
        else if (state.GamesCompleted is >= 0 and <= ZeroTrainingIteration.TotalGames &&
            state.TaskIndex > ZeroDisclosureTrack.EligibleTaskCount(state.GamesCompleted))
        {
            errors.Add(
                $"task_index {state.TaskIndex} is ahead of the {state.GamesCompleted} " +
                "recorded games");
        }

        if (state.TaskReflections < 0)
        {
            errors.Add("task_reflections must be >= 0");
        }

        if (state.TaskInsights < 0)
        {
            errors.Add("task_insights must be >= 0");
        }

        if (state.QuestionsAsked < 0)
        {
            errors.Add("questions_asked must be >= 0");
        }

        if (state.LoreRequests < 0)
        {
            errors.Add("lore_requests must be >= 0");
        }

        if (state.InsightRequests < 0)
        {
            errors.Add("insight_requests must be >= 0");
        }

        if (state.Reflections < 0)
        {
            errors.Add("reflections must be >= 0");
        }

        if (state.Wins < 0)
        {
            errors.Add("wins must be >= 0");
        }

        if (state.Draws < 0)
        {
            errors.Add("draws must be >= 0");
        }

        if (state.Losses < 0)
        {
            errors.Add("losses must be >= 0");
        }

        if ((long)state.Wins + state.Draws + state.Losses > state.GamesCompleted)
        {
            errors.Add("wins + draws + losses cannot exceed games_completed");
        }

        if (state.BaselineWins < 0 ||
            state.BaselineDraws < 0 ||
            state.BaselineLosses < 0)
        {
            errors.Add("baseline result counts must be >= 0");
        }

        if (state.PressureWins < 0 ||
            state.PressureDraws < 0 ||
            state.PressureLosses < 0)
        {
            errors.Add("pressure result counts must be >= 0");
        }

        var baselineResults =
            (long)state.BaselineWins + state.BaselineDraws + state.BaselineLosses;
        var pressureResults =
            (long)state.PressureWins + state.PressureDraws + state.PressureLosses;
        if (baselineResults > ZeroTrainingIteration.BaselineGames)
        {
            errors.Add(
                $"baseline results cannot exceed {ZeroTrainingIteration.BaselineGames} games");
        }

        if (pressureResults > ZeroTrainingIteration.PressureGames)
        {
            errors.Add(
                $"pressure results cannot exceed {ZeroTrainingIteration.PressureGames} games");
        }

        if (baselineResults + pressureResults > state.GamesCompleted)
        {
            errors.Add("block result counts cannot exceed games_completed");
        }

        if (!Enum.IsDefined(typeof(ZeroPlayerResult), state.LastResult))
        {
            errors.Add($"last_result is not a known result: '{state.LastResult}'");
        }

        var hasProgress = state.GamesCompleted > 0 ||
            milestones.Count > 0 ||
            state.TaskIndex > 0 ||
            state.TaskReflections > 0 ||
            state.TaskInsights > 0 ||
            state.QuestionsAsked > 0 ||
            state.LoreRequests > 0 ||
            state.InsightRequests > 0 ||
            state.Reflections > 0 ||
            state.Wins > 0 ||
            state.Draws > 0 ||
            state.Losses > 0 ||
            state.BaselineWins > 0 ||
            state.BaselineDraws > 0 ||
            state.BaselineLosses > 0 ||
            state.PressureWins > 0 ||
            state.PressureDraws > 0 ||
            state.PressureLosses > 0;
        if (hasProgress && string.IsNullOrWhiteSpace(state.UpdatedAtUtc))
        {
            errors.Add("updated_at_utc is required once progress has been recorded");
        }

        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(ZeroTrainingState), errors);
        }

        // A ledger edit can retire a milestone. Keep the save loadable and treat
        // the ledger as authoritative by dropping ids it no longer declares; a
        // future fact can require a fresh encounter. RecordMilestone itself still
        // rejects unknown ids so new state cannot invent a gate.
        return state with
        {
            SatisfiedMilestones = milestones
                .Where(ledgerMilestones.ContainsKey)
                .OrderBy(milestone => milestone, StringComparer.Ordinal)
                .ToArray(),
        };
    }

    private static IReadOnlyDictionary<string, NarrativePhase> CollectMilestones(
        ZeroLoreLedger ledger)
    {
        var milestones = new Dictionary<string, NarrativePhase>(StringComparer.Ordinal);
        foreach (var fact in ledger.Facts ?? Array.Empty<ZeroLoreLedgerFact>())
        {
            if (fact is null ||
                !string.Equals(fact.Status, "canon", StringComparison.Ordinal) ||
                fact.PlayerMayHearFrom is not { } playerPhase ||
                fact.RevealMilestone is null)
            {
                continue;
            }

            if (!milestones.TryGetValue(fact.RevealMilestone, out var existing) ||
                ZeroTrainingIteration.PhaseIndex(playerPhase) <
                    ZeroTrainingIteration.PhaseIndex(existing))
            {
                milestones[fact.RevealMilestone] = playerPhase;
            }
        }

        return milestones;
    }

    private static IReadOnlyDictionary<string, NarrativePhase> CollectFactPhases(
        ZeroLoreLedger ledger)
    {
        var phases = new Dictionary<string, NarrativePhase>(StringComparer.Ordinal);
        foreach (var fact in ledger.Facts ?? Array.Empty<ZeroLoreLedgerFact>())
        {
            if (fact is null ||
                !string.Equals(fact.Status, "canon", StringComparison.Ordinal) ||
                fact.FactId is null ||
                fact.PlayerMayHearFrom is not { } playerPhase)
            {
                continue;
            }

            phases[fact.FactId] = playerPhase;
        }

        return phases;
    }

    private void Save(ZeroTrainingState state)
    {
        var directory = Path.GetDirectoryName(_statePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = _statePath + ".tmp";
        File.WriteAllText(temporary, ZeroJson.Serialize(state));
        File.Move(temporary, _statePath, overwrite: true);
    }
}
