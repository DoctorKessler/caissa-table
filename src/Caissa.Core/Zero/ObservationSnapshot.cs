using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>Where the game is in the opening/middlegame/endgame arc.</summary>
public enum GamePhase
{
    Opening,
    Middlegame,
    Endgame,
    Finished,
}

/// <summary>Which side of the board a fact is about.</summary>
public enum ChessSide
{
    White,
    Black,
}

/// <summary>How an engine score is encoded.</summary>
public enum ScoreKind
{
    /// <summary>Centipawns from <see cref="ZeroScore.Perspective"/>.</summary>
    Cp,

    /// <summary>Mate distance from <see cref="ZeroScore.Perspective"/>.</summary>
    Mate,
}

/// <summary>How much tactical detail the player asked for.</summary>
public enum HintMode
{
    None,
    Subtle,
    Full,
}

/// <summary>The player's commentary frequency setting.</summary>
public enum CommentaryFrequency
{
    Off,
    Rare,
    Normal,
    Talkative,
}

/// <summary>
/// The narrative phase owned by the narrative backend, never the model. These
/// are the phases of the 30-game training iteration, not the later tournament.
/// </summary>
public enum NarrativePhase
{
    Contact,
    Baseline,
    Coaching,
    Pressure,
    FinalAssessment,
}

/// <summary>One accepted move. These are referee facts, not engine claims.</summary>
public sealed record ZeroMoveFacts(
    [property: JsonPropertyName("uci")] string Uci,
    [property: JsonPropertyName("san")] string San,
    [property: JsonPropertyName("ply")] int Ply,
    [property: JsonPropertyName("is_capture")] bool IsCapture,
    [property: JsonPropertyName("captured_piece")] string? CapturedPiece,
    [property: JsonPropertyName("is_check")] bool IsCheck,
    [property: JsonPropertyName("is_mate")] bool IsMate,
    [property: JsonPropertyName("is_promotion")] bool IsPromotion);

/// <summary>The board exactly as the referee reports it, plus the player's view.</summary>
public sealed record ZeroBoardFacts(
    [property: JsonPropertyName("fen")] string Fen,
    [property: JsonPropertyName("side_to_move")] ChessSide SideToMove,
    [property: JsonPropertyName("player_color")] ChessSide PlayerColor,
    [property: JsonPropertyName("ply")] int Ply,
    [property: JsonPropertyName("is_over")] bool IsOver,
    [property: JsonPropertyName("result")] string? Result,
    [property: JsonPropertyName("termination")] string? Termination,
    [property: JsonPropertyName("white_in_check")] bool WhiteInCheck,
    [property: JsonPropertyName("black_in_check")] bool BlackInCheck,
    [property: JsonPropertyName("material_balance_player_pawns")] int MaterialBalancePlayerPawns,
    [property: JsonPropertyName("last_move")] ZeroMoveFacts? LastMove,
    [property: JsonPropertyName("moves")] IReadOnlyList<ZeroMoveFacts> Moves,
    [property: JsonPropertyName("initial_fen")] string? InitialFen = null,
    [property: JsonPropertyName("legal_uci_moves")]
    IReadOnlyList<string>? LegalUciMoves = null);

/// <summary>
/// Clock facts. The current game is untimed and the opponent uses a fixed node
/// budget, so every field is nullable; null means "no clock exists", not zero.
/// </summary>
public sealed record ZeroClockFacts(
    [property: JsonPropertyName("player_clock_ms")] long? PlayerClockMs,
    [property: JsonPropertyName("opponent_clock_ms")] long? OpponentClockMs,
    [property: JsonPropertyName("current_turn_elapsed_ms")] long? CurrentTurnElapsedMs,
    [property: JsonPropertyName("completed_move_durations_ms")]
    IReadOnlyList<long> CompletedMoveDurationsMs);

/// <summary>
/// One UI event the game actually observed. <see cref="TMs"/> is milliseconds
/// since the game started; <see cref="PositionVersion"/> ties it to a board state.
/// </summary>
public sealed record ZeroUiEvent(
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("t_ms")] long TMs,
    [property: JsonPropertyName("position_version")] long PositionVersion,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("square")] string? Square,
    [property: JsonPropertyName("from_square")] string? FromSquare,
    [property: JsonPropertyName("to_square")] string? ToSquare,
    [property: JsonPropertyName("detail")] string? Detail = null);

/// <summary>Aggregate of UI event types since the last committed move.</summary>
public sealed record ZeroUiEventCount(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("count")] int Count);

