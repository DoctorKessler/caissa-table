using System;
using System.IO;
using System.Linq;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame;

/// <summary>
/// Debug-build educational inspection surface. It drives the same concept
/// catalog, lesson controller, authored provider and ledger classes as live play;
/// it never owns a second lesson state. Every entry point is gated on a debug
/// build, and the disposable profile is a separate ledger file so debug actions
/// cannot write production mastery, provenance or game counters.
/// </summary>
public partial class GameRoot
{
    private const string EducationDebugProfileId = "debug-profile";

    private ZeroConceptLedger? _productionLedger;
    private ZeroAssistanceJournal? _productionAssistanceJournal;
    private ZeroConceptLedger? _debugLedger;
    private ZeroAssistanceJournal? _debugAssistanceJournal;
    private bool _educationDebugProfileActive;
    private bool _replayEnPassantOverride;
    private string? _educationStartFen;
    private ZeroConceptGrade? _lastEducationGrade;
    private Label? _educationDebugStatus;
    private Label? _educationDebugRubric;
    private ulong _educationDebugRefreshMs;

    /// <summary>Release builds have no educational debug surface at all.</summary>
    private static bool EducationDebugAvailable => OS.IsDebugBuild();

    private static bool EducationDebugProfileRequested =>
        System.Environment.GetEnvironmentVariable("CAISSA_ZERO_DEBUG_PROFILE") == "1";

    /// <summary>
    /// Disposable debug state root. A presentation window may opt into its own
    /// child directory so two windows never share writable ledgers. The override
    /// is a relative child of the debug root; absolute paths and parent traversal
    /// are rejected so debug runs cannot redirect writes outside disposable state.
    /// </summary>
    private string EducationDebugDirectory
    {
        get
        {
            var root = Path.Combine(EngineLocator.RepositoryRoot, "data", "zero", "debug");
            var configured = System.Environment.GetEnvironmentVariable(
                "CAISSA_ZERO_DEBUG_PROFILE_DIR")?.Trim();
            if (string.IsNullOrWhiteSpace(configured))
            {
                return root;
            }

            var segments = configured
                .Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (Path.IsPathRooted(configured) ||
                configured.Contains(':') ||
                segments.Length == 0 ||
                segments.Any(segment =>
                    segment is "." or ".." ||
                    segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            {
                GD.PushWarning(
                    $"CAISSA_ZERO_DEBUG_PROFILE_DIR ignored: '{configured}' must be a child directory");
                return root;
            }

            var path = Path.GetFullPath(Path.Combine(
                new[] { root }.Concat(segments).ToArray()));
            var rootPrefix = Path.GetFullPath(root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                GD.PushWarning(
                    $"CAISSA_ZERO_DEBUG_PROFILE_DIR ignored: '{configured}' escapes the disposable root");
                return root;
            }

            return path;
        }
    }

    /// <summary>
    /// Add the debug-only panel. It is collapsed to a single status block when the
    /// educational backend is unavailable, and it is never constructed in release.
    /// </summary>
    private void BuildEducationDebugPanel(Control parent)
    {
        if (!EducationDebugAvailable)
        {
            GD.Print("education-debug: panel unavailable in this build");
            return;
        }

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Box(new Color("#241f1a"), 8, 8));
        parent.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        panel.AddChild(box);
        box.AddChild(Text("EDUCATION DEBUG · disposable profile only", 10, Muted));

        _educationDebugStatus = Text("loading…", 10, Ink);
        _educationDebugStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_educationDebugStatus);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 4);
        box.AddChild(grid);
        AddEducationDebugButton(grid, "Load fixture", LoadEducationFixture);
        AddEducationDebugButton(grid, "Replay intro", ReplayEducationIntroduction);
        AddEducationDebugButton(grid, "Castling focus", () => SelectEducationConcept(ZeroConceptCatalog.CastlingId));
        AddEducationDebugButton(grid, "Hanging focus", () => SelectEducationConcept(ZeroConceptCatalog.HangingPieceId));
        AddEducationDebugButton(grid, "Fork focus", () => SelectEducationConcept(ZeroConceptCatalog.ForkId));
        AddEducationDebugButton(grid, "En passant focus", () => SelectEducationConcept(ZeroConceptCatalog.EnPassantId));
        AddEducationDebugButton(grid, "Show trace", ShowEducationTrace);
        AddEducationDebugButton(grid, "Make quiz due", MakeEducationQuizDue);
        AddEducationDebugButton(grid, "Offer quiz", OfferEducationQuiz);
        AddEducationDebugButton(grid, "Rubric + grade", ShowEducationRubric);
        AddEducationDebugButton(grid, "Offer exercise", OfferEducationExercise);
        AddEducationDebugButton(grid, "Skip exercise", SkipEducationExercise);
        AddEducationDebugButton(grid, "Suspend lesson", () => SuspendLiveLesson("debug"));
        AddEducationDebugButton(grid, "Resume lesson", ResumeEducationLesson);
        AddEducationDebugButton(grid, "Use test profile", () => UseEducationProfile(true));
        AddEducationDebugButton(grid, "Use production", () => UseEducationProfile(false));
        AddEducationDebugButton(grid, "Reset test profile", ResetEducationProfile);

