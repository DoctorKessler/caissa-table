using System;
using System.Collections.Generic;
using System.IO;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame;

public partial class GameRoot
{
    private Control? _prologueLock;
    private Label? _handoffStatus;
    private LineEdit? _resetPassword;
    private string? _handoffPath;
    private bool _suppressPersistenceOnExit;
    private bool _restoringConversation;
    private bool _transcriptFailure;

    private string StoryDataDirectory => OS.HasFeature("editor")
        ? Path.Combine(EngineLocator.RepositoryRoot, "data", "zero")
        : ProjectSettings.GlobalizePath("user://zero");

    private bool HasPrologueLockMarker() =>
        (_activeMatchSaveAvailable || _activeMatchLoadError is not null) &&
        File.Exists(Path.Combine(StoryDataDirectory, "prologue.lock"));

    private void PersistPrologueLockMarker()
    {
        if (!_activeMatchSaveAvailable) return;
        var path = Path.Combine(StoryDataDirectory, "prologue.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, "caissa/prologue-lock/v1\n");
        File.Move(temp, path, true);
    }

    private void RecordTranscript(string speaker, string text)
    {
        if (_session is null || !_activeMatchSaveAvailable || _restoringConversation || _suppressPersistenceOnExit) return;
        try
        {
            var path = ProjectSettings.GlobalizePath("user://zero/dialogue-transcript.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var row = System.Text.Json.JsonSerializer.Serialize(new
            {
                game_id = _matchId, speaker, text, recorded_at_utc = DateTimeOffset.UtcNow.ToString("O"),
            });
            using var stream = new FileStream(path, FileMode.OpenOrCreate, System.IO.FileAccess.ReadWrite, FileShare.Read);
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                if (stream.ReadByte() != '\n') { stream.Seek(0, SeekOrigin.End); stream.WriteByte((byte)'\n'); }
            }
            stream.Seek(0, SeekOrigin.End);
            using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
            writer.WriteLine(row);
        }
        catch (Exception error)
        {
            if (!_transcriptFailure) GD.PushWarning($"Could not save conversation transcript: {error.Message}");
            _transcriptFailure = true;
            try
            {
                var marker = ProjectSettings.GlobalizePath("user://zero/transcript-incomplete.flag");
                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
                File.WriteAllText(marker, "Conversation transcript may be incomplete; inspect saved history before exporting.\n");
            }
            catch (Exception) { }
        }
    }

    private void ShowPrologueLock()
    {
        if (_prologueLock is not null) return;
        _prologueLock = new Control { Name = "PrologueLock", MouseFilter = MouseFilterEnum.Stop };
        _prologueLock.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_prologueLock);
        var shade = new ColorRect { Color = new Color(0.025f, 0.02f, 0.02f, 0.97f), MouseFilter = MouseFilterEnum.Stop };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _prologueLock.AddChild(shade);
        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _prologueLock.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(500, 0) };
        center.AddChild(panel);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 12);
        panel.AddChild(content);
        content.AddChild(Text("PROLOGUE COMPLETE", 22, Gold));
        var ending = Text(ZeroStoryBeats.PrologueEndText, 16, Ink);
        ending.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(ending);
        _handoffStatus = Text("Preparing your history file…", 13, Ink);
        _handoffStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(_handoffStatus);
        var retry = TextButton("Retry export", new Color("#704931"), new Color(Ink));
        retry.Name = "RetryHandoffExport";
        retry.Pressed += ExportPrologueHandoff;
        content.AddChild(retry);
        _resetPassword = new LineEdit { Name = "PrologueResetPassword", Secret = true, PlaceholderText = "Reset password", MaxLength = 128 };
        content.AddChild(_resetPassword);
        var reset = TextButton("Reset assessment", new Color("#2f2822"), new Color(Ink));
        reset.Name = "PrologueResetButton";
        reset.Pressed += ResetPrologue;
        content.AddChild(reset);
        _resetPassword.TextSubmitted += _ => ResetPrologue();
        ExportPrologueHandoff();
    }

    private void ExportPrologueHandoff()
    {
        if (_handoffStatus is null) return;
        try
        {
            if (_transcriptFailure || File.Exists(ProjectSettings.GlobalizePath("user://zero/transcript-incomplete.flag")))
                throw new IOException("The conversation transcript may be incomplete; inspect the saved history before exporting.");
            var desktop = OS.IsDebugBuild() ? System.Environment.GetEnvironmentVariable("CAISSA_HANDOFF_DESKTOP") : null;
            desktop = string.IsNullOrWhiteSpace(desktop) ? System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory) : desktop;
            var matches = OS.HasFeature("editor") ? Path.Combine(EngineLocator.RepositoryRoot, "data", "games") : ProjectSettings.GlobalizePath("user://matches");
            _handoffPath = PrologueHandoff.Export(desktop, matches,
                ProjectSettings.GlobalizePath("user://zero/conversation.jsonl"),
                ProjectSettings.GlobalizePath("user://zero/dialogue-transcript.jsonl"),
                Path.Combine(StoryDataDirectory, "training-state.json"), Path.Combine(StoryDataDirectory, "prologue-handoff.json"));
            _handoffStatus.Text = $"Saved: {_handoffPath}\nSend the entire ZIP file to Coty. It contains private conversation history.";
        }
        catch (Exception error)
        {
            _handoffPath = null;
            GD.PushWarning($"Prologue handoff export failed: {error.Message}");
            _handoffStatus.Text = "The history file could not be exported. Check your Desktop and saved match history, then choose Retry export.";
        }
    }

    private void ResetPrologue()
    {
        if (_resetPassword is null || _handoffStatus is null) return;
        var entered = _resetPassword.Text;
        _resetPassword.Clear();
        if (!PrologueReset.IsAuthorized(entered))
        {
            _handoffStatus.Text = "Incorrect password. The assessment remains locked.";
            return;
        }
        if (_ratingTask is { IsCompleted: false })
        {
            _handoffStatus.Text = "The final result is still being saved. Please try the reset again in a moment.";
            return;
        }
        try
        {
            _generation++;
            _interactions?.CancelAll("prologue-reset", pumpQueue: false);
            _semanticMemory?.Dispose();
            _semanticMemory = null;
            var user = ProjectSettings.GlobalizePath("user://");
            var paths = new List<string> { Path.Combine(user, "zero"), Path.Combine(user, "matches"),
                Path.Combine(user, "rating.sqlite3"), Path.Combine(user, "rating.sqlite3-wal"), Path.Combine(user, "rating.sqlite3-shm") };
            if (OS.HasFeature("editor"))
            {
                paths.Add(Path.Combine(EngineLocator.RepositoryRoot, "data", "zero"));
                paths.Add(Path.Combine(EngineLocator.RepositoryRoot, "data", "games"));
                paths.Add(EngineLocator.RatingDatabase);
                paths.Add(EngineLocator.RatingDatabase + "-wal");
                paths.Add(EngineLocator.RatingDatabase + "-shm");
            }
            var backup = PrologueReset.BackupAndReset(paths, Path.Combine(user, "prologue-backups"));
            GD.Print($"prologue reset: previous data backed up at {backup}");
            _suppressPersistenceOnExit = true;
            var error = GetTree().ReloadCurrentScene();
            if (error != Error.Ok) _handoffStatus.Text = "Backup completed. Please restart the game to begin again.";
        }
        catch (Exception error)
        {
            GD.PushWarning($"Prologue reset failed: {error.Message}");
            _handoffStatus.Text = "Reset could not finish. Your previous data was kept or backed up; check the log before retrying.";
        }
    }
}
