using Caissa.Core.Zero;
using Xunit;
using System.Net;
using System.Text;

namespace Caissa.Core.Tests;

public sealed class ZeroSemanticMemoryIndexTests
{
    [Fact]
    public async Task PersistsVectorsAndFindsAnOlderParaphrasedStatement()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-semantic-{Guid.NewGuid():N}.json");
        try
        {
            var turns = new[] { new ZeroConversationTurn("old", "Batman is my favorite hero", null),
                new ZeroConversationTurn("new", "I like coffee", null) };
            var index = new ZeroSemanticMemoryIndex(path, "test-model-v1");
            await index.UpdateAsync(turns, (texts, _) => Task.FromResult<IReadOnlyList<float[]>>(
                texts.Select(t => t.Contains("Batman") ? new float[] { 1, 0 } : new float[] { 0, 1 }).ToArray()));
            var reopened = new ZeroSemanticMemoryIndex(path, "test-model-v1");
            Assert.Equal("old", reopened.Search(new float[] { .9f, .1f }, turns)[0].GameId);
            var calls = 0;
            await reopened.UpdateAsync(turns, (_, _) => { calls++; throw new Exception("Vectors should have been cached"); });
            Assert.Equal(0, calls);
            var differentModel = new ZeroSemanticMemoryIndex(path, "test-model-v2");
            Assert.Empty(differentModel.Search(new float[] { 1, 0 }, turns));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RejectsMalformedEmbeddingsWithoutReplacingExistingCache()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-semantic-{Guid.NewGuid():N}.json");
        try
        {
            var index = new ZeroSemanticMemoryIndex(path, "test");
            var first = new[] { new ZeroConversationTurn("one", "first", null) };
            await index.UpdateAsync(first, (_, _) => Task.FromResult<IReadOnlyList<float[]>>(new[] { new float[] { 1, 0 } }));
            var original = await File.ReadAllTextAsync(path);
            var second = new[] { new ZeroConversationTurn("two", "second", null) };
            await Assert.ThrowsAsync<InvalidDataException>(() => index.UpdateAsync(second,
                (_, _) => Task.FromResult<IReadOnlyList<float[]>>(new[] { new float[] { float.NaN, 0 } })));
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ClientReturnsVectorsInInputOrderAndRejectsNonLocalEndpoint()
    {
        using var http = new HttpClient(new StubHandler());
        Assert.Throws<ArgumentException>(() => new ZeroEmbeddingClient(new Uri("https://example.com"), http));
        var client = new ZeroEmbeddingClient(new Uri("http://127.0.0.1:18082"), http);
        var vectors = await client.EmbedAsync(new[] { "first", "second" });
        Assert.Equal(new float[] { 1, 0 }, vectors[0]);
        Assert.Equal(new float[] { 0, 1 }, vectors[1]);
    }

    [Fact]
    public void ArchiveLoaderIncludesEntriesOlderThanTheLexicalWindow()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-archive-{Guid.NewGuid():N}.jsonl");
        try
        {
            var index = new ZeroConversationIndex(path);
            index.Append(new ZeroConversationTurn("old", "Batman is my favorite hero", null));
            using (var writer = File.AppendText(path))
                for (var i = 0; i < 5001; i++) writer.WriteLine("{\"GameId\":\"new\",\"PlayerText\":\"I played chess\",\"ZeroReply\":null}");
            Assert.DoesNotContain(new ZeroConversationIndex(path).Candidates("Which DC character do I like?"), t => t.GameId == "old");
            Assert.Contains(ZeroConversationIndex.LoadAll(path), t => t.GameId == "old");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task LiveEmbeddingServiceCanBuildAndReloadAnIndexWhenConfigured()
    {
        var url = Environment.GetEnvironmentVariable("CAISSA_TEST_EMBEDDING_URL");
        if (string.IsNullOrWhiteSpace(url)) return;
        var path = Path.Combine(Path.GetTempPath(), $"zero-live-semantic-{Guid.NewGuid():N}.json");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var client = new ZeroEmbeddingClient(new Uri(url), http);
            var turns = new[] { new ZeroConversationTurn("old", "Batman is my favorite hero", null) }
                .Concat(Enumerable.Range(0, 100).Select(i => new ZeroConversationTurn($"new-{i}", $"I moved a piece in game {i}", null))).ToArray();
            await new ZeroSemanticMemoryIndex(path, "live-model").UpdateAsync(turns, client.EmbedAsync);
            var query = await client.EmbedAsync(new[] { "Which DC character do I like?" });
            var result = new ZeroSemanticMemoryIndex(path, "live-model").Search(query[0], turns);
            Assert.Contains(result, turn => turn.GameId == "old");
        }
        finally { File.Delete(path); }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/v1/embeddings", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"data\":[{\"index\":1,\"embedding\":[0,1]},{\"index\":0,\"embedding\":[1,0]}]}", Encoding.UTF8, "application/json") });
        }
    }
}
