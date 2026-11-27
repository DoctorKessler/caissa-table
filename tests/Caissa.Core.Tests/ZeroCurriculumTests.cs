using System.Text.Json;
using Caissa.Core.Chess;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

/// <summary>
/// Phase 5.2 contracts: four declarative concepts, authoritative detectors, a
/// deterministic curriculum selector, pacing, and evidence projections. These
/// tests never use a model or the scene tree.
/// </summary>
public sealed class ZeroCurriculumTests
{
    private const string Profile = "curriculum-profile";
    private static readonly DateTimeOffset Now =
        new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly Func<DateTimeOffset> Clock = () => Now;

    [Fact]
    public void Catalog_has_exactly_four_valid_concepts()
    {
        Assert.Equal(4, ZeroConceptCatalog.All.Count);
        Assert.Equal(
            new[] { ZeroConceptCatalog.CastlingId, ZeroConceptCatalog.ForkId,
                ZeroConceptCatalog.HangingPieceId, ZeroConceptCatalog.EnPassantId }
                .OrderBy(id => id, StringComparer.Ordinal),
            ZeroConceptCatalog.All.Select(item => item.ConceptId)
                .OrderBy(id => id, StringComparer.Ordinal));
        Assert.Empty(ZeroConceptCatalog.Validate());
    }

    [Fact]
    public void Every_concept_has_the_ten_authored_beat_roles()
    {
        foreach (var concept in ZeroConceptCatalog.All)
        {
            var kinds = concept.Beats.Select(beat => beat.Kind).ToHashSet();
            foreach (var kind in new[]
            {
                ZeroConceptBeatKind.Introduction,
                ZeroConceptBeatKind.Quiz,
                ZeroConceptBeatKind.Correction,
                ZeroConceptBeatKind.Confirmation,
                ZeroConceptBeatKind.Clarification,
                ZeroConceptBeatKind.Application,
                ZeroConceptBeatKind.Resume,
            })
            {
                Assert.Contains(kind, kinds);
            }

            Assert.True(concept.Beats.Count(beat => beat.Kind == ZeroConceptBeatKind.Confirmation) >= 3);
            Assert.True(concept.Beats.Count(beat => beat.Kind == ZeroConceptBeatKind.Correction) >= 2);
            Assert.Contains(
                concept.Beats,
                beat => beat.BeatId == concept.AssistedConfirmationBeatId);
            Assert.Contains(concept.Beats, beat => beat.BeatId == concept.ResumeBeatId);
            Assert.NotEmpty(concept.ObservationTypes!);
        }
    }

    [Fact]
    public void Castling_fixtures_match_the_referee()
    {
        var concept = ZeroConceptCatalog.Castling;
        var kingside = concept.Exercises!.Single(item =>
            item.ExerciseId == "castling.exercise.kingside");
        var queenside = concept.Exercises!.Single(item =>
            item.ExerciseId == "castling.exercise.queenside");
        Assert.Equal(
            ZeroExerciseOutcome.Correct,
            Grade(concept, kingside, move: "e1g1"));
        Assert.Equal(
            ZeroExerciseOutcome.Correct,
            Grade(concept, queenside, move: "e1c1"));

        foreach (var id in new[]
        {
            "castling.exercise.blocked",
            "castling.exercise.in-check",
            "castling.exercise.through-check",
            "castling.exercise.into-check",
            "castling.exercise.no-rights",
        })
        {
            var exercise = concept.Exercises!.Single(item => item.ExerciseId == id);
            var session = new GameSession(exercise.Fen!);
            Assert.DoesNotContain("e1g1", session.LegalUciMoves);
            if (id is "castling.exercise.in-check" or "castling.exercise.no-rights")
            {
                Assert.DoesNotContain("e1c1", session.LegalUciMoves);
            }
        }
    }

