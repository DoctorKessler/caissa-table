using System.Text.Json.Serialization;

namespace Caissa.Core.Zero;

/// <summary>One qualitative grade in the final training report.</summary>
public enum ZeroAssessmentGrade
{
    /// <summary>There was not enough recorded evidence to grade this dimension.</summary>
    NotAssessed,

    F,
    D,
    C,
    B,
    A,
    S,
}

/// <summary>
/// Recorded results for one training block. Unknown results are not included;
/// the caller must keep the tally separate from the completed-game count.
/// </summary>
public sealed record ZeroResultTally(
    [property: JsonPropertyName("wins")] int Wins,
    [property: JsonPropertyName("draws")] int Draws,
    [property: JsonPropertyName("losses")] int Losses)
{
    /// <summary>Number of results represented by this tally.</summary>
    [JsonIgnore]
    public int Games => Wins + Draws + Losses;

    /// <summary>Chess score percentage, rounded to the nearest whole point.</summary>
    [JsonIgnore]
    public int ScorePercent => Games == 0
        ? 0
        : (int)Math.Round(
            (Wins + (Draws * 0.5)) * 100.0 / Games,
            MidpointRounding.AwayFromZero);
}

/// <summary>
/// One comparable performance sample in the final assessment. The phase is
/// retained so the report is self-describing and a future iteration can use a
/// different schedule without changing the assessment shape.
/// </summary>
public sealed record ZeroAssessmentBlock(
    [property: JsonPropertyName("phase")] NarrativePhase Phase,
    [property: JsonPropertyName("games")] int Games,
    [property: JsonPropertyName("wins")] int Wins,
    [property: JsonPropertyName("draws")] int Draws,
    [property: JsonPropertyName("losses")] int Losses,
    [property: JsonPropertyName("score_percent")] int ScorePercent)
{
    /// <summary>Build a block from its recorded tally.</summary>
    public static ZeroAssessmentBlock From(NarrativePhase phase, ZeroResultTally tally) =>
        new(phase, tally.Games, tally.Wins, tally.Draws, tally.Losses, tally.ScorePercent);
}

