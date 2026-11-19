using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ConversationTests
{
    /// <summary>A turn of exactly <paramref name="chars"/> characters (even), labelled with <paramref name="i"/>.</summary>
    private static ConversationTurn Turn(int i, int chars = 1000) =>
        new($"Q{i}".PadRight(chars / 2, 'q'), $"A{i}".PadRight(chars / 2, 'a'));

    [Fact]
    public void Window_keeps_the_latest_whole_turns_oldest_first()
    {
        ConversationTurn[] turns = [Turn(1), Turn(2), Turn(3)];
        Assert.Equal([turns[1], turns[2]], Conversation.Window(turns, 2500));
        Assert.Equal(turns, Conversation.Window(turns, 3000));
    }

    [Fact]
    public void Long_conversation_is_cut_to_the_cap()
    {
        var turns = Enumerable.Range(1, 20).Select(i => Turn(i)).ToList(); // 20,000 characters
        var window = Conversation.Window(turns, 8000);
        Assert.Equal(8, window.Count);
        Assert.Equal(turns.Skip(12), window);
        Assert.True(window.Sum(t => t.Length) <= 8000);
    }

    [Fact]
    public void Latest_turn_larger_than_the_cap_is_left_out()
    {
        ConversationTurn[] turns = [Turn(1, 100), Turn(2, 9000)];
        Assert.Empty(Conversation.Window(turns, 8000));
    }

    [Fact]
    public void Zero_cap_gives_no_turns() => Assert.Empty(Conversation.Window([Turn(1, 10)], 0));

    [Fact]
    public void Clear_empties_and_changes_the_generation()
    {
        var c = new Conversation();
        c.Add(Turn(1));
        var generation = c.Generation;
        c.Clear();
        Assert.Equal(0, c.Count);
        Assert.NotEqual(generation, c.Generation);
    }
}