    [Fact]
    public void Castling_detector_requires_the_authoritative_move_flag()
    {
        var session = new GameSession("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1");
        var move = session.ApplyUci("e1g1");
        Assert.True(move.IsCastle);
        Assert.NotNull(ZeroConceptObservationEngine.DetectCastling(
            "game-1", "session-1", move.Ply, move.Ply, session.Fen, move));

        var quiet = new GameSession();
        var pawn = quiet.ApplyUci("e2e4");
        Assert.False(pawn.IsCastle);
        Assert.Null(ZeroConceptObservationEngine.DetectCastling(
            "game-1", "session-1", pawn.Ply, pawn.Ply, quiet.Fen, pawn));

        var opponent = ZeroConceptObservationEngine.DetectCastling(
            "game-1", "session-1", move.Ply, move.Ply, session.Fen, move,
            playerMove: false);
        Assert.NotNull(opponent);
        Assert.False(opponent!.PlayerMove);
    }

    [Fact]
    public void Hanging_detector_requires_a_complete_favorable_exchange()
    {
        var concept = ZeroConceptCatalog.HangingPiece;
        var exercise = concept.Exercises!.Single(item =>
            item.ExerciseId == "hanging.exercise.capture");
        var before = exercise.Fen!;
        var session = new GameSession(before);
        var legal = session.LegalUciMoves.ToArray();
        var move = session.ApplyUci("d2d5");
        var observation = ZeroConceptObservationEngine.DetectHangingCapture(
            "game-1", "session-1", move.Ply, move.Ply, before, session.Fen, move, legal);

        Assert.NotNull(observation);
        Assert.Equal(ZeroConceptCatalog.HangingPieceId, observation!.ConceptId);
        Assert.True(observation.Tactical!.HasVerifiedMaterialGain);

        var illegal = new GameSession("4k2q/8/8/8/8/8/8/N3K3 w - - 0 1");
        var knightMove = illegal.ApplyUci("a1b3");
        Assert.Null(ZeroConceptObservationEngine.DetectHangingCapture(
            "game-1", "session-1", knightMove.Ply, knightMove.Ply,
            "4k2q/8/8/8/8/8/8/N3K3 w - - 0 1", illegal.Fen,
            knightMove, new[] { "a1b3" }));

        var defended = new GameSession("8/8/4k3/3q4/8/8/3Q4/4K3 w - - 0 1");
        var defendedLegal = defended.LegalUciMoves.ToArray();
        var defendedMove = defended.ApplyUci("d2d5");
        Assert.Null(ZeroConceptObservationEngine.DetectHangingCapture(
            "game-1", "session-1", defendedMove.Ply, defendedMove.Ply,
            "8/8/4k3/3q4/8/8/3Q4/4K3 w - - 0 1", defended.Fen,
            defendedMove, defendedLegal));
    }

    [Fact]
    public void Fork_detector_accepts_knight_and_queen_forks_and_rejects_neutralized_geometry()
    {
        var knight = new GameSession("8/3q1k2/8/8/2N5/8/8/4K3 w - - 0 1");
        var knightMove = knight.ApplyUci("c4e5");
        var knightFork = ZeroConceptObservationEngine.DetectFork(
            "game-1", "session-1", knightMove.Ply, knightMove.Ply,
            knight.Fen, knightMove, knight.LegalUciMoves);
        Assert.NotNull(knightFork);
        Assert.Equal(ZeroTacticalClaim.LegalThreat, knightFork!.Tactical!.Claim);
        Assert.Equal(0, knightFork.Tactical.ReplyCoverage!.RecaptureReplies);

        var queen = new GameSession("r3k3/8/8/8/3Q4/8/8/4K3 w - - 0 1");
        var queenMove = queen.ApplyUci("d4e4");
        Assert.NotNull(ZeroConceptObservationEngine.DetectFork(
            "game-1", "session-1", queenMove.Ply, queenMove.Ply,
            queen.Fen, queenMove, queen.LegalUciMoves));

        var neutralized = new GameSession("8/3q1k2/5p2/8/2N5/8/8/4K3 w - - 0 1");
        var neutralMove = neutralized.ApplyUci("c4e5");
        Assert.Null(ZeroConceptObservationEngine.DetectFork(
            "game-1", "session-1", neutralMove.Ply, neutralMove.Ply,
            neutralized.Fen, neutralMove, neutralized.LegalUciMoves));
    }

