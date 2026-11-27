using Caissa.Core.Engines;

namespace Caissa.Core.Zero;

/// <summary>The kind of score an engine actually returned. Mate is never a centipawn.</summary>
public enum ZeroTacticalEngineScoreKind
{
    Centipawns,
    Mate,
}

/// <summary>
/// How many defensive replies were actually examined. <see cref="Exhaustive"/> is
/// true only when every legal reply fitted inside <see cref="Budget"/>; a truncated
/// enumeration must never be described as complete coverage.
/// </summary>
public sealed record ZeroReplyCoverage(
    int LegalReplies,
    int EnumeratedReplies,
    int Budget,
    bool Exhaustive,
    string Method,
    IReadOnlyList<string> Limitations,
    int RecaptureReplies = 0,
    int? TargetsCapturableAfterReply = null);

/// <summary>The settings a bounded engine search actually ran with.</summary>
public sealed record ZeroEngineSearchSettings(
    string SettingsId,
    int NodesBudget,
    int MultiPv = 1,
    int HashMb = 32,
    int Threads = 1)
{
    /// <summary>
    /// True only when the confirmation records exactly these search settings.
    /// Storing a settings id is not provenance; the values must match the
    /// configuration the verifier expected.
    /// </summary>
    public bool Matches(ZeroTacticalEngineConfirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        return string.Equals(confirmation.SettingsId, SettingsId, StringComparison.Ordinal) &&
            confirmation.NodesBudget == NodesBudget &&
            confirmation.MultiPv == MultiPv &&
            confirmation.HashMb == HashMb &&
            confirmation.Threads == Threads;
    }

    /// <summary>Name each mismatched setting for an auditable rejection.</summary>
    public IReadOnlyList<string> Mismatches(ZeroTacticalEngineConfirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        var errors = new List<string>();
        if (!string.Equals(confirmation.SettingsId, SettingsId, StringComparison.Ordinal))
        {
            errors.Add($"settings_id:{confirmation.SettingsId}");
        }

        if (confirmation.NodesBudget != NodesBudget)
        {
            errors.Add($"nodes:{confirmation.NodesBudget}");
        }

        if (confirmation.MultiPv != MultiPv) errors.Add($"multipv:{confirmation.MultiPv}");
        if (confirmation.HashMb != HashMb) errors.Add($"hash:{confirmation.HashMb}");
        if (confirmation.Threads != Threads) errors.Add($"threads:{confirmation.Threads}");
        return errors;
    }
}

/// <summary>
/// One bounded engine search bound to the request, game generation, exact FEN and
/// search settings that produced it. A score with a UCI <c>lowerbound</c> or
/// <c>upperbound</c> is retained as a bound and is never treated as exact.
/// </summary>
public sealed record ZeroTacticalEngineConfirmation(
    string RequestId,
    int Generation,
    string EngineName,
    string Fen,
    string BestMove,
    bool BestMoveLegal,
    int Depth,
    long Nodes,
    int NodesBudget,
    string SettingsId,
    int MultiPv,
    int HashMb,
    int Threads,
    ZeroTacticalEngineScoreKind ScoreKind,
    int ScoreValue,
    int? ScoreCentipawns,
    int? MateIn,
    UciScoreBound Bound,
    IReadOnlyList<string> Limitations)
{
    /// <summary>Only an unbounded cp or mate score is exact.</summary>
    public bool ExactScore => Bound == UciScoreBound.None;

    /// <summary>True only when the search is exact and its move is referee-legal.</summary>
    public bool ConfirmsBestMove => ExactScore && BestMoveLegal;

    /// <summary>
    /// Build provenance for one engine search. Returns null when there is no
    /// usable score, no best move, or the search belongs to a different FEN.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A required setting is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A numeric setting is invalid.</exception>
    public static ZeroTacticalEngineConfirmation? Build(
        UciAnalysis analysis,
        string requestId,
        int generation,
        string fen,
        string? expectedFen,
        IReadOnlyCollection<string> legalMoves,
        ZeroEngineSearchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(legalMoves);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fen);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.SettingsId);
        if (generation < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(generation), generation, "generation must be >= 0");
        }

        if (settings.NodesBudget <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings), settings.NodesBudget, "nodes_budget must be positive");
        }

        if (settings.MultiPv <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings), settings.MultiPv, "multi_pv must be positive");
        }

        if (settings.HashMb < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings), settings.HashMb, "hash_mb must be >= 0");
        }

        if (settings.Threads <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings), settings.Threads, "threads must be positive");
        }

        if (expectedFen is not null &&
            !string.Equals(fen, expectedFen, StringComparison.Ordinal))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(analysis.BestMove))
        {
            return null;
        }

        var scoreKind = analysis.MateIn is not null
            ? ZeroTacticalEngineScoreKind.Mate
            : analysis.ScoreCentipawns is not null
                ? ZeroTacticalEngineScoreKind.Centipawns
                : (ZeroTacticalEngineScoreKind?)null;
        if (scoreKind is null)
        {
            return null;
        }

        var bestMoveLegal = legalMoves.Contains(
            analysis.BestMove,
            StringComparer.OrdinalIgnoreCase);
        var limitations = new List<string>
        {
            "fixed-node-search",
            "engine-score-is-not-a-game-theoretic-proof",
        };
        if (analysis.ScoreBound != UciScoreBound.None)
        {
            limitations.Add("score-is-a-bound-not-exact");
        }

        if (!bestMoveLegal)
        {
            limitations.Add("bestmove-not-in-referee-legal-list");
        }

        return new ZeroTacticalEngineConfirmation(
            requestId,
            generation,
            string.IsNullOrWhiteSpace(analysis.EngineName) ? "Stockfish" : analysis.EngineName,
            fen,
            analysis.BestMove,
            bestMoveLegal,
            analysis.Depth,
            analysis.Nodes,
            settings.NodesBudget,
            settings.SettingsId,
            settings.MultiPv,
            settings.HashMb,
            settings.Threads,
            scoreKind.Value,
            scoreKind == ZeroTacticalEngineScoreKind.Mate
                ? analysis.MateIn!.Value
                : analysis.ScoreCentipawns!.Value,
            analysis.ScoreCentipawns,
            analysis.MateIn,
            analysis.ScoreBound,
            limitations);
    }
}
