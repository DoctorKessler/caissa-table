using System.IO.Compression;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class PrologueHandoffTests
{
    [Fact]
    public void Export_contains_history_and_note_preserves_existing_desktop_files_and_reuses_receipt()
    {
        var root = Path.Combine(Path.GetTempPath(), $"caissa-handoff-{Guid.NewGuid():N}");
        var desktop = Path.Combine(root, "desktop");
        var matches = Path.Combine(root, "matches");
        Directory.CreateDirectory(desktop);
        Directory.CreateDirectory(matches);
        try
        {
            for (var i = 0; i < 30; i++)
            {
                File.WriteAllText(Path.Combine(matches, $"game-{i:D2}.pgn"), $"game {i}");
                File.WriteAllText(Path.Combine(matches, $"game-{i:D2}.json"), "{}");
            }
            var conversation = Path.Combine(root, "conversation.jsonl");
            var transcript = Path.Combine(root, "transcript.jsonl");
            var training = Path.Combine(root, "training.json");
            var receipt = Path.Combine(root, "zero", "handoff.json");
            File.WriteAllText(conversation, "player conversation");
            File.WriteAllText(transcript, "displayed dialogue");
            File.WriteAllText(training, "training progress");
            var existing = Path.Combine(desktop, "LOVE YOU UNCLE RAD!.zip");
            File.WriteAllText(existing, "do not overwrite");
            var result = PrologueHandoff.Export(desktop, matches, conversation, transcript, training, receipt);
            Assert.Equal("LOVE YOU UNCLE RAD! (2).zip", Path.GetFileName(result));
            Assert.Equal("do not overwrite", File.ReadAllText(existing));
            Assert.Equal(result, PrologueHandoff.Export(desktop, matches, conversation, transcript, training, receipt));
            using var zip = ZipFile.OpenRead(result);
            Assert.Equal(64, zip.Entries.Count);
            using var reader = new StreamReader(zip.GetEntry("READ ME FIRST.txt")!.Open());
            var note = reader.ReadToEnd();
            Assert.Contains("send this entire ZIP file to Coty", note);
            Assert.Contains("Love you, Uncle Rad!", note);
            Assert.NotNull(zip.GetEntry("conversation/conversation-index.jsonl"));
            Assert.NotNull(zip.GetEntry("conversation/dialogue-transcript.jsonl"));
            Assert.NotNull(zip.GetEntry("matches/game-29.pgn"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Incomplete_match_history_does_not_create_a_handoff()
    {
        var root = Path.Combine(Path.GetTempPath(), $"caissa-incomplete-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var match = Path.Combine(root, "matches");
            Directory.CreateDirectory(match);
            var training = Path.Combine(root, "training.json");
            File.WriteAllText(training, "{}");
            Assert.Throws<InvalidDataException>(() => PrologueHandoff.Export(root, match,
                Path.Combine(root, "conversation"), Path.Combine(root, "transcript"), training, Path.Combine(root, "receipt")));
            Assert.False(File.Exists(Path.Combine(root, "LOVE YOU UNCLE RAD!.zip")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Reset_backs_up_only_named_data_and_rejects_overlapping_paths()
    {
        var root = Path.Combine(Path.GetTempPath(), $"caissa-reset-{Guid.NewGuid():N}");
        var save = Path.Combine(root, "zero");
        Directory.CreateDirectory(save);
        try
        {
            File.WriteAllText(Path.Combine(save, "training.json"), "old progress");
            var archive = Path.Combine(root, "matches.pgn");
            File.WriteAllText(archive, "old match");
            Assert.False(PrologueReset.IsAuthorized("wrong password"));
            Assert.Throws<ArgumentException>(() => PrologueReset.BackupAndReset(new[] { save }, Path.Combine(save, "backup")));
            var backup = PrologueReset.BackupAndReset(new[] { save, archive }, Path.Combine(root, "backups"));
            Assert.False(Directory.Exists(save));
            Assert.False(File.Exists(archive));
            Assert.Equal("old progress", File.ReadAllText(Path.Combine(backup, "00-zero", "training.json")));
            Assert.Equal("old match", File.ReadAllText(Path.Combine(backup, "01-matches.pgn")));
            Assert.True(File.Exists(Path.Combine(backup, "backup-manifest.json")));
        }
        finally { Directory.Delete(root, true); }
    }
}
