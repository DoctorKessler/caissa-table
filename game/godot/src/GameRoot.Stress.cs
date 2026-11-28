using System;
using System.Linq;
using System.Threading.Tasks;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

/// <summary>
/// Development-only sustained-session harness. CAISSA_STRESS_SECONDS=300 plays
/// legal moves through the normal click path, asks periodic free-form questions
/// and restarts finished games. It is debug-gated and never shipped behavior.
/// </summary>
public partial class GameRoot
{
    private bool _stressStarted;

    private async Task MaybeRunStressAsync()
    {
        var configured = System.Environment.GetEnvironmentVariable("CAISSA_STRESS_SECONDS");
        if (_stressStarted ||
            !OS.IsDebugBuild() ||
            !int.TryParse(configured, out var seconds) ||
            seconds <= 0)
        {
            return;
        }

        _stressStarted = true;

        var deadline = (long)Time.GetTicksMsec() + (seconds * 1000L);
        var moves = 0;
        var questions = 0;
        var matches = 0;
        var startedAt = (long)Time.GetTicksMsec();
        try
        {
            while ((long)Time.GetTicksMsec() < deadline)
            {
                if (_session is null || _finished)
                {
                    StartNewGame();
                    await WaitForUi(
                        () => _interactions is { HasActive: false, QueueDepth: 0 },
                        15);
                    matches++;
                    continue;
                }

                if (_session.IsOver)
                {
                    await WaitForUi(
                        () => !_busy && _interactions is { HasActive: false, QueueDepth: 0 },
                        15);
                    StartNewGame();
                    await WaitForUi(
                        () => _interactions is { HasActive: false, QueueDepth: 0 },
                        15);
                    matches++;
                    continue;
                }

                if (_busy ||
                    _session.WhiteToMove != _playerIsWhite ||
                    _interactions is not { HasActive: false, QueueDepth: 0 })
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }

                var uci = _session.LegalUciMoves.FirstOrDefault(move => move.Length == 4);
                if (uci is null)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }

                var from = (uci[1] - '1') * 8 + (uci[0] - 'a');
                var to = (uci[3] - '1') * 8 + (uci[2] - 'a');
                OnSquarePressed(from);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                OnSquarePressed(to);
                moves++;
                await WaitForUi(() => !_busy, 20);

                if (moves % 3 == 0 &&
                    !_finished &&
                    !_session.IsOver &&
                    _interactions is { HasActive: false, QueueDepth: 0 })
                {
                    await SubmitZeroQuestionAsync(
                        CharacterQuestionKind.Freeform,
                        "What should I focus on now?", recordConversation: false);
                    questions++;
                }
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"stress: {error.Message}");
        }
        finally
        {
            _telemetry?.Report();
            GD.Print(
                $"stress: seconds={((long)Time.GetTicksMsec() - startedAt) / 1000.0:0.0} " +
                $"moves={moves} questions={questions} matches={matches} " +
                $"managed_mb={GC.GetTotalMemory(false) / 1048576.0:0.0} " +
                $"queue={_interactions?.QueueDepth ?? 0}");
            GetTree().Quit(0);
        }
    }
}
