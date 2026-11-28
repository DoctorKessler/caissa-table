using System;
using System.Reflection;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Speech;
using Caissa.Core.Zero;
using System.IO;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>Headless checks for journal discovery, linking and page navigation without a player save.</summary>
public partial class JournalSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            var host = new GameRoot();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            void Set(string name, object value) => typeof(GameRoot).GetField(name, flags)!.SetValue(host, value);
            object? Call(string name, params object[] args) => typeof(GameRoot).GetMethod(name, flags)!.Invoke(host, args);
            Set("_journalLoaded", true);
            var surface = new Control { Size = new Vector2(1280, 720) }; AddChild(surface);
            Call("BuildJournal", surface);
            var journal = (ZeroJournal)typeof(GameRoot).GetField("_journal", flags)!.GetValue(host)!;
            var scratch = Path.Combine(Path.GetTempPath(), "caissa-journal-smoke-" + Guid.NewGuid().ToString("N") + ".json");
            var store = new ZeroJournalStore(scratch, "smoke-profile");
            Set("_journalStore", store);
            Set("_matchId", "smoke-game");
            var log = new RichTextLabel { BbcodeEnabled = true }; Set("_zeroLog", log); surface.AddChild(log);
            Call("AppendZeroLine", "Zero", "En passant is a pawn capture.");
            if (journal.Entries.Count != 0)
                throw new InvalidOperationException("An unverified quote unlocked a page.");
            CharacterInteractionResult Result(bool completed) => new(
                "smoke-interaction", "smoke-game", DialogueTrigger.AuthoredReaction, CharacterQuestionKind.None,
                completed ? InteractionPhase.Completed : InteractionPhase.Cancelled, completed, null, null,
                "En passant", null, "authored", "silent", 0, 0, 0, 0, 0, 0,
                "lesson:rule.en_passant:en-passant.intro");
            Call("RecordJournalDelivery", Result(false));
            if (journal.Entries.Count != 0 || store.Receipts.Count != 0)
                throw new InvalidOperationException("An interrupted line unlocked a page.");
            Call("RecordJournalDelivery", Result(true));
            if (journal.Entries.Count != 2 || store.Receipts.Count != 1 || !log.GetParsedText().Contains("Journal updated: En passant"))
                throw new InvalidOperationException("Completed delivery did not create a journal link and receipt.");
            Call("RecordJournalDelivery", Result(true));
            if (store.Receipts.Count != 1) throw new InvalidOperationException("Repeated delivery duplicated the receipt.");
            if (new ZeroJournalStore(scratch, "smoke-profile").Receipts.Count != 1)
                throw new InvalidOperationException("Journal receipt did not survive reload.");
            File.Delete(scratch);
            Call("OpenJournalEntry", "en-passant");
            var panel = (Control)typeof(GameRoot).GetField("_journalPanel", flags)!.GetValue(host)!;
            var board = (JournalIllustration)typeof(GameRoot).GetField("_journalBoard", flags)!.GetValue(host)!;
            if (!panel.Visible || !board.Visible || board.Topic != "en-passant") throw new InvalidOperationException("Journal entry did not open its example.");
            board.EmitSignal(Control.SignalName.MouseEntered); board._Process(1.3); board.EmitSignal(Control.SignalName.MouseExited);
            if (surface.FindChild("Journal", true, false) is null) throw new InvalidOperationException("Journal panel is absent.");
            var handler = new VoiceFixture();
            using var speech = new TtsClient("http://localhost", new System.Net.Http.HttpClient(handler));
            Set("_tts", speech);
            var audio = (AudioStreamPlayer)typeof(GameRoot).GetField("_journalAudio", flags)!.GetValue(host)!;
            audio.Reparent(surface);
            var narration = (Task)Call("ReadJournalEntryAsync")!;
            if (await Task.WhenAny(narration, Task.Delay(10000)) != narration) throw new InvalidOperationException("Journal speech timed out.");
            await narration;
            if (handler.Spoken < 1) throw new InvalidOperationException("Journal speech did not request the reviewed entry.");
            var capture = System.Environment.GetEnvironmentVariable("CAISSA_JOURNAL_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture))
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (GetViewport().GetTexture().GetImage().SavePng(capture) != Error.Ok) throw new InvalidOperationException("Could not save journal capture.");
            }
            host.Free(); surface.QueueFree();
            GD.Print("journal-smoke: PASS trusted delivery, interruption, persistence, page navigation and simulated speech");
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr($"journal-smoke: FAIL {error}"); GetTree().Quit(1); }
    }

    private sealed class VoiceFixture : HttpMessageHandler
    {
        public int Spoken { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/health")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ready\":true}") });
            Spoken++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PrerecordedVoiceProvider.ToneWav(.2)) });
        }
    }
}
