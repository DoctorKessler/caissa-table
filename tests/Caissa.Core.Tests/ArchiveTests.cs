using Caissa.Core.Archive;
using Caissa.Core.Chess;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ArchiveTests
{
    [Fact]
    public void Save_writes_pgn_and_metadata_sidecar()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"caissa-archive-{Guid.NewGuid():N}");
        try
        {
            var metadata = new MatchMetadata(
                "caissa/match/v1",
                "match-test-1",
                "2026-11-23T12:00:00Z",
                "0.1.0",
                "local-player",
                "caissa-100",
                1988,
                70,
                100,
                "caissa-2.0",
                GameSession.StartFen,
                "opponent fixed-node; player untimed",
                "0-1",
                "checkmate",
                new string('a', 64));

            var (pgnPath, jsonPath) = MatchArchive.Save(
                directory,
                "match-test-1",
                "1. f3 e5 2. g4 Qh4# 0-1",
                metadata);

            Assert.True(File.Exists(pgnPath));
            Assert.True(File.Exists(jsonPath));
            Assert.Contains("Qh4#", File.ReadAllText(pgnPath));

            var json = File.ReadAllText(jsonPath);
            Assert.Contains("\"match_id\": \"match-test-1\"", json);
            Assert.Contains("\"opponent_rating\": 1988", json);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
