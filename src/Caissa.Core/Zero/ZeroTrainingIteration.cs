namespace Caissa.Core.Zero;

/// <summary>
/// One phase of the 30-game training iteration and the range of completed-game
/// counts at which it is current. The contact phase starts before game 1; the
/// final assessment starts after game 30.
/// </summary>
public sealed record ZeroTrainingPhase(
    NarrativePhase Phase,
    int FirstGamesCompleted,
    int LastGamesCompleted,
    string Focus);

/// <summary>
/// The fixed 30-game training iteration Chich plays before Zero reports back to
/// Coty. Zero has the full lore throughout, but this iteration's player-facing
/// arc is training and grading, not the tournament: the final assessment after
/// game 30 is the last narrative phase the ledger may reach.
///
/// This is the game schedule, not canon. The phase names and order must match
/// <see cref="ZeroCanonCompiler.CanonicalPhaseOrder"/>; the compiler tests assert
/// that they do.
/// </summary>
public static class ZeroTrainingIteration
{
    /// <summary>Games Chich must complete before the final assessment and report.</summary>
    public const int TotalGames = 30;

    /// <summary>Calibration games used as the starting performance sample.</summary>
    public const int BaselineGames = 5;

    /// <summary>Harder games used as the late performance sample.</summary>
    public const int PressureGames = 9;

    private static readonly ZeroTrainingPhase[] PhaseList =
    {
        new(
            NarrativePhase.Contact,
            0,
            0,
            "First meeting and the 30-game training plan; no game has been played."),
        new(
            NarrativePhase.Baseline,
            1,
            5,
            "Five calibration games; establish Chich's starting grade."),
        new(
            NarrativePhase.Coaching,
            6,
            20,
            "Fifteen coached games; formative grades, drills and corrective feedback."),
        new(
            NarrativePhase.Pressure,
            21,
            29,
            "Nine harder, less-assisted games; check that the coaching transfers."),
        new(
            NarrativePhase.FinalAssessment,
            30,
            30,
            "Final assessment after game 30: grade skill and growth, then report back to Coty."),
    };

    /// <summary>Every phase in order, with its inclusive completed-game range.</summary>
    public static IReadOnlyList<ZeroTrainingPhase> Phases { get; } =
        Array.AsReadOnly(PhaseList);

    /// <summary>
    /// Return the phase after <paramref name="gamesCompleted"/> completed games.
    /// Zero games is <see cref="NarrativePhase.Contact"/>; game 30 ends in
    /// <see cref="NarrativePhase.FinalAssessment"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The count is negative or greater than <see cref="TotalGames"/>; later
    /// phases belong to a future iteration and are not part of this schedule.
    /// </exception>
    public static NarrativePhase PhaseForGamesCompleted(int gamesCompleted)
    {
        if (gamesCompleted is < 0 or > TotalGames)
        {
            throw new ArgumentOutOfRangeException(
                nameof(gamesCompleted),
                gamesCompleted,
                $"The training iteration covers 0..{TotalGames} completed games.");
        }

        foreach (var phase in PhaseList)
        {
            if (gamesCompleted >= phase.FirstGamesCompleted &&
                gamesCompleted <= phase.LastGamesCompleted)
            {
                return phase.Phase;
            }
        }

        throw new InvalidOperationException(
            $"No training phase covers {gamesCompleted} completed games.");
    }

    /// <summary>
    /// Position of <paramref name="phase"/> in the iteration, or -1 when the
    /// phase is not part of this 30-game schedule.
    /// </summary>
    public static int PhaseIndex(NarrativePhase phase)
    {
        for (var index = 0; index < PhaseList.Length; index++)
        {
            if (PhaseList[index].Phase == phase)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Return the schedule entry for one phase.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The phase is not part of this iteration.</exception>
    public static ZeroTrainingPhase Describe(NarrativePhase phase)
    {
        foreach (var item in PhaseList)
        {
            if (item.Phase == phase)
            {
                return item;
            }
        }

        throw new ArgumentOutOfRangeException(
            nameof(phase),
            phase,
            "Not a phase of the 30-game training iteration.");
    }
}
