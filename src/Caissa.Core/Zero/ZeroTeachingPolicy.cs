using System;

namespace Caissa.Core.Zero;

/// <summary>
/// The information the backend has actually disclosed before a player decision.
/// The model may vary delivery but may not escalate this level on its own.
/// </summary>
public enum ZeroAssistanceLevel
{
    None,
    GuidingQuestion,
    DirectionalHint,
    TacticalExplanation,
    RecommendedMove,
    FullSolution,
}

/// <summary>
/// Deterministic information-disclosure and intervention policy. The game owns
/// the level; this class only answers what a level permits and when an
/// intervention is warranted. It does not contain chess analysis.
/// </summary>
public static class ZeroTeachingPolicy
{
    /// <summary>Minimum intervening moves between unsolicited teaching beats.</summary>
    public const int InterventionCooldownMoves = 3;

    /// <summary>Do not repeat the same observation id within this many moves.</summary>
    public const int RepetitionWindowMoves = 6;

    public static bool IsDefined(ZeroAssistanceLevel level) =>
        Enum.IsDefined(level);

    public static bool AllowsGuidingQuestion(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.GuidingQuestion;

    public static bool AllowsDirectionalHint(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.DirectionalHint;

    public static bool AllowsTacticalExplanation(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.TacticalExplanation;

    /// <summary>Only an explicit recommended-move disclosure permits naming a move.</summary>
    public static bool AllowsRecommendedMove(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.RecommendedMove;

    public static bool AllowsFullSolution(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.FullSolution;

    public static bool AllowsNamedSquare(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.DirectionalHint;

    public static bool AllowsTacticName(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.TacticalExplanation;

    public static bool AllowsEvaluationNumber(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.TacticalExplanation;

    public static bool AllowsLegalMove(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.RecommendedMove;

    public static bool AllowsPrincipalVariation(ZeroAssistanceLevel level) =>
        level >= ZeroAssistanceLevel.FullSolution;

    /// <summary>
    /// A strict assessment or competitive context must defer teaching content
    /// until the player's decision has been committed. It never suppresses a
    /// post-decision explanation.
    /// </summary>
    public static bool DefersUntilDecision(
        ZeroAssistanceLevel level,
        bool strictAssessmentOrCompetitive) =>
        strictAssessmentOrCompetitive &&
        level <= ZeroAssistanceLevel.DirectionalHint;

    /// <summary>Assisted work is never counted as independent proof of recognition.</summary>
    public static bool CountsAsIndependent(ZeroAssistanceLevel level) =>
        level == ZeroAssistanceLevel.None;

    /// <summary>
    /// A non-routine intervention needs a verified observation and must respect
    /// both the move cooldown and a repeated-observation window.
    /// </summary>
    public static bool ShouldIntervene(
        ZeroAssistanceLevel level,
        bool hasVerifiedObservation,
        int movesSinceLastIntervention,
        int movesSinceSameObservation)
    {
        if (!hasVerifiedObservation)
        {
            return false;
        }

        if (movesSinceLastIntervention < InterventionCooldownMoves)
        {
            return false;
        }

        if (movesSinceSameObservation < RepetitionWindowMoves)
        {
            return false;
        }

        return level >= ZeroAssistanceLevel.GuidingQuestion;
    }

    /// <summary>Prompt-safe description of the information boundary.</summary>
    public static string Guidance(ZeroAssistanceLevel level) => level switch
    {
        ZeroAssistanceLevel.None =>
            "No assistance has been disclosed. Describe only neutral board observations. " +
            "Do not ask a narrowing question, name a square, tactic, evaluation number, move or solution.",
        ZeroAssistanceLevel.GuidingQuestion =>
            "A general guiding question may be asked. Do not name a square, tactic, " +
            "evaluation number, move or solution.",
        ZeroAssistanceLevel.DirectionalHint =>
            "A directional hint may name a piece, side, file, square or area. Do not name " +
            "a tactic, evaluation number, legal move or solution.",
        ZeroAssistanceLevel.TacticalExplanation =>
            "A verified tactical motif and a bounded evaluation may be explained. Do not name " +
            "a legal move, principal variation or complete solution.",
        ZeroAssistanceLevel.RecommendedMove =>
            "One recommended move may be named only when it is in the supplied verified facts. " +
            "Do not give a principal variation or complete solution.",
        ZeroAssistanceLevel.FullSolution =>
            "The full verified solution may be disclosed, but never invented.",
        _ => "Unknown assistance level: disclose nothing.",
    };
}
