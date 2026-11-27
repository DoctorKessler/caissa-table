using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Caissa.Core.Chess;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame;

/// <summary>
/// Phase 5 deterministic observation and assessment integration. The referee
/// supplies FEN/legal moves; this file only converts them to scoped evidence.
/// </summary>
public partial class GameRoot
{
    private void CapturePlayerMoveStart()
    {
        if (_session is null)
        {
            return;
        }

        _fenBeforePlayerMove = _session.Fen;
        _preMoveLegalMoves = _session.LegalUciMoves.ToArray();
        var exposed = _assistanceJournal?.AssistanceFor(_matchId, _session.Ply) ??
            ZeroAssistanceLevel.None;
        _playerMoveAssistanceLevel = (int)exposed > (int)_activeAssistanceLevel
            ? exposed
            : _activeAssistanceLevel;
        _analysisBeforePlayerMove = _lastStockfishAnalysis is { } analysis &&
            analysis.PositionVersion == _session.Ply
            ? analysis
            : null;
    }

    /// <summary>Build current geometry observations and add player-move evidence.</summary>
    private void RecordBoardObservations(bool playerMove, MoveOutcome move)
    {
        if (_assessmentTracker is null || _session is null)
        {
            return;
        }

        var actor = playerMove ? ZeroObservationActor.Player : ZeroObservationActor.Opponent;
        var observations = ZeroObservationEngine.Observe(new ZeroObservationInput(
            _matchId,
            _session.Ply,
            _session.Ply,
            _session.Fen,
            _playerIsWhite ? ChessSide.White : ChessSide.Black,
            playerMove ? _fenBeforePlayerMove : null,
            move.Uci,
            move.San,
            _session.LegalUciMoves.ToArray(),
            actor,
            playerMove && _playerMoveAssistanceLevel != ZeroAssistanceLevel.None,
            _session.InCheck(_playerIsWhite),
            playerMove ? _playerMoveAssistanceLevel : ZeroAssistanceLevel.None));
        _currentObservations = WithEngineConfirmation(observations);
        foreach (var observation in _currentObservations)
        {
            _assessmentTracker.Record(observation);
        }
    }

    /// <summary>Build observations without recording them, used for a fresh snapshot.</summary>
    private IReadOnlyList<ZeroObservation> CurrentObservations()
    {
        if (_session is null)
        {
            return Array.Empty<ZeroObservation>();
        }

        if (_currentObservations.Count > 0 &&
            _currentObservations.All(item =>
                item.SessionId == _matchId &&
                item.BoardRevision == _session.Ply))
        {
            return WithEngineConfirmation(_currentObservations);
        }

        var observations = ZeroObservationEngine.Observe(new ZeroObservationInput(
            _matchId,
            _session.Ply,
            _session.Ply,
            _session.Fen,
            _playerIsWhite ? ChessSide.White : ChessSide.Black,
            null,
            _lastPlayerMove?.Uci,
            _lastPlayerMove?.San,
            _session.LegalUciMoves.ToArray(),
            ZeroObservationActor.Position,
            false,
            _session.InCheck(_playerIsWhite),
            ZeroAssistanceLevel.None));
        _currentObservations = WithEngineConfirmation(observations);
        return _currentObservations;
    }

    /// <summary>
    /// Attach an engine confirmation only to observations for its exact FEN. The
    /// FEN check keeps a completion from a superseded search off the current board.
    /// </summary>
    private IReadOnlyList<ZeroObservation> WithEngineConfirmation(
        IReadOnlyList<ZeroObservation> observations)
    {
        if (_lastTacticalConfirmation is not { } confirmation)
        {
            return observations;
        }

        return observations
            .Select(observation => observation.Tactical is { } tactical
                ? observation with
                {
                    Tactical = tactical.WithEngine(
                        confirmation,
                        expectedGeneration: _generation,
                        expectedSettings: ExpectedTacticalSearchSettings),
                }
                : observation)
            .ToArray();
    }

    /// <summary>Compare the before/after searches and record one move-quality observation.</summary>
    private void RecordMoveQuality(MoveOutcome move, ZeroAnalysisFacts after)
    {
        if (_assessmentTracker is null || _analysisBeforePlayerMove is not { } before)
        {
            return;
        }

        var best = before.Candidates.FirstOrDefault()?.PvUci.FirstOrDefault();
        var quality = ZeroMoveQualityClassifier.Classify(
            before,
            after,
            move.Uci,
            best);
        var input = new ZeroObservationInput(
            _matchId,
            _session.Ply,
            _session.Ply,
            _session.Fen,
            _playerIsWhite ? ChessSide.White : ChessSide.Black,
            _fenBeforePlayerMove,
            move.Uci,
            move.San,
            _session.LegalUciMoves.ToArray(),
            ZeroObservationActor.Player,
            _playerMoveAssistanceLevel != ZeroAssistanceLevel.None,
            _session.InCheck(_playerIsWhite),
            _playerMoveAssistanceLevel);
        var observation = ZeroMoveQualityClassifier.ToObservation(
            quality,
            input,
            move.Uci,
            move.San,
            _playerIsWhite ? ChessSide.White : ChessSide.Black,
            after: after);
        if (_assessmentTracker.Record(observation))
        {
            _currentObservations = _currentObservations
                .Where(item => item.ObservationId != observation.ObservationId)
                .Append(observation)
                .ToArray();
        }

        // Only a verified, meaningful quality error activates a reaction. Good
        // moves stay silent; the authored registry owns cooldowns and priorities.
        if (quality.Comparable &&
            (quality.Label is ZeroMoveQualityLabel.Inaccuracy or
                ZeroMoveQualityLabel.Mistake or
                ZeroMoveQualityLabel.Blunder or
                ZeroMoveQualityLabel.ParticularlyPoor) &&
            quality.EligibleReactionKeys.Count > 0)
        {
            _ = TryPlayMoveQualityReactionAsync(quality);
        }
    }

    private async Task TryPlayMoveQualityReactionAsync(ZeroMoveQualityResult quality)
    {
        if (_interactions is null || _finished)
        {
            return;
        }

        foreach (var key in quality.EligibleReactionKeys)
        {
            if (await TryPlayAuthoredReactionAsync(
                    key,
                    new[] { key },
                    new[] { $"move_quality={key}" }))
            {
                return;
            }
        }
    }

    private ZeroAssessmentSummary BuildPlayerAssessment() =>
        _assessmentTracker?.Build(_session?.Ply ?? 0) ??
        ZeroAssessmentBuilder.Build(
            _matchId,
            _session?.Ply ?? 0,
            Array.Empty<ZeroObservation>());

    private static ZeroAssistanceLevel AssistanceFor(CaissaGame.Interaction.CharacterQuestionKind kind) =>
        kind switch
        {
            CaissaGame.Interaction.CharacterQuestionKind.Hint =>
                ZeroAssistanceLevel.RecommendedMove,
            CaissaGame.Interaction.CharacterQuestionKind.Evaluation or
                CaissaGame.Interaction.CharacterQuestionKind.Tactics =>
                ZeroAssistanceLevel.TacticalExplanation,
            CaissaGame.Interaction.CharacterQuestionKind.LastMove =>
                ZeroAssistanceLevel.TacticalExplanation,
            _ => ZeroAssistanceLevel.None,
        };
}
