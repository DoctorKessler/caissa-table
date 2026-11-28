using System;
using System.Reflection;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>Exercises real main and journal chat submissions with a disposable profile and Stockfish.</summary>
public partial class HintUiSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            var host = GD.Load<PackedScene>("res://scenes/Main.tscn").Instantiate<GameRoot>();
            AddChild(host);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            object? Field(string name) => typeof(GameRoot).GetField(name, flags)!.GetValue(host);
            void Set(string name, object value) => typeof(GameRoot).GetField(name, flags)!.SetValue(host, value);
            void Call(string name) => typeof(GameRoot).GetMethod(name, flags)!.Invoke(host, null);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var main = (LineEdit)Field("_zeroInput")!;
            var journal = (LineEdit)Field("_journalInput")!;
            var log = (RichTextLabel)Field("_zeroLog")!;
            var coordinator = (CharacterInteractionCoordinator)Field("_interactions")!;
            var completedHints = 0;
            coordinator.InteractionFinished += result =>
            {
                if (result.Trigger == DialogueTrigger.AssistanceRequest && result.Phase == InteractionPhase.Completed) completedHints++;
            };
            // Let the startup reaction finish so it cannot replace the hint offer.
            await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
            while (coordinator.HasActive || coordinator.QueueDepth > 0)
                await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            Set("_answerOriginOverride", ZeroAnswerOrigin.AutomatedAcceptance);
            main.Text = "can i have a hint?"; Call("OnZeroChatSubmitted");
            var deadline = Time.GetTicksMsec() + 45000UL;
            while (!log.GetParsedText().Contains("Would you like the specific move?", StringComparison.Ordinal) && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            if (!log.GetParsedText().Contains("Would you like the specific move?", StringComparison.Ordinal))
                throw new InvalidOperationException("Main chat did not receive a gentle hint: " + log.GetParsedText());
            while (completedHints < 1 && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            if (completedHints != 1) throw new InvalidOperationException("Main hint did not complete playback.");
            var session = (Caissa.Core.Chess.GameSession)Field("_session")!;
            if (session.Ply != 0) throw new InvalidOperationException("Hint changed the chess position.");
            Set("_answerOriginOverride", ZeroAnswerOrigin.AutomatedAcceptance);
            journal.Text = "yes please"; Call("SubmitJournalQuestion");
            while (completedHints < 2 && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            if (completedHints != 2 || !log.GetParsedText().Contains("yes please", StringComparison.Ordinal))
                throw new InvalidOperationException("Journal chat did not finish the move request: " + log.GetParsedText());
            var journalText = ((RichTextLabel)Field("_journalChat")!).GetParsedText();
            var afterQuestion = journalText.IndexOf("yes please", StringComparison.Ordinal);
            if (afterQuestion < 0 || !journalText[afterQuestion..].Contains("Zero: Consider ", StringComparison.Ordinal) ||
                !journalText[afterQuestion..].Contains("pawn", StringComparison.OrdinalIgnoreCase) && !journalText[afterQuestion..].Contains("knight", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Journal did not display the verified response: " + journalText);
            // Simulate an in-flight analysis and move the referee before it returns.
            typeof(GameRoot).GetField("_lastStockfishAnalysis", flags)!.SetValue(host, null);
            Set("_stockfishRefreshTask", new System.Threading.Tasks.TaskCompletionSource<bool>().Task);
            Set("_answerOriginOverride", ZeroAnswerOrigin.AutomatedAcceptance);
            main.Text = "any hints for me?"; Call("OnZeroChatSubmitted");
            session.ApplyUci("e2e4");
            while ((bool)Field("_zeroBusy")! && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            if ((bool)Field("_zeroBusy")! || completedHints != 2 ||
                !log.GetParsedText().Contains("If the board changed, ask again", StringComparison.Ordinal))
                throw new InvalidOperationException("A stale hint was not stopped after the board changed.");
            session.ApplyUci("e7e5");
            Set("_stockfishUnavailable", true);
            Set("_assistanceUsedThisGame", false);
            Set("_answerOriginOverride", ZeroAnswerOrigin.AutomatedAcceptance);
            journal.Text = "any tips for me?"; Call("SubmitJournalQuestion");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if ((bool)Field("_zeroBusy")! || (bool)Field("_assistanceUsedThisGame")! || completedHints != 2 ||
                !((RichTextLabel)Field("_journalChat")!).GetParsedText().Contains("check that Stockfish is available", StringComparison.Ordinal))
                throw new InvalidOperationException("Unavailable analysis did not produce an honest journal notice.");
            GD.Print("hint-ui-smoke: PASS typed hint, journal yes follow-up, Stockfish, stale search and unavailable analysis");
            host.QueueFree(); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr($"hint-ui-smoke: FAIL {error}"); GetTree().Quit(1); }
    }
}