    [Fact]
    public void One_move_can_produce_two_verified_observations_and_one_lesson()
    {
        var before = "4k3/5r2/3q4/8/2N5/8/8/4K3 w - - 0 1";
        var session = new GameSession(before);
        var legal = session.LegalUciMoves.ToArray();
        var move = session.ApplyUci("c4d6");
        var hanging = ZeroConceptObservationEngine.DetectHangingCapture(
            "game-1", "session-1", move.Ply, move.Ply, before,
            session.Fen, move, legal);
        var fork = ZeroConceptObservationEngine.DetectFork(
            "game-1", "session-1", move.Ply, move.Ply,
            session.Fen, move, session.LegalUciMoves);
        Assert.NotNull(hanging);
        Assert.NotNull(fork);

        var decision = ZeroCurriculumSelector.Select(
            new[]
            {
                Opportunity(ZeroConceptCatalog.HangingPieceId,
                    ZeroOpportunityCategory.FirstExposure),
                Opportunity(ZeroConceptCatalog.ForkId,
                    ZeroOpportunityCategory.FirstExposure),
            },
            Context(),
            new ZeroEducationalPacing());
        Assert.NotNull(decision.Selected);
        Assert.Single(
            decision.Candidates,
            item => item.Status == ZeroOpportunityStatus.Selected);
    }

    [Fact]
    public void Highest_eligible_priority_wins_and_is_traced()
    {
        var castling = Opportunity(
            ZeroConceptCatalog.CastlingId, ZeroOpportunityCategory.ImmediateSpecialRule);
        var fork = Opportunity(
            ZeroConceptCatalog.ForkId, ZeroOpportunityCategory.FirstExposure);
        var pacing = new ZeroEducationalPacing(new ZeroCoachingSettings(), Clock);
        var decision = ZeroCurriculumSelector.Select(
            new[] { fork, castling },
            Context(),
            pacing);

        Assert.Equal(ZeroConceptCatalog.CastlingId, decision.Selected!.ConceptId);
        Assert.Contains("selected=rule.castling", decision.Trace);
        Assert.Contains("candidate=tactic.fork", decision.Trace);
        Assert.Contains("reason=lower-priority", decision.Trace);
    }

    [Fact]
    public void Ineligible_high_priority_cannot_override_a_hard_gate()
    {
        var explicitRequest = Opportunity(
            ZeroConceptCatalog.ForkId,
            ZeroOpportunityCategory.ExplicitRequest,
            sourceObservationId: "");
        var intro = Opportunity(
            ZeroConceptCatalog.CastlingId,
            ZeroOpportunityCategory.FirstExposure);
        var decision = ZeroCurriculumSelector.Select(
            new[] { explicitRequest, intro },
            Context(),
            new ZeroEducationalPacing());
        Assert.Equal(ZeroConceptCatalog.CastlingId, decision.Selected!.ConceptId);
        Assert.Contains(
            decision.Candidates,
            item => item.Opportunity.ConceptId == ZeroConceptCatalog.ForkId &&
                item.Status == ZeroOpportunityStatus.Rejected &&
                item.Reason == "evidence-missing");
    }

    [Fact]
    public void Stale_position_duplicate_and_consumed_opportunities_are_excluded()
    {
        var stale = Opportunity(
            ZeroConceptCatalog.HangingPieceId,
            ZeroOpportunityCategory.VerifiedMissedOpportunity,
            positionDependent: true,
            boardRevision: 2);
        var consumed = Opportunity(
            ZeroConceptCatalog.ForkId,
            ZeroOpportunityCategory.SuccessfulApplication);
        var context = Context(consumedIds: new HashSet<string>(StringComparer.Ordinal)
        {
            consumed.OpportunityId,
        });
        var decision = ZeroCurriculumSelector.Select(
            new[] { stale, consumed },
            context,
            new ZeroEducationalPacing());
        Assert.Null(decision.Selected);
        Assert.Contains(decision.Candidates,
            item => item.Status == ZeroOpportunityStatus.Expired);
        Assert.Contains(decision.Candidates,
            item => item.Status == ZeroOpportunityStatus.Duplicate);
    }