/// <summary>
/// One normalized engine score. <see cref="PlayerCentipawns"/> is required for a
/// cp score and <see cref="MateInForPlayer"/> for a mate score; neither is derived
/// by the model, and mate is never converted to centipawns.
/// </summary>
public sealed record ZeroScore(
    [property: JsonPropertyName("kind")] ScoreKind Kind,
    [property: JsonPropertyName("value")] int Value,
    [property: JsonPropertyName("perspective")] ChessSide Perspective,
    [property: JsonPropertyName("player_centipawns")] int? PlayerCentipawns,
    [property: JsonPropertyName("mate_in_for_player")] int? MateInForPlayer);

/// <summary>One MultiPV search line. SAN is reconstructed by the backend, never by the model.</summary>
public sealed record ZeroAnalysisCandidate(
    [property: JsonPropertyName("rank")] int Rank,
    [property: JsonPropertyName("score")] ZeroScore Score,
    [property: JsonPropertyName("pv_uci")] IReadOnlyList<string> PvUci,
    [property: JsonPropertyName("pv_san")] IReadOnlyList<string> PvSan);

/// <summary>
/// A Stockfish (or other UCI) analysis snapshot. <see cref="PositionVersion"/> may
/// lag the current board; consumers must check freshness before speaking.
/// </summary>
public sealed record ZeroAnalysisFacts(
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("engine_version")] string? EngineVersion,
    [property: JsonPropertyName("position_version")] long PositionVersion,
    [property: JsonPropertyName("elapsed_ms")] long ElapsedMs,
    [property: JsonPropertyName("depth")] int Depth,
    [property: JsonPropertyName("nodes")] long Nodes,
    [property: JsonPropertyName("score")] ZeroScore? Score,
    [property: JsonPropertyName("candidates")] IReadOnlyList<ZeroAnalysisCandidate> Candidates,
    [property: JsonPropertyName("confidence")] string Confidence,
    [property: JsonPropertyName("caveats")] IReadOnlyList<string> Caveats,
    [property: JsonPropertyName("status")] string Status = ZeroAnalysisStatus.Completed,
    [property: JsonPropertyName("fen")] string? Fen = null);

/// <summary>Completion states for a bounded engine search.</summary>
public static class ZeroAnalysisStatus
{
    public const string Completed = "completed";
    public const string Interrupted = "interrupted";
    public const string Unavailable = "unavailable";
}


/// <summary>A deterministic, rule-grounded fact. Its evidence can be checked in the snapshot.</summary>
public sealed record ZeroInsightFacts(
    [property: JsonPropertyName("insight_id")] string InsightId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("position_version")] long PositionVersion,
    [property: JsonPropertyName("evidence_ids")] IReadOnlyList<string> EvidenceIds,
    [property: JsonPropertyName("summary")] string Summary);

/// <summary>
/// Player-level statistics from the game-owned ledger. Rating here is the
/// bot-calibrated in-game scale, never a bot's hidden rating and never FIDE.
/// </summary>
public sealed record ZeroPlayerStats(
    [property: JsonPropertyName("pool_id")] string PoolId,
    [property: JsonPropertyName("scale")] string Scale,
    [property: JsonPropertyName("rated_games")] int RatedGames,
    [property: JsonPropertyName("games_played")] int GamesPlayed,
    [property: JsonPropertyName("wins")] int Wins,
    [property: JsonPropertyName("draws")] int Draws,
    [property: JsonPropertyName("losses")] int Losses,
    [property: JsonPropertyName("rating")] double? Rating,
    [property: JsonPropertyName("rating_deviation")] double? RatingDeviation,
    [property: JsonPropertyName("interval95")] IReadOnlyList<double> Interval95,
    [property: JsonPropertyName("provisional")] bool Provisional,
    [property: JsonPropertyName("curriculum_objective")] string? CurriculumObjective,
    [property: JsonPropertyName("preferred_openings")]
    IReadOnlyList<ZeroOpeningStat> PreferredOpenings,
    [property: JsonPropertyName("source")] string Source);

/// <summary>One opening pattern with its sample size and score rate.</summary>
public sealed record ZeroOpeningStat(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("games")] int Games,
    [property: JsonPropertyName("score_rate")] double ScoreRate);

/// <summary>One canon fact and who may hear it. The backend owns both flags.</summary>
public sealed record ZeroLoreFact(
    [property: JsonPropertyName("fact_id")] string FactId,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("zero_knows")] bool ZeroKnows,
    [property: JsonPropertyName("player_may_hear")] bool PlayerMayHear);

