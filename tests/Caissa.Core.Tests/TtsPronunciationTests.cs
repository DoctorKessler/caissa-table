using System.Net;
using System.Text.Json;
using Caissa.Core.Speech;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class TtsPronunciationTests
{
    [Theory]
    [InlineData("Coty is here.", "Cody is here.")]
    [InlineData("Coty's work", "Cody's work")]
    [InlineData("COTY, coty!", "Cody, Cody!")]
    [InlineData("Scoty and Cotyville", "Scoty and Cotyville")]
    public void RewritesOnlyTheSpokenName(string displayText, string expected) =>
        Assert.Equal(expected, TtsClient.PronunciationText(displayText));

    [Fact]
    public async Task SpeechRequestUsesPronunciationWithoutChangingCallerText()
    {
        var handler = new RecordingHandler();
        using var client = new TtsClient("http://127.0.0.1:8765", new HttpClient(handler));
        const string display = "Ask Coty about Coty's work.";
        await client.SynthesizeAsync(display, "sam");
        Assert.Equal("Ask Cody about Cody's work.", handler.Text);
        Assert.Equal("Ask Coty about Coty's work.", display);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? Text { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Text = json.RootElement.GetProperty("text").GetString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[45]) };
        }
    }
}