        _educationDebugRubric = Text(string.Empty, 10, Muted);
        _educationDebugRubric.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_educationDebugRubric);

        // The panel starts on whatever profile the session uses. Mutating actions
        // require the disposable profile; production evidence is never touched.
        RefreshEducationDebug();
    }

    private void AddEducationDebugButton(GridContainer grid, string label, Action pressed)
    {
        var button = TextButton(label, new Color("#2f2822"), new Color(Ink));
        button.CustomMinimumSize = new Vector2(0, 24);
        button.AddThemeFontSizeOverride("font_size", 10);
        button.Pressed += pressed;
        grid.AddChild(button);
    }

    /// <summary>Start the table from the concept's validated board fixture.</summary>
    private void LoadEducationFixture()
    {
        if (!EducationDebugAvailable ||
            !RequireEducationTestProfile("loading a fixture"))
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(_educationFocusConceptId) ??
            ZeroConceptCatalog.EnPassant;
        var fixture = concept.FixtureFen;
        if (string.IsNullOrWhiteSpace(fixture))
        {
            EducationNotice($"Debug: {concept.Title} has no board fixture.");
            return;
        }

        _educationStartFen = fixture;
        StartNewGame();
        EducationNotice($"Debug: loaded the {concept.Title} fixture.");
    }

    /// <summary>Replay the authored introduction for this profile.</summary>
    private void ReplayEducationIntroduction()
    {
        if (!EducationDebugAvailable ||
            _conceptLedger is null ||
            !RequireEducationTestProfile("replaying the introduction"))
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(_educationFocusConceptId) ??
            ZeroConceptCatalog.EnPassant;
        _replayConceptId = concept.ConceptId;
        _pendingConceptIntroduction = concept.ConceptId;
        _ = TryPlayPendingConceptIntroductionAsync();
        RefreshEducationDebug();
    }

    /// <summary>Move the disposable profile's completed-game counter to the boundary.</summary>
    private void MakeEducationQuizDue()
    {
        if (!EducationDebugAvailable ||
            _conceptLedger is null ||
            !RequireEducationTestProfile("scheduling a quiz"))
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(_educationFocusConceptId) ??
            ZeroConceptCatalog.EnPassant;
        var record = _conceptLedger.Get(concept.ConceptId);
        if (record?.IntroducedAtUtc is null)
        {
            EducationNotice($"Debug: introduce {concept.Title} before scheduling its quiz.");
            return;
        }

        for (var step = 0; step < 50; step++)
        {
            record = _conceptLedger.Get(concept.ConceptId);
            if (record is null ||
                _conceptLedger.CompletedGames >= record.NextEligibleCompletedGames)
            {
                break;
            }

            _conceptLedger.RecordCompletedGame($"debug-completed-{Guid.NewGuid():N}");
        }

        record = _conceptLedger.Get(concept.ConceptId);
        EducationNotice(
            $"Debug: {concept.Title} completed_games={_conceptLedger.CompletedGames} " +
            $"next_eligible={record?.NextEligibleCompletedGames}.");
        RefreshEducationDebug();
    }

    private void SelectEducationConcept(string conceptId)
    {
        if (!EducationDebugAvailable || ZeroConceptCatalog.Get(conceptId) is not { } concept)
        {
            return;
        }

        _educationFocusConceptId = concept.ConceptId;
        EducationNotice($"Debug: focus is now {concept.Title}.");
        RefreshEducationDebug();
    }

    private void ShowEducationTrace()
    {
        if (!EducationDebugAvailable)
        {
            return;
        }

        EducationNotice(
            $"Debug trace: {(_lastCurriculumTrace?.Replace("\n", " | ") ?? "none")}");
    }

    /// <summary>Offer the next due quiz through the normal session-boundary path.</summary>
    private void OfferEducationQuiz()
    {
        if (!EducationDebugAvailable || !RequireEducationTestProfile("offering a quiz"))
        {
            return;
        }

        _ = MaybeStartDueConceptQuizAsync();
    }

    /// <summary>
    /// Refuse a mutating debug action unless the disposable ledger is active.
    /// </summary>
    private bool RequireEducationTestProfile(string action)
    {
        if (_educationDebugProfileActive)
        {
            return true;
        }

        EducationNotice($"Debug: switch to the test profile before {action}.");
        return false;
    }

    /// <summary>Show the authored criteria and the last deterministic grade.</summary>
    private void ShowEducationRubric()
    {
        if (!EducationDebugAvailable || _educationDebugRubric is null)
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(_educationFocusConceptId) ??
            ZeroConceptCatalog.EnPassant;
        var lines = concept.Criteria.Select(criterion =>
            $"{criterion.CriterionId}{(criterion.Required ? string.Empty : " (optional)")}: " +
            string.Join(", ", criterion.Aliases.Take(3)));
        var grade = _lastEducationGrade;
        _educationDebugRubric.Text = string.Join("\n", lines) + "\nlast grade: " +
            (grade is null
                ? "none"
                : $"{grade.Result} satisfied=[{string.Join(",", grade.SatisfiedCriteria)}] " +
                    $"missing=[{string.Join(",", grade.MissingCriteria)}] " +
                    $"contradictions=[{string.Join(",", grade.Contradictions)}]");
        RefreshEducationDebug();
    }

    /// <summary>Offer the authored structured exercise from the debug surface.</summary>
    private void OfferEducationExercise()
    {
        if (!EducationDebugAvailable ||
            _lessonState is null ||
            !RequireEducationTestProfile("offering an exercise"))
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(_lessonState.ConceptId);
        if (concept is null)
        {
            return;
        }

        _lessonState = _lessonState with
        {
            Node = ZeroLessonNode.Deferred,
            DeferredReason = "debug-exercise",
        };
        _ = MaybeOfferStructuredExerciseAsync(concept);
        RefreshEducationDebug();
    }

    /// <summary>Cancel the current structured exercise without recording a success.</summary>
    private void SkipEducationExercise()
    {
        if (!EducationDebugAvailable ||
            _lessonState is not { Node: ZeroLessonNode.ExerciseOffered or ZeroLessonNode.ExerciseAwaiting } ||
            !RequireEducationTestProfile("skipping an exercise"))
        {
            return;
        }

        _lessonState = ZeroLessonController.CancelExercise(_lessonState, "debug-skip");
        SaveLessonCheckpoint();
        EducationNotice("Debug: exercise cancelled without credit.");
        RefreshEducationDebug();
    }

    /// <summary>Resume a suspended lesson or reconstruct it from durable evidence.</summary>
    private void ResumeEducationLesson()
    {
        if (!EducationDebugAvailable || _conceptLedger is null)
        {
            return;
        }

        var concept = ZeroConceptCatalog.Get(
            _lessonState?.ConceptId ?? ZeroConceptCatalog.EnPassantId);
        if (concept is null)
        {
            return;
        }

        _lessonState = EnsureLessonState(concept);
        EducationNotice(
            _lessonState is null
                ? "Debug: no durable introduction evidence to resume from."
                : $"Debug: lesson node={_lessonState.Node}.");
        RefreshEducationDebug();
    }

    /// <summary>
    /// Switch between the production ledger and the disposable debug profile.
    /// Switching never deletes or rewrites production evidence.
    /// </summary>
    private void UseEducationProfile(bool debug)
    {
        if (!EducationDebugAvailable)
        {
            return;
        }

        if (debug)
        {
            if (_debugLedger is null)
            {
                Directory.CreateDirectory(EducationDebugDirectory);
                _debugLedger = new ZeroConceptLedger(
                    Path.Combine(EducationDebugDirectory, "concept-ledger.json"),
                    EducationDebugProfileId);
                _debugAssistanceJournal = new ZeroAssistanceJournal(
                    Path.Combine(EducationDebugDirectory, "assistance-journal.json"),
                    EducationDebugProfileId);
                foreach (var definition in ZeroConceptCatalog.All)
                {
                    _debugLedger.EnsureConcept(definition);
                }
            }

            if (!_educationDebugProfileActive)
            {
                _productionLedger = _conceptLedger;
                _productionAssistanceJournal = _assistanceJournal;
            }

            _conceptLedger = _debugLedger;
            _assistanceJournal = _debugAssistanceJournal;
            _educationDebugProfileActive = true;
            _receptivenessStore = EnsureDebugReceptivenessStore();
        }
        else
        {
            _conceptLedger = _productionLedger ?? _conceptLedger;
            _assistanceJournal = _productionAssistanceJournal ?? _assistanceJournal;
            _educationDebugProfileActive = false;
            _receptivenessStore = _productionReceptivenessStore;
            _educationStartFen = null;
        }

        _lessonState = null;
        _pendingConceptIntroduction = null;
        _lessonInstanceId = null;
        _lessonQuizBeatId = null;
        _lessonCheckpointStore = null;
        _pendingLessonCheckpoint = null;
        _checkpointRestoreAttempted = true;
        EducationNotice(debug
            ? "Debug: using the disposable educational profile."
            : "Debug: using the production educational profile.");
        RefreshEducationDebug();
    }

    /// <summary>Delete and recreate the disposable profile files.</summary>
    private void ResetEducationProfile()
    {
        if (!EducationDebugAvailable)
        {
            return;
        }

        _conceptLedger = _productionLedger ?? _conceptLedger;
        _assistanceJournal = _productionAssistanceJournal ?? _assistanceJournal;
        _educationDebugProfileActive = false;
        _debugLedger = null;
        _debugAssistanceJournal = null;
        _debugReceptivenessStore = null;
        _lastEducationGrade = null;
        _lessonState = null;
        _pendingConceptIntroduction = null;
        _lessonInstanceId = null;
        _lessonQuizBeatId = null;
        _lessonCheckpointStore = null;
        _pendingLessonCheckpoint = null;
        _checkpointRestoreAttempted = true;
        try
        {
            foreach (var name in new[]
            {
                "concept-ledger.json",
                "assistance-journal.json",
                "dismissal-events.json",
                "lesson-checkpoint.json",
            })
            {
                var path = Path.Combine(EducationDebugDirectory, name);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"education debug reset failed: {error.Message}");
        }

        UseEducationProfile(debug: true);
        if (_debugLedger is not null)
        {
            foreach (var definition in ZeroConceptCatalog.All)
            {
                _debugLedger.EnsureConcept(definition);
            }
        }

        if (_educationDebugRubric is not null)
        {
            _educationDebugRubric.Text = string.Empty;
        }

        EducationNotice("Debug: disposable profile reset.");
    }

    /// <summary>
    /// Read the startup profile override. Release builds ignore it because
    /// <see cref="EducationDebugAvailable"/> is false.
    /// </summary>
    private void ApplyEducationDebugStartupProfile()
    {
        if (!EducationDebugAvailable)
        {
            return;
        }

        var requestedMode = System.Environment.GetEnvironmentVariable("CAISSA_ZERO_COACHING");
        if (!string.IsNullOrWhiteSpace(requestedMode))
        {
            _coachingSettings = requestedMode.Trim().ToLowerInvariant() switch
            {
                "normal" => _coachingSettings with { Mode = ZeroCoachingMode.Normal },
                "reduced" => _coachingSettings with { Mode = ZeroCoachingMode.Reduced },
                "requested-only" or "requested_only" =>
                    _coachingSettings with { Mode = ZeroCoachingMode.RequestedOnly },
                _ => _coachingSettings,
            };
            _educationalPacing?.UpdateSettings(_coachingSettings);
            GD.Print($"curriculum: debug coaching_mode={_coachingSettings.Mode}");
        }

        if (int.TryParse(
                System.Environment.GetEnvironmentVariable("CAISSA_ZERO_INTRO_BUDGET"),
                out var introductionBudget))
        {
            _coachingSettings = _coachingSettings with
            {
                IntroductionsPerGame = Math.Max(0, introductionBudget),
            };
            _educationalPacing?.UpdateSettings(_coachingSettings);
            GD.Print($"curriculum: debug introductions_per_game={_coachingSettings.IntroductionsPerGame}");
        }

        if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_STRICT") == "1")
        {
            _strictAssessmentOrCompetitive = true;
            GD.Print("curriculum: debug strict_assessment=true");
        }

        var requestedConcept = System.Environment.GetEnvironmentVariable("CAISSA_ZERO_CONCEPT");
        if (!string.IsNullOrWhiteSpace(requestedConcept))
        {
            if (ZeroConceptCatalog.Get(requestedConcept) is { } focus)
            {
                _educationFocusConceptId = focus.ConceptId;
            }
            else
            {
                GD.PushWarning($"CAISSA_ZERO_CONCEPT ignored: unknown concept '{requestedConcept}'");
            }
        }

        if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_DEBUG_PROFILE") == "1")
        {
            UseEducationProfile(debug: true);
        }

        if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_SEED_PRACTICAL") == "1")
        {
            SeedPracticalAcceptanceEvidence();
        }

        if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_SEED_QUIZ") == "1")
        {
            SeedQuizAcceptanceEvidence();
        }

        // Automated acceptance: move the disposable profile's counter to the
        // review boundary. It is ignored unless the test profile is active.
        if (System.Environment.GetEnvironmentVariable("CAISSA_ZERO_DEBUG_ELIGIBLE") == "1")
        {
            MakeEducationQuizDue();
        }
    }

    /// <summary>Refresh throttle; called once per frame before other UI work.</summary>
    private void TickEducationDebug()
    {
        if (!EducationDebugAvailable || _educationDebugStatus is null)
        {
            return;
        }

        var now = Time.GetTicksMsec();
        if (now - _educationDebugRefreshMs < 500)
        {
            return;
        }

        _educationDebugRefreshMs = now;
        RefreshEducationDebug();
    }

    private void RefreshEducationDebug()
    {
        if (!EducationDebugAvailable || _educationDebugStatus is null)
        {
            return;
        }

        var state = _lessonState;
        var dismissal = _receptivenessStore?.Assess(
            _conceptLedger?.CompletedGames ?? 0);
        var introduced = string.Join(
            " ",
            ZeroConceptCatalog.All.Select(concept =>
                $"{concept.ConceptId}={(_conceptLedger?.Get(concept.ConceptId)?.IntroducedAtUtc is null ? "no" : "yes")}"));
        _educationDebugStatus.Text =
            $"profile={(_educationDebugProfileActive ? "test" : "production")} " +
            $"completed={_conceptLedger?.CompletedGames.ToString() ?? "n/a"}\n" +
            $"introduced: {introduced}\n" +
            $"lesson={state?.Node.ToString() ?? "none"} stage={_lessonStage ?? "-"} " +
            $"question={state?.PendingQuestionId ?? "-"} " +
            $"exercise={state?.ActiveExerciseId ?? "-"} focus={_educationFocusConceptId}\n" +
            $"checkpoint={(_pendingLessonCheckpoint is null ? "-" : _pendingLessonCheckpoint.Node.ToString())} " +
            $"pending_intro={_pendingConceptIntroduction ?? "-"} candidates={_pendingCurriculumOpportunities.Count} " +
            $"dialogue={_interactions?.HasActive.ToString() ?? "n/a"} " +
            $"queue={_interactions?.QueueDepth.ToString() ?? "n/a"} " +
            $"assistance={_activeAssistanceLevel}\n" +
            $"coaching={_coachingSettings.Mode} strict={_strictAssessmentOrCompetitive} " +
            $"intros={_educationalPacing?.IntroductionsThisGame.ToString() ?? "n/a"} " +
            $"retention={_educationalPacing?.RetentionThisGame.ToString() ?? "n/a"}\n" +
            $"dismissals={dismissal?.RecentDismissals.ToString() ?? "n/a"} " +
            $"suppressed={dismissal?.Suppressed.ToString() ?? "n/a"} " +
            $"recovery={dismissal?.AdaptedUntilGame?.ToString() ?? "-"}\n" +
            $"trace={(_lastCurriculumTrace?.Replace("\n", " | ") ?? "-")}";
    }

    private void EducationNotice(string message)
    {
        if (EducationDebugAvailable && _zeroLog is not null)
        {
            AppendZeroNotice(message);
        }
    }
}
