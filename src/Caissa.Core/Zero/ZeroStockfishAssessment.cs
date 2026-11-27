using Caissa.Core.Engines;

namespace Caissa.Core.Zero;

/// <summary>
/// Maps one UCI Stockfish result into the player-facing Zero analysis contract.
/// UCI reports a score from the side-to-move's perspective; this helper keeps the
/// raw score and perspective for provenance and also fills the normalized
/// <see cref="ZeroScore.PlayerCentipawns"/> or
/// <see cref="ZeroScore.MateInForPlayer"/> value. Mate scores are never converted
/// to centipawns.
/// </summary>
public static class ZeroStockfishAssessment
{
    /// <summary>
    /// Build the bounded analysis block for one position.
    /// </summary>
    /// <param name="analysis">Parsed UCI analysis from the separate engine process.</param>
    /// <param name="positionVersion">Exact ply/version the analysis belongs to.</param>
    /// <param name="whiteToMove">Side to move in the analyzed position.</param>
    /// <param name="playerIsWhite">The human player's colour.</param>
    /// <param name="elapsedMs">Measured analysis duration, for provenance.</param>
    /// <returns>
    /// Null when Stockfish supplied neither a centipawn nor a valid mate score; the
    /// caller should omit the analysis rather than invent one.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="analysis"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="positionVersion"/> or <paramref name="elapsedMs"/> is negative.
    /// </exception>
    public static ZeroAnalysisFacts? Build(
        UciAnalysis analysis,
        long positionVersion,
        bool whiteToMove,
        bool playerIsWhite,
        long elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        // A UCI lowerbound/upperbound is not an exact evaluation. Omit it from
        // the model-facing projection rather than present a bound as a score; the
        // tactical confirmation record retains the bound for provenance.
        if (analysis.ScoreBound != UciScoreBound.None)
        {
            return null;
        }

        if (positionVersion < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(positionVersion), positionVersion, "position_version must be >= 0");
        }

        if (elapsedMs < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(elapsedMs), elapsedMs, "elapsed_ms must be >= 0");
        }

        var sideToMove = whiteToMove ? ChessSide.White : ChessSide.Black;
        var playerSide = playerIsWhite ? ChessSide.White : ChessSide.Black;
        var playerToMove = sideToMove == playerSide;
        var playerCentipawns = analysis.ScoreCentipawns is { } cp
            ? (playerToMove ? cp : -cp)
            : (int?)null;
        var mateForPlayer = analysis.MateIn is { } mate && mate != 0
            ? (playerToMove ? mate : -mate)
            : (int?)null;
        var score = mateForPlayer is not null
            ? new ZeroScore(
                ScoreKind.Mate,
                analysis.MateIn!.Value,
                sideToMove,
                null,
                mateForPlayer)
            : playerCentipawns is not null
                ? new ZeroScore(
                    ScoreKind.Cp,
                    analysis.ScoreCentipawns!.Value,
                    sideToMove,
                    playerCentipawns,
                    null)
                : null;
        if (score is null)
        {
            return null;
        }

        var engineName = string.IsNullOrWhiteSpace(analysis.EngineName)
            ? "Stockfish"
            : analysis.EngineName;
        var candidates = analysis.PrincipalVariation.Count > 0
            ? new[]
            {
                new ZeroAnalysisCandidate(
                    1,
                    score,
                    analysis.PrincipalVariation,
                    Array.Empty<string>()),
            }
            : Array.Empty<ZeroAnalysisCandidate>();
        return new ZeroAnalysisFacts(
            engineName,
            analysis.EngineName,
            positionVersion,
            elapsedMs,
            analysis.Depth,
            analysis.Nodes,
            score,
            candidates,
            analysis.Depth >= 12 ? "normal" : "shallow",
            new[]
            {
                "Fixed-node Stockfish assessment; it is an estimate, not a forced line.",
            });
    }
}