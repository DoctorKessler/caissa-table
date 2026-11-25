using Caissa.Core.Dialogue;
using System.Net;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class DialogueTests
{
    [Fact]
    public void Sanitise_keeps_approved_tags_and_drops_roleplay_markup()
    {
        var text = DialogueClient.Sanitise("  **Well played.** [chuckle] *[evil laugh]*  ");
        Assert.Equal("Well played. [chuckle]", text);
    }

    [Theory]
    [InlineData("My rating is 2549.")]
    [InlineData("Your ELO is 2549.")]
    [InlineData("Ratings are for mortals.")]
    public void Sanitise_rejects_rating_reveals(string text)
    {
        Assert.Null(DialogueClient.Sanitise(text));
    }

    [Fact]
    public void Sanitise_rejects_empty_lines()
    {
        Assert.Null(DialogueClient.Sanitise("   "));
        Assert.Null(DialogueClient.Sanitise(null));
    }

    [Theory]
    [InlineData("The development of your pieces is below par.")]
    [InlineData("You are rated below me, but not by much.")]
    [InlineData("A telomere is not a chess piece.")]
    public void Sanitise_allows_innocent_words_containing_elo(string text)
    {
        Assert.Equal(text, DialogueClient.Sanitise(text));
    }

    [Fact]
    public async Task Offline_llm_returns_a_fact_safe_fallback()
    {
        using var client = new DialogueClient(
            new LlmOptions("http://127.0.0.1:1", "none", TimeoutSeconds: 2));
        var facts = new DialogueFacts(
            "The Spider", "quiet", "middlegame",
            "Nf3", "Nf6", null, 0, false, false, null, null, 4);

        var line = await client.GenerateAsync(facts);

        Assert.False(line.FromModel);
        Assert.False(string.IsNullOrWhiteSpace(line.Speech));
        Assert.Equal("llm-offline", line.Source);
        Assert.DoesNotContain("rating", line.Speech, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Readiness_rejects_an_arbitrary_http_200_without_llama_health_status()
    {
        using var client = new DialogueClient(
            new LlmOptions("http://127.0.0.1:8080", "none"),
            new HttpClient(new StubHttpMessageHandler("not llama.cpp")));

        Assert.False(await client.IsReadyAsync());
    }

    private sealed class StubHttpMessageHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            });
    }
}