/// <summary>The bounded lore packet supplied by the narrative backend.</summary>
public sealed record ZeroCanonFacts(
    [property: JsonPropertyName("phase")] NarrativePhase Phase,
    [property: JsonPropertyName("identity")] string Identity,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("motivation")] string Motivation,
    [property: JsonPropertyName("facts")] IReadOnlyList<ZeroLoreFact> Facts,
    [property: JsonPropertyName("forbidden_spoiler_ids")]
    IReadOnlyList<string> ForbiddenSpoilerIds);

/// <summary>A semantic pose the model may name. Raw filenames and animation states stay hidden.</summary>
public sealed record ZeroPoseOption(
    [property: JsonPropertyName("pose_id")] string PoseId,
    [property: JsonPropertyName("intent")] string Intent);

/// <summary>Recent conversation, pacing settings and the only pose IDs the model may choose.</summary>
public sealed record ZeroCommentaryContext(
    [property: JsonPropertyName("recent_topics")] IReadOnlyList<string> RecentTopics,
    [property: JsonPropertyName("last_pose_id")] string? LastPoseId,
    [property: JsonPropertyName("available_poses")] IReadOnlyList<ZeroPoseOption> AvailablePoses,
    [property: JsonPropertyName("cooldown_remaining_ms")] long CooldownRemainingMs,
    [property: JsonPropertyName("unsolicited_question_allowed")] bool UnsolicitedQuestionAllowed,
    [property: JsonPropertyName("hint_mode")] HintMode HintMode,
    [property: JsonPropertyName("frequency")] CommentaryFrequency Frequency,
    [property: JsonPropertyName("player_question")] string? PlayerQuestion,
    [property: JsonPropertyName("assistance_level")]
    ZeroAssistanceLevel AssistanceLevel = ZeroAssistanceLevel.None);