    [Fact]
    public void Pacing_budgets_use_delivery_not_proposal_and_explicit_requests_bypass()
    {
        var intro = Opportunity(
            ZeroConceptCatalog.CastlingId,
            ZeroOpportunityCategory.FirstExposure);
        var second = Opportunity(
            ZeroConceptCatalog.HangingPieceId,
            ZeroOpportunityCategory.FirstExposure);
        var pacing = new ZeroEducationalPacing(
            new ZeroCoachingSettings(IntroductionsPerGame: 1), Clock);
        pacing.RecordDelivered(intro, 4);
        var pacingResult = pacing.Evaluate(second, Context(playerMove: 8));
        Assert.False(pacingResult.Allowed);
        Assert.Equal("introduction-budget", pacingResult.Reason);

        var requested = second with
        {
            OpportunityId = "requested-fork",
            Category = ZeroOpportunityCategory.ExplicitRequest,
            ExplicitRequest = true,
        };
        var requestedResult = pacing.Evaluate(requested, Context(playerMove: 8));
        Assert.True(requestedResult.Allowed);
        Assert.Empty(new ZeroCoachingSettings(
            IntroductionsPerGame: 1).Validate());
    }

    [Fact]
    public void Cooldowns_and_modes_are_enforced()
    {
        var castling = Opportunity(
            ZeroConceptCatalog.CastlingId,
            ZeroOpportunityCategory.ImmediateSpecialRule);
        var pacing = new ZeroEducationalPacing(clock: Clock);
        pacing.RecordDelivered(castling, 4);
        Assert.False(pacing.Evaluate(castling, Context(playerMove: 5)).Allowed);
        Assert.False(pacing.Evaluate(castling, Context(playerMove: 8)).Allowed);

        var requestedOnly = new ZeroEducationalPacing(
            new ZeroCoachingSettings(ZeroCoachingMode.RequestedOnly));
        var suppressed = requestedOnly.Evaluate(
            Opportunity(ZeroConceptCatalog.ForkId, ZeroOpportunityCategory.FirstExposure),
            Context());
        Assert.False(suppressed.Allowed);
        Assert.Equal("requested-only-mode", suppressed.Reason);

        var reduced = new ZeroEducationalPacing(
            new ZeroCoachingSettings(ZeroCoachingMode.Reduced));
        Assert.False(reduced.Evaluate(
            Opportunity(ZeroConceptCatalog.ForkId, ZeroOpportunityCategory.FirstExposure),
            Context()).Allowed);
        Assert.True(reduced.Evaluate(
            Opportunity(ZeroConceptCatalog.ForkId, ZeroOpportunityCategory.Reinforcement),
            Context()).Allowed);
    }

