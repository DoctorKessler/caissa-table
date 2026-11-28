namespace Caissa.Core.Zero;

/// <summary>Tracks retryable archive and training writes for one finished match.</summary>
public sealed class FinishedGameSaveState
{
    /// <summary>Whether the caller's archive operation has succeeded.</summary>
    public bool Archived { get; private set; }
    /// <summary>Whether the caller's training operation has succeeded.</summary>
    public bool TrainingRecorded { get; private set; }

    /// <summary>
    /// Retry unfinished operations in order. The caller supplies idempotent
    /// operations returning false on failure; no training write occurs before
    /// archive success. Completed operations are not repeated. Exceptions from
    /// either operation propagate and its step remains pending.
    /// </summary>
    public bool TrySave(Func<bool> archive, Func<bool> recordTraining)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(recordTraining);
        if (!Archived) Archived = archive();
        if (!Archived) return false;
        if (!TrainingRecorded) TrainingRecorded = recordTraining();
        return TrainingRecorded;
    }
}
