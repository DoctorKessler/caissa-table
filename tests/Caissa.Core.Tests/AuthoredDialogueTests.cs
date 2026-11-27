using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Dialogue;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class AuthoredDialogueTests
{
    [Fact]
    public async Task Runner_plays_beats_in_order_and_owns_the_pauses()
    {
        var played = new List<string>();
        var pauses = new List<int>();
        var session = new AuthoredSequenceSession(
            Sequence(),
            (beat, _) =>
            {
                played.Add(beat.BeatId);
                return Task.FromResult(AuthoredBeatOutcome.Completed);
            },
            (milliseconds, _) =>
            {
                pauses.Add(milliseconds);
                return Task.CompletedTask;
            });

        var outcome = await session.RunAsync();

        Assert.Equal(AuthoredSequenceOutcome.Completed, outcome);
        Assert.Equal(new[] { "b1", "b2", "b3" }, played);
        Assert.Equal(new[] { 250 }, pauses);
        Assert.Equal(3, session.CompletedBeats);
        Assert.False(session.IsResumable);
    }

    [Fact]
    public async Task Skip_before_start_plays_nothing()
    {
        var played = 0;
        var session = new AuthoredSequenceSession(
            Sequence(),
            (_, _) =>
            {
                played++;
                return Task.FromResult(AuthoredBeatOutcome.Completed);
            },
            (_, _) => Task.CompletedTask);
        session.Skip();

        var outcome = await session.RunAsync();

        Assert.Equal(AuthoredSequenceOutcome.Skipped, outcome);
        Assert.Equal(0, played);
    }

    [Fact]
    public async Task Skip_during_a_beat_stops_the_remainder()
    {
        var played = new List<string>();
        AuthoredSequenceSession? session = null;
        session = new AuthoredSequenceSession(
            Sequence(),
            (beat, _) =>
            {
                played.Add(beat.BeatId);
                session!.Skip();
                return Task.FromResult(AuthoredBeatOutcome.Completed);
            },
            (_, _) => Task.CompletedTask);

        var outcome = await session.RunAsync();

        Assert.Equal(AuthoredSequenceOutcome.Skipped, outcome);
        Assert.Equal(new[] { "b1" }, played);
        Assert.False(session.IsResumable);
    }

    [Fact]
    public async Task Interrupted_run_resumes_at_the_cut_off_beat()
    {
        var attempts = new List<string>();
        var firstAttempt = true;
        var session = new AuthoredSequenceSession(
            Sequence(),
            (beat, _) =>
            {
                attempts.Add(beat.BeatId);
                if (beat.BeatId == "b2" && firstAttempt)
                {
                    firstAttempt = false;
                    return Task.FromResult(AuthoredBeatOutcome.Cancelled);
                }

                return Task.FromResult(AuthoredBeatOutcome.Completed);
            },
            (_, _) => Task.CompletedTask);

        var interrupted = await session.RunAsync();
        Assert.Equal(AuthoredSequenceOutcome.Interrupted, interrupted);
        Assert.True(session.IsResumable);
        Assert.Equal(new[] { "b1", "b2" }, attempts);

        var resumed = await session.RunAsync();
        Assert.Equal(AuthoredSequenceOutcome.Completed, resumed);
        Assert.Equal(new[] { "b1", "b2", "b2", "b3" }, attempts);
        Assert.False(session.IsResumable);
    }

    [Fact]
    public async Task Pause_failure_is_terminal_and_not_resumable()
    {
        var session = new AuthoredSequenceSession(
            Sequence(),
            (_, _) => Task.FromResult(AuthoredBeatOutcome.Completed),
            (_, _) => throw new InvalidOperationException("timer failed"));

        var outcome = await session.RunAsync();

        Assert.Equal(AuthoredSequenceOutcome.Failed, outcome);
        Assert.False(session.IsResumable);
    }

    [Fact]
    public async Task Cancelled_session_is_not_resumable()
    {
        var session = new AuthoredSequenceSession(
            Sequence(),
            (_, _) => Task.FromResult(AuthoredBeatOutcome.Completed),
            (_, _) => Task.CompletedTask);
        session.Cancel();

        var outcome = await session.RunAsync();

        Assert.Equal(AuthoredSequenceOutcome.Cancelled, outcome);
        Assert.False(session.IsResumable);
    }

    [Fact]
    public void Authored_length_override_does_not_loosen_model_replies()
    {
        var longLine = new string('a', 300);

        Assert.Null(DialogueClient.Sanitise(longLine));
        Assert.Equal(longLine, DialogueClient.Sanitise(longLine, 600));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => DialogueClient.Sanitise("ok", 0));
    }

    [Fact]
    public void Sequence_validation_rejects_duplicate_ids_and_unknown_poses()
    {
        var sequence = Sequence();
        sequence.Beats[1] = Clone(sequence.Beats[1], poseId: "invented_pose");
        sequence.Beats[2] = Clone(sequence.Beats[2], clipId: sequence.Beats[0].ClipId);

        var errors = sequence.Validate(
            new HashSet<string>(new[] { "neutral_1", "talking_1" }, StringComparer.Ordinal));

        Assert.Contains(errors, error => error.Contains("invented_pose", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("clip_id", StringComparison.Ordinal));
    }

    [Fact]
    public void Reaction_requires_its_verified_fact()
    {
        var registry = Registry();
        registry.BeginSession("s", 4);
        var facts = new HashSet<string>(StringComparer.Ordinal);

        Assert.Null(registry.Select(
            "move_quality.good",
            facts,
            Array.Empty<string>(),
            "s",
            4,
            1_000));

        facts.Add("move_quality.good");
        var selected = registry.Select(
            "move_quality.good",
            facts,
            Array.Empty<string>(),
            "s",
            4,
            1_000);
        Assert.NotNull(selected);
        Assert.Equal("good", selected!.ReactionId);
    }

    [Fact]
    public void Reaction_prohibition_and_stale_revision_suppress_selection()
    {
        var registry = Registry();
        registry.BeginSession("s", 4);
        var facts = new[] { "move_quality.good" };

        Assert.Null(registry.Select(
            "move_quality.good",
            facts,
            new[] { "game.over" },
            "s",
            4,
            1_000));
        Assert.Null(registry.Select(
            "move_quality.good",
            facts,
            Array.Empty<string>(),
            "s",
            3,
            1_000));
        Assert.NotNull(registry.Select(
            "move_quality.good",
            facts,
            Array.Empty<string>(),
            "s",
            4,
            1_000));
    }

    [Fact]
    public void Reaction_selection_is_priority_then_weight_then_id()
    {
        var registry = new AuthoredReactionRegistry(new[]
        {
            Reaction("z-low", "event", priority: 1, weight: 5),
            Reaction("a-high", "event", priority: 9, weight: 1),
            Reaction("b-tie", "event", priority: 9, weight: 2),
            Reaction("a-tie", "event", priority: 9, weight: 2),
        });
        registry.BeginSession("s", 1);

        var selected = registry.Select(
            "event", new[] { "event" }, Array.Empty<string>(), "s", 1, 100);

        Assert.NotNull(selected);
        Assert.Equal("a-tie", selected!.ReactionId);
    }

    [Fact]
    public void Reaction_cooldown_and_once_per_session_are_enforced()
    {
        var registry = new AuthoredReactionRegistry(new[]
        {
            Reaction("cooldown", "cooldown.event", cooldownMs: 500),
            Reaction("once", "once.event", repeatPolicy: "once_per_session"),
        });
        registry.BeginSession("s", 1);
        var cooldown = registry.Select(
            "cooldown.event", new[] { "cooldown.event" }, Array.Empty<string>(), "s", 1, 100)!;
        var once = registry.Select(
            "once.event", new[] { "once.event" }, Array.Empty<string>(), "s", 1, 100)!;
        Assert.Equal("cooldown", cooldown.ReactionId);
        Assert.Equal("once", once.ReactionId);

        registry.RecordDelivered(cooldown, 100);
        registry.RecordDelivered(once, 100);

        Assert.Null(registry.Select(
            "cooldown.event", new[] { "cooldown.event" }, Array.Empty<string>(), "s", 1, 300));
        Assert.Null(registry.Select(
            "once.event", new[] { "once.event" }, Array.Empty<string>(), "s", 1, 900));

        var allowed = registry.Select(
            "cooldown.event", new[] { "cooldown.event" }, Array.Empty<string>(), "s", 1, 601);
        Assert.NotNull(allowed);
        Assert.Equal("cooldown", allowed!.ReactionId);
    }

    [Fact]
    public void Registry_rejects_an_unknown_pose()
    {
        var reaction = Reaction("bad", "event", poseId: "invented_pose");

        var errors = AuthoredReactionRegistry.Validate(
            new[] { reaction },
            new HashSet<string>(new[] { "neutral_1" }, StringComparer.Ordinal));

        Assert.Contains(errors, error => error.Contains("invented_pose", StringComparison.Ordinal));
    }

    [Fact]
    public void Evidence_validation_separates_current_and_historical_facts()
    {
        var current = new ZeroEvidenceFact(
            "position_ply",
            ZeroEvidenceScope.CurrentPosition,
            "The position is at ply 4.",
            "GameSession.Ply");
        var errors = ZeroEvidence.Validate(new[] { current });
        Assert.Contains(errors, error => error.Contains("session id", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("board revision", StringComparison.Ordinal));

        var historical = new ZeroEvidenceFact(
            "history_performance",
            ZeroEvidenceScope.TrainingHistory,
            "In earlier games you lost twice.",
            "training ledger",
            "old-session",
            9);
        var historicalErrors = ZeroEvidence.Validate(new[] { historical });
        Assert.Contains(
            historicalErrors,
            error => error.Contains("must not carry a session id", StringComparison.Ordinal));

        var valid = ZeroEvidence.Validate(new[]
        {
            current with { SessionId = "game-1", BoardRevision = 4 },
            historical with { SessionId = null, BoardRevision = null },
        });
        Assert.Empty(valid);
    }

    [Fact]
    public void Outdated_position_fact_is_rejected_for_the_current_board()
    {
        var stale = new ZeroEvidenceFact(
            "position_ply",
            ZeroEvidenceScope.CurrentPosition,
            "The position is at ply 6.",
            "GameSession.Ply",
            "game-test",
            6);

        var errors = ZeroEvidence.ValidateForCurrent(new[] { stale }, "game-test", 7);

        Assert.Contains(
            errors,
            error => error.Contains("board revision 6, not 7", StringComparison.Ordinal));
    }

    [Fact]
    public void Previous_result_and_losing_streak_stay_historical()
    {
        var history = ZeroEvidence.PerformanceHistory(5, 30, 0, 0, 5);
        Assert.NotNull(history);
        Assert.Equal(ZeroEvidenceScope.TrainingHistory, history!.Scope);
        Assert.Null(history.BoardRevision);
        Assert.Contains("In earlier completed games", history.Statement);
        Assert.Contains("0 wins", history.Statement);
        Assert.Contains("5 losses", history.Statement);

        var errors = ZeroEvidence.ValidateForCurrent(
            new[] { history },
            "game-test",
            7);
        Assert.Empty(errors);

        var prompt = ZeroChatClient.RequestJson(Request(Array.Empty<ZeroLoreFact>()) with
        {
            Evidence = new[] { history },
            Training = new ZeroTrainingProgress(
                5,
                30,
                NarrativePhase.Baseline,
                25,
                false,
                "Five calibration games; establish the starting grade.",
                0,
                0,
                5),
        });
        Assert.Contains("\"scope\":\"training_history\"", prompt);
        Assert.DoesNotContain("\"scope\":\"current_match\"", prompt);
    }

    [Fact]
    public void Insufficient_assessment_evidence_does_not_create_a_history_fact()
    {
        Assert.Null(ZeroEvidence.PerformanceHistory(0, 30, 0, 0, 0));
    }

    [Fact]
    public void Prompt_serializes_scopes_and_keeps_locked_lore_out()
    {
        var visible = new ZeroLoreFact("visible-fact", "The visible fact.", true, true);
        var locked = new ZeroLoreFact("locked-fact", "The locked fact.", true, false);
        var request = Request(new[] { visible, locked });
        var observation = ZeroChatTests.Observation(request.Canon);
        request = request with
        {
            Observation = observation,
            Evidence = new[]
            {
                new ZeroEvidenceFact(
                    "position_ply",
                    ZeroEvidenceScope.CurrentPosition,
                    "The current position is at ply 2.",
                    "GameSession.Ply",
                    "game-test",
                    2),
                new ZeroEvidenceFact(
                    "history_performance",
                    ZeroEvidenceScope.TrainingHistory,
                    "In earlier completed games you recorded 1 win and 2 losses.",
                    "training ledger:completed games"),
                new ZeroEvidenceFact(
                    "narrative_visible_fact",
                    ZeroEvidenceScope.NarrativeKnowledge,
                    "The visible fact.",
                    "lore ledger:audible_facts"),
            },
        };

        var prompt = ZeroChatClient.RequestJson(request);

        Assert.Contains("\"scope\":\"current_position\"", prompt);
        Assert.Contains("\"scope\":\"training_history\"", prompt);
        Assert.Contains("\"scope\":\"narrative_knowledge\"", prompt);
        Assert.Contains("\"available_ids\"", prompt);
        Assert.Contains("\"ui-none\"", prompt);
        Assert.Contains("\"position_ply\"", prompt);
        Assert.Contains("\"session_id\":\"game-test\"", prompt);
        Assert.Contains("\"board_revision\":2", prompt);
        Assert.Contains("Never present it as the current game", prompt);
        Assert.Contains("The visible fact.", prompt);
        Assert.DoesNotContain("The locked fact.", prompt);
        Assert.DoesNotContain("locked-fact", prompt);
    }

    [Fact]
    public void Prompt_marks_evidence_validation_failures_as_invalid()
    {
        var request = Request(Array.Empty<ZeroLoreFact>()) with
        {
            Evidence = new[]
            {
                new ZeroEvidenceFact(
                    "position_ply",
                    ZeroEvidenceScope.CurrentPosition,
                    "The position is at ply 7.",
                    "GameSession.Ply"),
            },
        };

        Assert.Contains(
            ZeroEvidence.Validate(request.Evidence),
            error => error.Contains("session id", StringComparison.Ordinal));
    }

    private static AuthoredSequence Sequence() => new()
    {
        SequenceId = "test-sequence",
        Character = "zero",
        ClipDirectory = "res://assets/voice/test",
        Beats = new List<AuthoredBeat>
        {
            new()
            {
                BeatId = "b1",
                ClipId = "clip-1",
                Text = "First.",
                Emotion = "neutral",
                Intent = "statement",
                PoseId = "neutral_1",
                PauseAfterMs = 250,
            },
            new()
            {
                BeatId = "b2",
                ClipId = "clip-2",
                Text = "Second.",
                Emotion = "pleased",
                Intent = "speak",
                PoseId = "talking_1",
                PauseAfterMs = 0,
            },
            new()
            {
                BeatId = "b3",
                ClipId = "clip-3",
                Text = "Third.",
                Emotion = "neutral",
                Intent = "statement",
                PoseId = "neutral_1",
                PauseAfterMs = 0,
            },
        },
    };

    private static AuthoredBeat Clone(
        AuthoredBeat source,
        string? poseId = null,
        string? clipId = null) => new()
    {
        BeatId = source.BeatId,
        ClipId = clipId ?? source.ClipId,
        Text = source.Text,
        Emotion = source.Emotion,
        Intent = source.Intent,
        PoseId = poseId ?? source.PoseId,
        PauseAfterMs = source.PauseAfterMs,
    };

    private static AuthoredReactionRegistry Registry() => new(new[]
    {
        Reaction(
            "good",
            "move_quality.good",
            activation: "requires-verified-fact",
            prohibited: new[] { "game.over" }),
        Reaction("generic", "other.event", activation: "session-event"),
    });

    private static AuthoredReaction Reaction(
        string id,
        string trigger,
        string activation = "session-event",
        int priority = 0,
        double weight = 1.0,
        long cooldownMs = 0,
        string repeatPolicy = "repeatable",
        IEnumerable<string>? prohibited = null,
        string poseId = "neutral_1") => new()
    {
        ReactionId = id,
        Trigger = trigger,
        FactKey = trigger,
        Activation = activation,
        Text = "Line.",
        Emotion = "neutral",
        Intent = "statement",
        PoseId = poseId,
        ClipId = $"clip-{id}",
        Priority = priority,
        Weight = weight,
        CooldownMs = cooldownMs,
        RepeatPolicy = repeatPolicy,
        ProhibitedWhen = prohibited?.ToList() ?? new List<string>(),
        RequireCurrentRevision = true,
    };

    private static ZeroChatRequest Request(IReadOnlyList<ZeroLoreFact> facts) =>
        new(
            "What should I focus on?",
            new ZeroCanonFacts(
                NarrativePhase.Baseline,
                "Zero",
                "AI scout and trainer",
                "Prepare Uncle Rad for the tournament.",
                facts,
                Array.Empty<string>()),
            new ZeroChatBoardFacts(
                "The Collector",
                "opening",
                4,
                "Nf3",
                null,
                "Nf6",
                null,
                0,
                false,
                false,
                null),
            new ZeroTrainingProgress(
                3,
                30,
                NarrativePhase.Baseline,
                27,
                false,
                "Five calibration games; establish the starting grade."),
            new ZeroDisclosureState(
                null,
                false,
                0,
                0,
                1,
                5,
                NarrativePhase.Baseline,
                facts.Where(fact => fact.PlayerMayHear).ToArray(),
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                ZeroPlayerResult.Unknown));
}