    [Fact]
    public void Strict_assistance_and_prerequisites_are_hard_gates()
    {
        var request = Opportunity(
            ZeroConceptCatalog.ForkId,
            ZeroOpportunityCategory.ExplicitRequest,
            couldAssist: true,
            requiredAssistance: ZeroAssistanceLevel.TacticalExplanation);
        var decision = ZeroCurriculumSelector.Select(
            new[] { request },
            Context(strict: true, assistance: ZeroAssistanceLevel.None),
            new ZeroEducationalPacing());
        Assert.Null(decision.Selected);
        Assert.Contains(decision.Candidates,
            item => item.Reason == "strict-assessment-defers");

        var prerequisite = Opportunity(
            ZeroConceptCatalog.ForkId,
            ZeroOpportunityCategory.FirstExposure);
        var knowledge = new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal)
        {
            [ZeroConceptCatalog.HangingPieceId] = new(
                ZeroConceptCatalog.HangingPieceId, 1),
        };
        var blocked = ZeroConceptSelectorWithPrerequisite(prerequisite, knowledge);
        Assert.Null(blocked.Selected);
    }

    [Fact]
    public void Knowledge_projection_keeps_recognition_application_and_retention_distinct()
    {
        var record = new ZeroConceptRecord(ZeroConceptCatalog.ForkId, 1)
        {
            IntroducedAtUtc = Now.ToString("O"),
            LastQualifiedRecallAtUtc = Now.ToString("O"),
            RecallStatus = ZeroConceptRecallStatus.RecallDemonstrated,
        };
        var attempts = new[]
        {
            Attempt(ZeroConceptEvidenceKind.Recognition, ZeroConceptAttemptResult.Correct),
            Attempt(ZeroConceptEvidenceKind.Application, ZeroConceptAttemptResult.Correct),
            Attempt(ZeroConceptEvidenceKind.Application, ZeroConceptAttemptResult.Incorrect),
        };
        var knowledge = ZeroConceptKnowledge.From(record, attempts);
        Assert.True(knowledge.Recognition);
        Assert.True(knowledge.Application);
        Assert.True(knowledge.Retention);
        Assert.False(knowledge.DeclarativeUnderstanding);
        Assert.Equal(1, knowledge.ApplicationSuccesses);
        Assert.Equal(1, knowledge.ApplicationFailures);
    }

    [Fact]
    public void Existing_en_passant_records_survive_adding_three_concepts()
    {
        var path = Path.Combine(
            Path.GetTempPath(), "caissa-curriculum-tests", $"{Guid.NewGuid():N}.json");
        try
        {
            var ledger = new ZeroConceptLedger(path, Profile, Clock);
            ledger.EnsureConcept(ZeroConceptCatalog.EnPassant);
            ledger.RecordCompletedGame("game-1");
            ledger.RecordCompletedGame("game-2");
            ledger.RecordIntroduction(
                ZeroConceptCatalog.EnPassantId, "game-2", "event-en-passant", 2);
            foreach (var concept in ZeroConceptCatalog.All)
            {
                ledger.EnsureConcept(concept);
            }

            var reopened = new ZeroConceptLedger(path, Profile, Clock);
            Assert.Equal(4, reopened.Concepts.Count);
            var enPassant = reopened.Get(ZeroConceptCatalog.EnPassantId)!;
            Assert.NotNull(enPassant.IntroducedAtUtc);
            Assert.Equal("event-en-passant", enPassant.IntroducedEventId);
            Assert.Equal(4, enPassant.NextEligibleCompletedGames);
        }
        finally
        {
            var directory = Path.GetDirectoryName(path);
            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Every_exercise_is_legal_and_has_an_authoritative_answer()
    {
        foreach (var concept in ZeroConceptCatalog.All)
        {
            Assert.NotNull(concept.Exercises);
            foreach (var exercise in concept.Exercises!)
            {
                if (exercise.Kind == ZeroExerciseKind.LegalMove)
                {
                    Assert.False(string.IsNullOrWhiteSpace(exercise.Fen));
                    var session = new GameSession(exercise.Fen!);
                    Assert.False(string.IsNullOrWhiteSpace(exercise.ExpectedMoveUci));
                    Assert.Contains(exercise.ExpectedMoveUci!, session.LegalUciMoves);
                }
                else
                {
                    Assert.NotNull(exercise.Options);
                    Assert.Single(exercise.Options!, option => option.Correct);
                    Assert.Equal(
                        exercise.Options!.Count,
                        exercise.Options.Select(option => option.OptionId).Distinct().Count());
                }
            }
        }

        var poses = ZeroPoseRegistry.Load(EngineLocator.ZeroPoseConfig);
        var (emotions, intents) = PresentationCueTags();
        Assert.Empty(ZeroConceptCatalog.Validate(
            poses.Select(pose => pose.PoseId).ToArray(), emotions, intents));
        Assert.Contains(
            ZeroConceptCatalog.Validate(
                poses.Select(pose => pose.PoseId).ToArray(),
                emotions.Where(tag => tag != "warm").ToArray(),
                intents),
            error => error.Contains("unregistered emotion", StringComparison.Ordinal));

        static (HashSet<string> Emotions, HashSet<string> Intents) PresentationCueTags()
        {
            var path = Path.Combine(
                EngineLocator.RepositoryRoot,
                "game", "godot", "assets", "poses", "zero", "registry.json");
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var emotions = new HashSet<string>(StringComparer.Ordinal);
            var intents = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pose in document.RootElement.GetProperty("poses").EnumerateArray())
            {
                foreach (var tag in pose.GetProperty("emotion_tags").EnumerateArray())
                {
                    emotions.Add(tag.GetString()!);
                }

                foreach (var tag in pose.GetProperty("intent_tags").EnumerateArray())
                {
                    intents.Add(tag.GetString()!);
                }
            }

            return (emotions, intents);
        }
    }

    [Fact]
    public void Castling_rubric_accepts_natural_correct_answers_and_rejects_contradictions()
    {
        var correct = ZeroConceptGrader.Grade(
            ZeroConceptCatalog.Castling,
            "The king cannot start in check, cannot cross an attacked square, " +
                "and cannot finish in check.");
        Assert.Equal(ZeroConceptGradeResult.Correct, correct.Result);

        var wrong = ZeroConceptGrader.Grade(
            ZeroConceptCatalog.Castling,
            "I can pass through check as long as the destination is safe.");
        Assert.Equal(ZeroConceptGradeResult.Incorrect, wrong.Result);
        Assert.Contains("crossing_square_safe", wrong.Contradictions);
    }

    [Fact]
    public void Natural_application_evidence_never_awards_verbal_recall()
    {
        var path = Path.Combine(
            Path.GetTempPath(), "caissa-curriculum-tests", $"{Guid.NewGuid():N}.json");
        try
        {
            var ledger = new ZeroConceptLedger(path, Profile, Clock);
            ledger.EnsureConcept(ZeroConceptCatalog.Castling);
            ledger.RecordCompletedGame("game-1");
            ledger.RecordIntroduction(
                ZeroConceptCatalog.CastlingId, "game-1", "castling-intro", 1);
            var attempt = new ZeroConceptAttempt(
                "application-1",
                ZeroConceptCatalog.CastlingId,
                1,
                ZeroConceptCatalog.Castling.RubricVersion,
                "game-1",
                1,
                "observation-1",
                ZeroConceptAttemptResult.Correct,
                ZeroConceptEvidenceMode.ObservedGameplay,
                false,
                PlayerProfileId: Profile,
                SessionId: "game-1",
                LessonId: "gameplay-observation",
                InputOrigin: ZeroAnswerOrigin.ProductionPlayer,
                EvidenceKind: ZeroConceptEvidenceKind.Application,
                SubmittedAnswer: "e1g1",
                LessonTransition: "observed",
                ApplicationContext: ZeroApplicationContext.NaturalGameplay);
            ledger.RecordAttempt(ZeroConceptCatalog.Castling, attempt);

            var reopened = new ZeroConceptLedger(path, Profile, Clock);
            var record = reopened.Get(ZeroConceptCatalog.CastlingId)!;
            Assert.Equal(ZeroConceptRecallStatus.Introduced, record.RecallStatus);
            Assert.Null(record.LastQualifiedRecallAtUtc);
            var knowledge = ZeroConceptKnowledge.From(record, reopened.Attempts);
            Assert.True(knowledge.Application);
            Assert.False(knowledge.Retention);
            Assert.False(knowledge.DeclarativeUnderstanding);
        }
        finally
        {
            var directory = Path.GetDirectoryName(path);
            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Duplicate_opportunities_are_excluded_before_priority()
    {
        var first = Opportunity(
            ZeroConceptCatalog.CastlingId,
            ZeroOpportunityCategory.FirstExposure);
        var duplicate = first with { };
        var decision = ZeroCurriculumSelector.Select(
            new[] { first, duplicate },
            Context(),
            new ZeroEducationalPacing());
        Assert.NotNull(decision.Selected);
        Assert.Contains(decision.Candidates,
            item => item.Status == ZeroOpportunityStatus.Duplicate);
    }

    [Fact]
    public void Coaching_settings_round_trip_and_reject_invalid_values()
    {
        var path = Path.Combine(
            Path.GetTempPath(), "caissa-curriculum-tests", $"{Guid.NewGuid():N}.json");
        try
        {
            var store = new ZeroCoachingSettingsStore(path);
            store.Save(new ZeroCoachingSettings(ZeroCoachingMode.Reduced, 1, 1, 4, 60, 2, 5));
            var loaded = store.Load();
            Assert.Equal(ZeroCoachingMode.Reduced, loaded.Mode);
            Assert.Equal(2, loaded.MaxQueuedUnsolicited);
            Assert.Throws<ArgumentException>(() =>
                store.Save(new ZeroCoachingSettings(MaxQueuedUnsolicited: 0)));
        }
        finally
        {
            var directory = Path.GetDirectoryName(path);
            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static ZeroCurriculumDecision ZeroConceptSelectorWithPrerequisite(
        ZeroEducationalOpportunity opportunity,
        IReadOnlyDictionary<string, ZeroConceptRecord> knowledge)
    {
        var fork = ZeroConceptCatalog.Fork with
        {
            Prerequisites = new[] { ZeroConceptCatalog.HangingPieceId },
        };
        return ZeroCurriculumSelector.Select(
            new[] { opportunity },
            Context(knowledge: knowledge),
            new ZeroEducationalPacing(),
            conceptId => conceptId == fork.ConceptId ? fork : ZeroConceptCatalog.Get(conceptId));
    }

    private static ZeroEducationalOpportunity Opportunity(
        string conceptId,
        ZeroOpportunityCategory category,
        string sourceObservationId = "observation-1",
        bool positionDependent = false,
        int boardRevision = 4,
        bool couldAssist = false,
        ZeroAssistanceLevel requiredAssistance = ZeroAssistanceLevel.None) =>
        new(
            $"opportunity:{conceptId}:{category}:{boardRevision}",
            Profile,
            conceptId,
            sourceObservationId,
            "game-1",
            "session-1",
            4,
            boardRevision,
            ZeroConceptCatalog.Get(conceptId)?.FixtureFen,
            category,
            new[] { "evidence-1" },
            requiredAssistance,
            positionDependent,
            boardRevision + 1,
            Retrospective: !positionDependent,
            CouldAssistUnresolvedDecision: couldAssist,
            Severity: 1);

    private static ZeroCurriculumContext Context(
        bool strict = false,
        ZeroAssistanceLevel assistance = ZeroAssistanceLevel.None,
        int playerMove = 4,
        IReadOnlySet<string>? consumedIds = null,
        IReadOnlyDictionary<string, ZeroConceptRecord>? knowledge = null) =>
        new(
            Profile,
            "8/8/8/8/8/8/8/4K2k w - - 0 1",
            4,
            playerMove,
            Now,
            assistance,
            strict,
            ChannelAvailable: true,
            PromotionOpen: false,
            HigherPriorityInteractionActive: false,
            PlayerRecentlyDismissed: false,
            UnderTimePressure: false,
            SameConceptRecentlyExplained: false,
            QueuedUnsolicited: 0,
            new ZeroCoachingSettings(),
            knowledge ?? new Dictionary<string, ZeroConceptRecord>(StringComparer.Ordinal),
            consumedIds ?? new HashSet<string>(StringComparer.Ordinal));

    private static ZeroConceptAttempt Attempt(
        ZeroConceptEvidenceKind kind,
        ZeroConceptAttemptResult result) =>
        new(
            $"attempt-{Guid.NewGuid():N}",
            ZeroConceptCatalog.ForkId,
            1,
            "fork-rubric-v1",
            "game-1",
            1,
            "question-1",
            result,
            kind == ZeroConceptEvidenceKind.VerbalRecall
                ? ZeroConceptEvidenceMode.Deterministic
                : ZeroConceptEvidenceMode.StructuredExercise,
            false,
            PlayerProfileId: Profile,
            SessionId: "session-1",
            LessonId: "lesson-1",
            InputOrigin: ZeroAnswerOrigin.ProductionPlayer,
            EvidenceKind: kind,
            SubmittedAnswer: "answer",
            LessonTransition: "Complete");

    private static ZeroExerciseOutcome Grade(
        ZeroConceptDefinition concept,
        ZeroExerciseDefinition exercise,
        string move) =>
        ZeroExerciseGrader.Evaluate(
            exercise,
            new ZeroExerciseSubmission(
                exercise.ExerciseId,
                concept.ConceptId,
                concept.Revision,
                Profile,
                "session-1",
                "lesson-1",
                exercise.ExerciseId,
                $"attempt-{Guid.NewGuid():N}",
                ZeroAnswerOrigin.ProductionPlayer,
                MoveUci: move,
                SubmittedText: move),
            Profile).Outcome;
}
