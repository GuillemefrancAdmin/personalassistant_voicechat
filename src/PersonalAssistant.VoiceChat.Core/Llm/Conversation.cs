using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.Llm;

/// <summary>One completed exchange of a conversation: the transcribed question and the
/// answer as shown (one line, sound tags stripped).</summary>
public sealed record ConversationTurn(string User, string Assistant)
{
    [JsonIgnore]
    public int Length => User.Length + Assistant.Length;
}

/// <summary>The current conversation (Répondre mode with the Conversation option on). Kept
/// in memory only. <see cref="Generation"/> changes on <see cref="Clear"/>, so an answer that
/// was in flight when the conversation was started over is not recorded into the new one.</summary>
public sealed class Conversation
{
    private readonly List<ConversationTurn> _turns = [];

    public IReadOnlyList<ConversationTurn> Turns => _turns;
    public int Count => _turns.Count;
    public int Generation { get; private set; }

    public void Add(ConversationTurn turn) => _turns.Add(turn);

    public void Clear()
    {
        _turns.Clear();
        Generation++;
    }

    /// <summary>The latest whole turns whose total length fits in <paramref name="maxChars"/>,
    /// oldest first. A latest turn larger than the cap is left out; 0 gives no turns.</summary>
    public static IReadOnlyList<ConversationTurn> Window(IReadOnlyList<ConversationTurn> turns, int maxChars)
    {
        var start = turns.Count;
        var total = 0;
        while (start > 0 && total + turns[start - 1].Length <= maxChars)
        {
            total += turns[start - 1].Length;
            start--;
        }
        return start == turns.Count ? [] : turns.Skip(start).ToList();
    }
}
