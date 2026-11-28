using Caissa.Core.Chess;
using Caissa.Core.Zero;
using CaissaGame.Runtime;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroKnowledgeIntegrationTests
{
    [Theory]
    [InlineData("e4", "pawn moves to e4")]
    [InlineData("Nf3", "knight moves to f3")]
    [InlineData("Qxe6", "queen captures on e6")]
    [InlineData("bxa8=Q", "pawn from the b-file captures on a8 and promotes to a queen")]
    [InlineData("O-O+", "castles on the king's side, giving check")]
    public void ExplainsCommonAlgebraicNotation(string san, string expected) =>
        Assert.Equal(expected, PlainLanguageMove.Describe(san));

    [Fact]
    public void AnswersNotationQuestionsWithoutInventingPositionAdvice()
    {
        Assert.Equal("Nf3 means the knight moves to f3.", PlainLanguageMove.AnswerNotationQuestion("What does Nf3 mean?"));
        Assert.Equal("bxa8=Q means the pawn from the b-file captures on a8 and promotes to a queen.", PlainLanguageMove.AnswerNotationQuestion("Explain bxa8=Q"));
        Assert.Equal("O-O means the king castles on the king's side.", PlainLanguageMove.AnswerNotationQuestion("What does O-O mean?"));
        Assert.Null(PlainLanguageMove.AnswerNotationQuestion("What does Nf3 mean in this position?"));
        Assert.Null(PlainLanguageMove.AnswerNotationQuestion("What does ab3 mean?"));
        Assert.Null(PlainLanguageMove.AnswerNotationQuestion("What is on e4?"));
    }

    [Fact]
    public void OwnerSheetsAreSearchableByChessQuestion()
    {
        var root = FindRoot();
        var index = new ZeroChessKnowledgeIndex(Path.Combine(root, "lore", "zero", "chess-knowledge.json"));
        Assert.True(index.Passages.Count > 200);
        Assert.Contains(index.Search("How do I castle?"), p => p.Text.Contains("castling", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(index.Search("What is en passant?"), p => p.Text.Contains("en passant", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(index.Search("What does Nf3 mean?"), p => p.Text.Contains("Nf3", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BackgroundArchiveReadDoesNotBlockAnOpenConversationWriter()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-archive-share-{Guid.NewGuid():N}.jsonl");
        try
        {
            File.WriteAllText(path, "{\"GameId\":\"one\",\"PlayerText\":\"hello\",\"ZeroReply\":null}\n");
            using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
            Assert.Single(ZeroConversationIndex.LoadAll(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task LiveRuntimeBackfillsAndRecallsOldPlayerMemoryAndChessKnowledgeWhenEnabled()
    {
        if (Environment.GetEnvironmentVariable("CAISSA_TEST_SEMANTIC_RUNTIME") != "1") return;
        var root = FindRoot();
        var directory = Path.Combine(Path.GetTempPath(), $"caissa-semantic-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var archive = Path.Combine(directory, "conversation.jsonl");
            var conversation = new ZeroConversationIndex(archive);
            conversation.Append(new ZeroConversationTurn("old", "Batman is my favorite hero", null));
            for (var i = 0; i < 100; i++) conversation.Append(new ZeroConversationTurn($"new-{i}", $"I moved a piece in game {i}", null));
            var chess = new ZeroChessKnowledgeIndex(Path.Combine(root, "lore", "zero", "chess-knowledge.json"));
            var errors = new List<string>();
            using var runtime = new SemanticMemoryRuntime(archive, Path.Combine(directory, "cache.json"),
                Path.Combine(root, "models", "all-MiniLM-L6-v2-ggml-model-f16.gguf"),
                Path.Combine(root, "tools", "llama.cpp", "cpu", "llama-server.exe"), chess.Passages,
                message => { lock (errors) errors.Add(message); });
            ZeroSemanticRecall? player = null, lesson = null;
            for (var i = 0; i < 150; i++)
            {
                await Task.Delay(200);
                player = await runtime.RecallAsync("Which DC character do I like?", "current", CancellationToken.None);
                lesson = await runtime.RecallAsync("How does castling work?", "current", CancellationToken.None);
                if (player?.PlayerStatements.Any(t => t.GameId == "old") == true && lesson?.ChessPassages.Count > 0) break;
            }
            Assert.Contains(player?.PlayerStatements ?? Array.Empty<ZeroConversationTurn>(), t => t.GameId == "old");
            Assert.Contains(lesson?.ChessPassages ?? Array.Empty<ZeroChessKnowledgePassage>(), p => p.Text.Contains("castling", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(errors);
            conversation.Append(new ZeroConversationTurn("later", "My dog is named Pepper", null));
            runtime.QueueRefresh();
            ZeroSemanticRecall? newer = null;
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                newer = await runtime.RecallAsync("What do I call my pet?", "current", CancellationToken.None);
                if (newer?.PlayerStatements.Any(t => t.GameId == "later") == true) break;
            }
            Assert.Contains(newer?.PlayerStatements ?? Array.Empty<ZeroConversationTurn>(), t => t.GameId == "later");
            runtime.Dispose();
            using var reopened = new SemanticMemoryRuntime(archive, Path.Combine(directory, "cache.json"),
                Path.Combine(root, "models", "all-MiniLM-L6-v2-ggml-model-f16.gguf"),
                Path.Combine(root, "tools", "llama.cpp", "cpu", "llama-server.exe"), chess.Passages,
                message => { lock (errors) errors.Add(message); });
            ZeroSemanticRecall? restored = null;
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                restored = await reopened.RecallAsync("What do I call my pet?", "current", CancellationToken.None);
                if (restored?.PlayerStatements.Any(t => t.GameId == "later") == true) break;
            }
            Assert.Contains(restored?.PlayerStatements ?? Array.Empty<ZeroConversationTurn>(), t => t.GameId == "later");
            Assert.Empty(errors);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found");
    }
}