/// <summary>
/// The single read-only view Zero receives: immutable once built, versioned by
/// <see cref="PositionVersion"/>, and free of bot ratings, engine commands and
/// animation details. It is data, never a way to mutate the game.
/// </summary>
public sealed record ObservationSnapshot(
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("observation_id")] string ObservationId,
    [property: JsonPropertyName("game_id")] string GameId,
    [property: JsonPropertyName("position_version")] long PositionVersion,
    [property: JsonPropertyName("observed_at_ms")] long ObservedAtMs,
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("event_type")] string EventType,
    [property: JsonPropertyName("game_phase")] GamePhase GamePhase,
    [property: JsonPropertyName("board")] ZeroBoardFacts Board,
    [property: JsonPropertyName("clocks")] ZeroClockFacts Clocks,
    [property: JsonPropertyName("recent_ui_events")]
    IReadOnlyList<ZeroUiEvent> RecentUiEvents,
    [property: JsonPropertyName("ui_event_counts")]
    IReadOnlyList<ZeroUiEventCount> UiEventCounts,
    [property: JsonPropertyName("analysis")] ZeroAnalysisFacts? Analysis,
    [property: JsonPropertyName("deterministic_insights")]
    IReadOnlyList<ZeroInsightFacts> DeterministicInsights,
    [property: JsonPropertyName("player_stats")] ZeroPlayerStats? PlayerStats,
    [property: JsonPropertyName("zero_canon")] ZeroCanonFacts ZeroCanon,
    [property: JsonPropertyName("commentary_context")]
    ZeroCommentaryContext CommentaryContext,
    [property: JsonPropertyName("verified_observations")]
    IReadOnlyList<ZeroObservation>? VerifiedObservations = null,
    [property: JsonPropertyName("player_assessment")]
    ZeroAssessmentSummary? PlayerAssessment = null)
{
    /// <summary>True only when the analysis was run for this exact position version.</summary>
    [JsonIgnore]
    public bool HasFreshAnalysis =>
        Analysis is not null && Analysis.PositionVersion == PositionVersion;

    /// <summary>True when an evidence id appears in the UI events or deterministic insights.</summary>
    public bool HasEvidence(string evidenceId)
    {
        if (string.IsNullOrWhiteSpace(evidenceId))
        {
            return false;
        }

        return RecentUiEvents?.Any(item => item.EventId == evidenceId) == true ||
            DeterministicInsights?.Any(item => item.InsightId == evidenceId) == true ||
            VerifiedObservations?.Any(item =>
                item.ObservationId == evidenceId ||
                item.SupportingFacts.Contains(evidenceId, StringComparer.Ordinal)) == true;
    }

    /// <summary>Every contract violation, in a stable order.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        ZeroCheck.Schema(errors, nameof(ObservationSnapshot), Schema, ZeroSchemas.Observation);
        ZeroCheck.StableId(errors, "observation_id", ObservationId);
        ZeroCheck.StableId(errors, "game_id", GameId);
        ZeroCheck.StableId(errors, "event_id", EventId);
        ZeroCheck.NotBlank(errors, "event_type", EventType);
        ZeroCheck.NonNegative(errors, "position_version", PositionVersion);
        if (ObservedAtMs <= 0)
        {
            errors.Add("observed_at_ms must be a positive Unix epoch millisecond value");
        }

        if (Board is null)
        {
            errors.Add("board is required");
        }
        else
        {
            ValidateBoard(Board, errors);
        }

        if (Clocks is null)
        {
            errors.Add("clocks is required");
        }
        else
        {
            ValidateClocks(Clocks, errors);
        }

        ValidateUi(RecentUiEvents, UiEventCounts, PositionVersion, errors);
        ValidateAnalysis(Analysis, PositionVersion, errors);
        ValidateInsights(DeterministicInsights, PositionVersion, errors);
        ValidateObservations(VerifiedObservations, GameId, PositionVersion, errors);
        ValidateAssessment(PlayerAssessment, GameId, errors);
        ValidateStats(PlayerStats, errors);

        if (ZeroCanon is null)
        {
            errors.Add("zero_canon is required");
        }
        else
        {
            ValidateCanon(ZeroCanon, errors);
        }

        if (CommentaryContext is null)
        {
            errors.Add("commentary_context is required");
        }
        else
        {
            ValidateCommentary(CommentaryContext, errors);
        }

        return errors;
    }

    /// <summary>Throw when any invariant is broken.</summary>
    /// <exception cref="ZeroContractException">One or more fields are invalid.</exception>
    public void EnsureValid()
    {
        var errors = Validate();
        if (errors.Count > 0)
        {
            throw new ZeroContractException(nameof(ObservationSnapshot), errors);
        }
    }

    private static void ValidateBoard(ZeroBoardFacts board, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(board.Fen) ||
            board.Fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 6)
        {
            errors.Add("board.fen must contain six FEN fields");
        }

        if (board.Ply < 0)
        {
            errors.Add("board.ply must be >= 0");
        }

        if (board.InitialFen is not null &&
            (string.IsNullOrWhiteSpace(board.InitialFen) ||
                board.InitialFen.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 6))
        {
            errors.Add("board.initial_fen must contain six FEN fields when present");
        }

        if (board.LegalUciMoves is not null)
        {
            foreach (var legal in board.LegalUciMoves)
            {
                if (string.IsNullOrWhiteSpace(legal) || legal.Length is < 4 or > 5)
                {
                    errors.Add("board.legal_uci_moves entries must be UCI moves like e2e4");
                    break;
                }
            }
        }

        if (board.IsOver)
        {
            if (string.IsNullOrWhiteSpace(board.Result) ||
                string.IsNullOrWhiteSpace(board.Termination))
            {
                errors.Add("board.result and board.termination are required when board.is_over is true");
            }
        }

        if (board.Moves is null)
        {
            errors.Add("board.moves is required");
        }
        else
        {
            if (board.Moves.Count != board.Ply)
            {
                errors.Add("board.moves must contain exactly one entry per ply");
            }

            foreach (var move in board.Moves)
            {
                if (move is null)
                {
                    errors.Add("board.moves entries must not be null");
                    continue;
                }

                ZeroCheck.NotBlank(errors, "board.moves[].uci", move.Uci);
                ZeroCheck.NotBlank(errors, "board.moves[].san", move.San);
                if (move.Ply < 1 || move.Ply > board.Ply)
                {
                    errors.Add("board.moves[].ply must be between 1 and board.ply");
                }
            }

            if (board.Moves.Count > 0 && board.LastMove is not null &&
                board.Moves[^1].Uci != board.LastMove.Uci)
            {
                errors.Add("board.last_move must equal the last entry in board.moves");
            }
        }

        if (board.LastMove is not null)
        {
            ZeroCheck.NotBlank(errors, "board.last_move.uci", board.LastMove.Uci);
            ZeroCheck.NotBlank(errors, "board.last_move.san", board.LastMove.San);
            if (board.LastMove.Ply != board.Ply)
            {
                errors.Add("board.last_move.ply must equal board.ply");
            }
        }
    }

    private static void ValidateClocks(ZeroClockFacts clocks, List<string> errors)
    {
        if (clocks.PlayerClockMs is < 0)
        {
            errors.Add("clocks.player_clock_ms must be >= 0 when present");
        }

        if (clocks.OpponentClockMs is < 0)
        {
            errors.Add("clocks.opponent_clock_ms must be >= 0 when present");
        }

        if (clocks.CurrentTurnElapsedMs is < 0)
        {
            errors.Add("clocks.current_turn_elapsed_ms must be >= 0 when present");
        }

        if (clocks.CompletedMoveDurationsMs is null)
        {
            errors.Add("clocks.completed_move_durations_ms is required (use an empty array)");
            return;
        }

        foreach (var duration in clocks.CompletedMoveDurationsMs)
        {
            if (duration < 0)
            {
                errors.Add("clocks.completed_move_durations_ms entries must be >= 0");
                break;
            }
        }
    }

    private static void ValidateUi(
        IReadOnlyList<ZeroUiEvent>? events,
        IReadOnlyList<ZeroUiEventCount>? counts,
        long positionVersion,
        List<string> errors)
    {
        if (events is null)
        {
            errors.Add("recent_ui_events is required");
        }
        else
        {
            var ids = new List<string>();
            foreach (var item in events)
            {
                if (item is null)
                {
                    errors.Add("recent_ui_events entries must not be null");
                    continue;
                }

                ids.Add(item.EventId);
                ZeroCheck.StableId(errors, "recent_ui_events[].event_id", item.EventId);
                ZeroCheck.NotBlank(errors, "recent_ui_events[].type", item.Type);
                ZeroCheck.NotBlank(errors, "recent_ui_events[].source", item.Source);
                ZeroCheck.NonNegative(errors, "recent_ui_events[].t_ms", item.TMs);
                ZeroCheck.NonNegative(
                    errors, "recent_ui_events[].position_version", item.PositionVersion);
                if (item.PositionVersion > positionVersion)
                {
                    errors.Add("recent_ui_events[].position_version cannot be newer than the snapshot");
                }

                ZeroCheck.Square(errors, "recent_ui_events[].square", item.Square);
                ZeroCheck.Square(errors, "recent_ui_events[].from_square", item.FromSquare);
                ZeroCheck.Square(errors, "recent_ui_events[].to_square", item.ToSquare);
                if (item.Detail is not null)
                {
                    ZeroCheck.NotBlank(errors, "recent_ui_events[].detail", item.Detail);
                }
            }

            if (!ZeroCheck.AllUnique(ids))
            {
                errors.Add("recent_ui_events[].event_id must be unique");
            }
        }

        if (counts is null)
        {
            errors.Add("ui_event_counts is required (use an empty array)");
            return;
        }

        var types = new List<string>();
        foreach (var item in counts)
        {
            if (item is null)
            {
                errors.Add("ui_event_counts entries must not be null");
                continue;
            }

            types.Add(item.Type);
            ZeroCheck.NotBlank(errors, "ui_event_counts[].type", item.Type);
            ZeroCheck.NonNegative(errors, "ui_event_counts[].count", item.Count);
        }

        if (!ZeroCheck.AllUnique(types))
        {
            errors.Add("ui_event_counts[].type must be unique");
        }
    }

    private static void ValidateAnalysis(
        ZeroAnalysisFacts? analysis,
        long positionVersion,
        List<string> errors)
    {
        if (analysis is null)
        {
            return;
        }

        ZeroCheck.NotBlank(errors, "analysis.engine", analysis.Engine);
        ZeroCheck.NotBlank(errors, "analysis.confidence", analysis.Confidence);
        ZeroCheck.NonNegative(errors, "analysis.position_version", analysis.PositionVersion);
        ZeroCheck.NonNegative(errors, "analysis.elapsed_ms", analysis.ElapsedMs);
        ZeroCheck.NonNegative(errors, "analysis.depth", analysis.Depth);
        ZeroCheck.NonNegative(errors, "analysis.nodes", analysis.Nodes);
        if (analysis.PositionVersion > positionVersion)
        {
            errors.Add("analysis.position_version cannot be newer than the snapshot");
        }

        ValidateScore(analysis.Score, "analysis.score", errors);

        if (analysis.Candidates is null)
        {
            errors.Add("analysis.candidates is required (use an empty array)");
        }
        else
        {
            var ranks = new List<string>();
            foreach (var candidate in analysis.Candidates)
            {
                if (candidate is null)
                {
                    errors.Add("analysis.candidates entries must not be null");
                    continue;
                }

                ranks.Add(candidate.Rank.ToString());
                if (candidate.Rank < 1)
                {
                    errors.Add("analysis.candidates[].rank must be >= 1");
                }

                ValidateScore(candidate.Score, "analysis.candidates[].score", errors);

                if (candidate.PvUci is null || candidate.PvUci.Count == 0)
                {
                    errors.Add("analysis.candidates[].pv_uci must contain at least one move");
                }

                if (candidate.PvSan is null)
                {
                    errors.Add("analysis.candidates[].pv_san is required (use an empty array)");
                }
                else if (candidate.PvUci is not null &&
                    candidate.PvSan.Count > 0 &&
                    candidate.PvSan.Count != candidate.PvUci.Count)
                {
                    errors.Add("analysis.candidates[].pv_san must have the same length as pv_uci");
                }
            }

            if (!ZeroCheck.AllUnique(ranks))
            {
                errors.Add("analysis.candidates[].rank must be unique");
            }
        }

        if (analysis.Caveats is null)
        {
            errors.Add("analysis.caveats is required (use an empty array)");
        }

        if (analysis.Status is not (ZeroAnalysisStatus.Completed or
            ZeroAnalysisStatus.Interrupted or ZeroAnalysisStatus.Unavailable))
        {
            errors.Add("analysis.status must be completed, interrupted or unavailable");
        }

        if (analysis.Fen is not null &&
            (string.IsNullOrWhiteSpace(analysis.Fen) ||
                analysis.Fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 6))
        {
            errors.Add("analysis.fen must contain six FEN fields when present");
        }
    }

    private static void ValidateScore(ZeroScore? score, string field, List<string> errors)
    {
        if (score is null)
        {
            return;
        }

        if (score.Kind == ScoreKind.Cp)
        {
            if (score.PlayerCentipawns is null)
            {
                errors.Add($"{field}.player_centipawns is required for a cp score");
            }

            if (score.MateInForPlayer is not null)
            {
                errors.Add($"{field}.mate_in_for_player must be null for a cp score");
            }
        }
        else
        {
            if (score.MateInForPlayer is null or 0)
            {
                errors.Add($"{field}.mate_in_for_player must be a non-zero mate distance");
            }

            if (score.PlayerCentipawns is not null)
            {
                errors.Add($"{field}.player_centipawns must be null for a mate score");
            }
        }
    }

    private static void ValidateInsights(
        IReadOnlyList<ZeroInsightFacts>? insights,
        long positionVersion,
        List<string> errors)
    {
        if (insights is null)
        {
            errors.Add("deterministic_insights is required (use an empty array)");
            return;
        }

        var ids = new List<string>();
        foreach (var insight in insights)
        {
            if (insight is null)
            {
                errors.Add("deterministic_insights entries must not be null");
                continue;
            }

            ids.Add(insight.InsightId);
            ZeroCheck.StableId(errors, "deterministic_insights[].insight_id", insight.InsightId);
            ZeroCheck.NotBlank(errors, "deterministic_insights[].kind", insight.Kind);
            ZeroCheck.NotBlank(errors, "deterministic_insights[].summary", insight.Summary);
            ZeroCheck.NonNegative(
                errors, "deterministic_insights[].position_version", insight.PositionVersion);
            if (insight.PositionVersion > positionVersion)
            {
                errors.Add("deterministic_insights[].position_version cannot be newer than the snapshot");
            }

            if (insight.EvidenceIds is null || insight.EvidenceIds.Count == 0)
            {
                errors.Add("deterministic_insights[].evidence_ids must contain at least one id");
            }
            else
            {
                foreach (var id in insight.EvidenceIds)
                {
                    ZeroCheck.StableId(errors, "deterministic_insights[].evidence_ids[]", id);
                }
            }
        }

        if (!ZeroCheck.AllUnique(ids))
        {
            errors.Add("deterministic_insights[].insight_id must be unique");
        }
    }

    private static void ValidateObservations(
        IReadOnlyList<ZeroObservation>? observations,
        string gameId,
        long positionVersion,
        List<string> errors)
    {
        if (observations is null)
        {
            return;
        }

        var ids = new List<string>();
        foreach (var observation in observations)
        {
            if (observation is null)
            {
                errors.Add("verified_observations entries must not be null");
                continue;
            }

            ids.Add(observation.ObservationId);
            ZeroCheck.StableId(errors, "verified_observations[].observation_id", observation.ObservationId);
            ZeroCheck.StableId(errors, "verified_observations[].session_id", observation.SessionId);
            ZeroCheck.NonNegative(errors, "verified_observations[].board_revision", observation.BoardRevision);
            ZeroCheck.NotBlank(errors, "verified_observations[].detection_method", observation.DetectionMethod);
            ZeroCheck.NotBlank(errors, "verified_observations[].summary", observation.Summary);
            if (!string.Equals(observation.SessionId, gameId, StringComparison.Ordinal))
            {
                errors.Add("verified_observations[].session_id must equal the snapshot game_id");
            }

            if (observation.BoardRevision > positionVersion)
            {
                errors.Add("verified_observations[].board_revision cannot be newer than the snapshot");
            }

            if (observation.SupportingFacts is null || observation.SupportingFacts.Count == 0)
            {
                errors.Add("verified_observations[].supporting_facts must contain at least one id");
            }

            if (observation.SkillCategories is null)
            {
                errors.Add("verified_observations[].skill_categories is required (use an empty array)");
            }

            if (observation.EligibleReactionKeys is null)
            {
                errors.Add("verified_observations[].eligible_reaction_keys is required (use an empty array)");
            }

            if (observation.Limitations is null)
            {
                errors.Add("verified_observations[].limitations is required (use an empty array)");
            }

            if (observation.Analysis is not null)
            {
                ZeroCheck.NotBlank(errors, "verified_observations[].analysis.engine", observation.Analysis.Engine);
                ZeroCheck.NonNegative(errors, "verified_observations[].analysis.depth", observation.Analysis.Depth);
                ZeroCheck.NonNegative(errors, "verified_observations[].analysis.nodes", observation.Analysis.Nodes);
                ZeroCheck.NonNegative(
                    errors,
                    "verified_observations[].analysis.position_version",
                    observation.Analysis.PositionVersion);
            }
        }

        if (!ZeroCheck.AllUnique(ids))
        {
            errors.Add("verified_observations[].observation_id must be unique");
        }
    }

    private static void ValidateAssessment(
        ZeroAssessmentSummary? assessment,
        string gameId,
        List<string> errors)
    {
        if (assessment is null)
        {
            return;
        }

        if (!string.Equals(assessment.SessionId, gameId, StringComparison.Ordinal))
        {
            errors.Add("player_assessment.session_id must equal the snapshot game_id");
        }

        ZeroCheck.NonNegative(errors, "player_assessment.board_revision", assessment.BoardRevision);
        ZeroCheck.NonNegative(errors, "player_assessment.opportunity_count", assessment.OpportunityCount);
        ZeroCheck.NonNegative(errors, "player_assessment.assisted_opportunities", assessment.AssistedOpportunities);
        ZeroCheck.NonNegative(errors, "player_assessment.independent_opportunities", assessment.IndependentOpportunities);
        if (assessment.Skills is null)
        {
            errors.Add("player_assessment.skills is required (use an empty array)");
        }

        if (assessment.ObservedStrengths is null || assessment.ObservedWeaknesses is null ||
            assessment.RecurringMistakeCategories is null || assessment.Examples is null ||
            assessment.Limitations is null)
        {
            errors.Add("player_assessment collections must not be null");
        }

        ZeroCheck.NotBlank(errors, "player_assessment.recommended_training_focus", assessment.RecommendedTrainingFocus);
    }

    private static void ValidateStats(ZeroPlayerStats? stats, List<string> errors)
    {
        if (stats is null)
        {
            return;
        }

        ZeroCheck.NotBlank(errors, "player_stats.pool_id", stats.PoolId);
        ZeroCheck.NotBlank(errors, "player_stats.scale", stats.Scale);
        ZeroCheck.NotBlank(errors, "player_stats.source", stats.Source);
        ZeroCheck.NonNegative(errors, "player_stats.rated_games", stats.RatedGames);
        ZeroCheck.NonNegative(errors, "player_stats.games_played", stats.GamesPlayed);
        ZeroCheck.NonNegative(errors, "player_stats.wins", stats.Wins);
        ZeroCheck.NonNegative(errors, "player_stats.draws", stats.Draws);
        ZeroCheck.NonNegative(errors, "player_stats.losses", stats.Losses);

        var decidedGames = (long)stats.Wins + stats.Draws + stats.Losses;
        if (decidedGames != stats.GamesPlayed)
        {
            errors.Add("player_stats.games_played must equal wins + draws + losses");
        }

        if (stats.Rating is < 0)
        {
            errors.Add("player_stats.rating must be >= 0 when present");
        }

        if (stats.RatingDeviation is < 0)
        {
            errors.Add("player_stats.rating_deviation must be >= 0 when present");
        }

        if (stats.Rating is null && stats.RatingDeviation is not null)
        {
            errors.Add("player_stats.rating_deviation requires player_stats.rating");
        }

        if (stats.Interval95 is null)
        {
            errors.Add("player_stats.interval95 is required (use an empty array)");
        }
        else if (stats.Interval95.Count is not (0 or 2))
        {
            errors.Add("player_stats.interval95 must be empty or contain [low, high]");
        }
        else if (stats.Interval95.Count == 2 && stats.Interval95[0] > stats.Interval95[1])
        {
            errors.Add("player_stats.interval95 low must not exceed high");
        }

        if (stats.PreferredOpenings is null)
        {
            errors.Add("player_stats.preferred_openings is required (use an empty array)");
            return;
        }

        foreach (var opening in stats.PreferredOpenings)
        {
            if (opening is null)
            {
                errors.Add("player_stats.preferred_openings entries must not be null");
                continue;
            }

            ZeroCheck.NotBlank(errors, "player_stats.preferred_openings[].name", opening.Name);
            if (opening.Games < 1)
            {
                errors.Add("player_stats.preferred_openings[].games must be >= 1");
            }

            if (opening.ScoreRate is < 0 or > 1)
            {
                errors.Add("player_stats.preferred_openings[].score_rate must be between 0 and 1");
            }
        }
    }

    private static void ValidateCanon(ZeroCanonFacts canon, List<string> errors)
    {
        ZeroCheck.NotBlank(errors, "zero_canon.identity", canon.Identity);
        ZeroCheck.NotBlank(errors, "zero_canon.role", canon.Role);
        ZeroCheck.NotBlank(errors, "zero_canon.motivation", canon.Motivation);

        if (canon.Facts is null)
        {
            errors.Add("zero_canon.facts is required (use an empty array)");
            return;
        }

        var facts = new Dictionary<string, ZeroLoreFact>(StringComparer.Ordinal);
        foreach (var fact in canon.Facts)
        {
            if (fact is null)
            {
                errors.Add("zero_canon.facts entries must not be null");
                continue;
            }

            ZeroCheck.StableId(errors, "zero_canon.facts[].fact_id", fact.FactId);
            ZeroCheck.NotBlank(errors, "zero_canon.facts[].text", fact.Text);
            if (fact.PlayerMayHear && !fact.ZeroKnows)
            {
                errors.Add("zero_canon.facts[].player_may_hear requires zero_knows");
            }

            if (!facts.TryAdd(fact.FactId, fact))
            {
                errors.Add("zero_canon.facts[].fact_id must be unique");
            }
        }

        if (canon.ForbiddenSpoilerIds is null)
        {
            errors.Add("zero_canon.forbidden_spoiler_ids is required (use an empty array)");
            return;
        }

        foreach (var id in canon.ForbiddenSpoilerIds)
        {
            if (!facts.TryGetValue(id, out var fact))
            {
                errors.Add($"zero_canon.forbidden_spoiler_ids references unknown fact '{id}'");
            }
            else if (fact.PlayerMayHear)
            {
                errors.Add(
                    $"zero_canon.forbidden_spoiler_ids cannot include player-visible fact '{id}'");
            }
        }
    }

    private static void ValidateCommentary(
        ZeroCommentaryContext commentary,
        List<string> errors)
    {
        if (commentary.RecentTopics is null)
        {
            errors.Add("commentary_context.recent_topics is required (use an empty array)");
        }
        else
        {
            foreach (var topic in commentary.RecentTopics)
            {
                ZeroCheck.NotBlank(errors, "commentary_context.recent_topics[]", topic);
            }
        }

        if (commentary.LastPoseId is not null)
        {
            ZeroCheck.Pose(errors, "commentary_context.last_pose_id", commentary.LastPoseId);
        }

        ZeroCheck.NonNegative(
            errors, "commentary_context.cooldown_remaining_ms", commentary.CooldownRemainingMs);

        if (commentary.PlayerQuestion is not null)
        {
            ZeroCheck.NotBlank(
                errors, "commentary_context.player_question", commentary.PlayerQuestion);
        }

        if (commentary.AvailablePoses is null)
        {
            errors.Add("commentary_context.available_poses is required (use an empty array)");
            return;
        }

        var ids = new List<string>();
        foreach (var pose in commentary.AvailablePoses)
        {
            if (pose is null)
            {
                errors.Add("commentary_context.available_poses entries must not be null");
                continue;
            }

            ids.Add(pose.PoseId);
            ZeroCheck.Pose(errors, "commentary_context.available_poses[].pose_id", pose.PoseId);
            ZeroCheck.NotBlank(errors, "commentary_context.available_poses[].intent", pose.Intent);
        }

        if (!ZeroCheck.AllUnique(ids))
        {
            errors.Add("commentary_context.available_poses[].pose_id must be unique");
        }
    }
}
