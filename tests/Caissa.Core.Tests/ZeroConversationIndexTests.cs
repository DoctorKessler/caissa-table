using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroConversationIndexTests
{
    [Fact]
    public void Relevant_player_statements_survive_reload_without_promoting_answers_to_search_terms()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-conversation-{Guid.NewGuid():N}.jsonl");
        try
        {
            var index = new ZeroConversationIndex(path);
            index.Append(new ZeroConversationTurn("game-1", "I love punk music", "A good band can surprise you."));
            index.Append(new ZeroConversationTurn("game-2", "Michigan hockey is my favorite sport", "Let's talk."));
            var reopened = new ZeroConversationIndex(path);
            Assert.Equal("I love punk music", Assert.Single(reopened.Search("What punk music do I like?")).PlayerText);
            Assert.Equal("I love punk music", Assert.Single(reopened.Search("band")).PlayerText);
            Assert.Empty(reopened.Search("surprise"));
            Assert.Empty(reopened.Search("what did you say"));
            Assert.Single(reopened.Search("Michigan hockey"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Invalid_rows_are_ignored_and_search_is_bounded()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-conversation-{Guid.NewGuid():N}.jsonl");
        try
        {
            File.WriteAllText(path, "{bad json}\n");
            var index = new ZeroConversationIndex(path);
            for (var i = 0; i < 5; i++) index.Append(new ZeroConversationTurn($"game-{i}", $"punk topic {i}", null));
            Assert.Equal(3, index.Search("punk").Count);
            Assert.Equal("game-4", index.Search("punk")[0].GameId);
            Assert.Throws<ArgumentOutOfRangeException>(() => index.Search("punk", 4));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Append_after_a_truncated_row_preserves_the_next_complete_turn()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-conversation-{Guid.NewGuid():N}.jsonl");
        try
        {
            File.WriteAllText(path, "{\"PlayerText\":\"unfinished");
            var index = new ZeroConversationIndex(path);
            index.Append(new ZeroConversationTurn("game-1", "I enjoy punk music", null));
            var reopened = new ZeroConversationIndex(path);
            Assert.Equal("I enjoy punk music", Assert.Single(reopened.Search("punk")).PlayerText);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Candidates_include_recent_statements_even_without_shared_words()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-conversation-{Guid.NewGuid():N}.jsonl");
        try
        {
            var index = new ZeroConversationIndex(path);
            index.Append(new ZeroConversationTurn("game-1", "Batman is my favorite hero", null));
            Assert.Empty(index.Search("Which DC character do I like?"));
            Assert.Contains(index.Candidates("Which DC character do I like?"),
                turn => turn.PlayerText.Contains("Batman"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void A_saved_input_and_its_later_reply_are_recalled_as_one_turn()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zero-conversation-{Guid.NewGuid():N}.jsonl");
        try
        {
            var index = new ZeroConversationIndex(path);
            index.Append(new ZeroConversationTurn("game-1", "I like punk music", null));
            Assert.Single(index.Search("punk"));
            index.Append(new ZeroConversationTurn("game-1", "I like punk music", "Good to know."));
            Assert.Equal("Good to know.", Assert.Single(index.Search("punk")).ZeroReply);
            Assert.Single(index.Candidates("punk"));
            var restored = Assert.Single(new ZeroConversationIndex(path).RecentForGame("game-1"));
            Assert.Equal("Good to know.", restored.ZeroReply);
            Assert.Empty(index.RecentForGame("another-game"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