/// <summary>
/// The typed end-of-iteration artifact. It is derived from game-owned progress,
/// not from the model, a lore fact or a gameplay-memory entry.
///
/// Skill is graded from the player's recorded score across the iteration.
/// Growth compares the baseline calibration block with the pressure block, so
/// it measures transfer rather than simply repeating the overall score.
/// The artifact exists only after all thirty games and all five disclosure tasks
/// are complete.
/// </summary>
public sealed record ZeroFinalAssessment(
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("games_completed")] int GamesCompleted,
    [property: JsonPropertyName("total_games")] int TotalGames,
    [property: JsonPropertyName("wins")] int Wins,
    [property: JsonPropertyName("draws")] int Draws,
    [property: JsonPropertyName("losses")] int Losses,
    [property: JsonPropertyName("score_percent")] int ScorePercent,
    [property: JsonPropertyName("skill_grade")] ZeroAssessmentGrade SkillGrade,
    [property: JsonPropertyName("growth_grade")] ZeroAssessmentGrade GrowthGrade,
    [property: JsonPropertyName("baseline")] ZeroAssessmentBlock Baseline,
    [property: JsonPropertyName("pressure")] ZeroAssessmentBlock Pressure,
    [property: JsonPropertyName("completed_tasks")] int CompletedTasks,
    [property: JsonPropertyName("total_tasks")] int TotalTasks,
    [property: JsonPropertyName("questions_asked")] int QuestionsAsked,
    [property: JsonPropertyName("reflections")] int Reflections,
    [property: JsonPropertyName("insight_requests")] int InsightRequests,
    [property: JsonPropertyName("final_result")] ZeroPlayerResult FinalResult,
    [property: JsonPropertyName("report_to_coty")] string ReportToCoty)
{
    /// <summary>Minimum recorded games in each growth block.</summary>
    public const int MinimumGrowthBlockGames = 3;

    /// <summary>Human-readable skill label for UI and chat.</summary>
    [JsonIgnore]
    public string SkillLabel => GradeLabel(SkillGrade);

    /// <summary>Human-readable growth label for UI and chat.</summary>
    [JsonIgnore]
    public string GrowthLabel => GradeLabel(GrowthGrade);

    /// <summary>
    /// Build the artifact when the iteration and disclosure track are complete.
    /// Returns null before both gates, so a partial report cannot be mistaken for
    /// the end-of-iteration assessment.
    /// </summary>
    public static ZeroFinalAssessment? TryBuild(
        ZeroTrainingProgress progress,
        ZeroDisclosureState disclosure,
        ZeroResultTally baseline,
        ZeroResultTally pressure)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(disclosure);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(pressure);

        if (!progress.IsComplete ||
            progress.GamesCompleted != progress.TotalGames ||
            disclosure.TotalTasks <= 0 ||
            disclosure.CompletedTasks != disclosure.TotalTasks)
        {
            return null;
        }

        var total = new ZeroResultTally(progress.Wins, progress.Draws, progress.Losses);
        var baselineBlock = ZeroAssessmentBlock.From(NarrativePhase.Baseline, baseline);
        var pressureBlock = ZeroAssessmentBlock.From(NarrativePhase.Pressure, pressure);
        var skill = GradeSkill(total);
        var growth = GradeGrowth(baseline, pressure);

        return new ZeroFinalAssessment(
            ZeroSchemas.FinalAssessment,
            progress.GamesCompleted,
            progress.TotalGames,
            total.Wins,
            total.Draws,
            total.Losses,
            total.ScorePercent,
            skill,
            growth,
            baselineBlock,
            pressureBlock,
            disclosure.CompletedTasks,
            disclosure.TotalTasks,
            disclosure.QuestionsAsked,
            disclosure.Reflections,
            disclosure.InsightRequests,
            disclosure.LastResult,
            BuildReport(
                progress,
                disclosure,
                total,
                baseline,
                pressure,
                skill,
                growth));
    }

    /// <summary>Turn a grade into the label used in reports.</summary>
    public static string GradeLabel(ZeroAssessmentGrade grade) =>
        grade == ZeroAssessmentGrade.NotAssessed ? "not assessed" : grade.ToString();

    /// <summary>Turn the last referee result into report text.</summary>
    public static string ResultLabel(ZeroPlayerResult result) => result switch
    {
        ZeroPlayerResult.Win => "win",
        ZeroPlayerResult.Draw => "draw",
        ZeroPlayerResult.Loss => "loss",
        _ => "not recorded",
    };

    private static ZeroAssessmentGrade GradeSkill(ZeroResultTally total)
    {
        if (total.Games == 0)
        {
            return ZeroAssessmentGrade.NotAssessed;
        }

        return total.ScorePercent switch
        {
            >= 75 => ZeroAssessmentGrade.S,
            >= 65 => ZeroAssessmentGrade.A,
            >= 55 => ZeroAssessmentGrade.B,
            >= 45 => ZeroAssessmentGrade.C,
            >= 35 => ZeroAssessmentGrade.D,
            _ => ZeroAssessmentGrade.F,
        };
    }

    private static ZeroAssessmentGrade GradeGrowth(
        ZeroResultTally baseline,
        ZeroResultTally pressure)
    {
        if (baseline.Games < MinimumGrowthBlockGames ||
            pressure.Games < MinimumGrowthBlockGames)
        {
            return ZeroAssessmentGrade.NotAssessed;
        }

        var delta = pressure.ScorePercent - baseline.ScorePercent;
        return delta switch
        {
            >= 30 => ZeroAssessmentGrade.S,
            >= 20 => ZeroAssessmentGrade.A,
            >= 10 => ZeroAssessmentGrade.B,
            >= 0 => ZeroAssessmentGrade.C,
            >= -10 => ZeroAssessmentGrade.D,
            _ => ZeroAssessmentGrade.F,
        };
    }

    private static string BuildReport(
        ZeroTrainingProgress progress,
        ZeroDisclosureState disclosure,
        ZeroResultTally total,
        ZeroResultTally baseline,
        ZeroResultTally pressure,
        ZeroAssessmentGrade skill,
        ZeroAssessmentGrade growth)
    {
        var skillText = skill == ZeroAssessmentGrade.NotAssessed
            ? "Skill grade not assessed: no recorded results."
            : $"Skill grade {GradeLabel(skill)}: {total.ScorePercent}% over " +
                $"{total.Games} recorded results ({total.Wins}W {total.Draws}D {total.Losses}L).";
        var growthText = growth == ZeroAssessmentGrade.NotAssessed
            ? "Growth grade not assessed: insufficient baseline or pressure samples."
            : $"Growth grade {GradeLabel(growth)}: baseline {BlockText(baseline)}; " +
                $"pressure {BlockText(pressure)}.";

        return $"Coty, Chich completed the {progress.TotalGames}-game training iteration. " +
            $"{skillText} {growthText} " +
            $"All {disclosure.CompletedTasks} training tasks are complete. " +
            $"Interaction: {disclosure.QuestionsAsked} questions, " +
            $"{disclosure.Reflections} reflections, " +
            $"{disclosure.InsightRequests} insight requests. " +
            $"Final game: {ResultLabel(disclosure.LastResult)}.";
    }

    private static string BlockText(ZeroResultTally tally) =>
        tally.Games == 0
            ? "no recorded results"
            : $"{tally.ScorePercent}% over {tally.Games} games " +
                $"({tally.Wins}W {tally.Draws}D {tally.Losses}L)";
}
