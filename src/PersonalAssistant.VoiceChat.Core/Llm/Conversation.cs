using System.Text.Json.Serialization;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Llm;

/// <summary>One completed exchange of a conversation: the transcribed question and the
/// answer as shown (one line, sound tags stripped).</summary>
public sealed record ConversationTurn(string User, string Assistant)
{
    [JsonIgnore]
    public int Length => User.Length + Assistant.Length;
}

/// <summary>What an answer cut off by a newer question leaves in the conversation: the question and only the part of
/// the answer the user had heard, so the next question can refer to it (« non, attends… »).</summary>
public static class InterruptedTurn
{
    /// <summary>Ends the heard part of an answer that was cut off.</summary>
    public const string Marker = " … (interrompu)";

    /// <summary>The answer text to keep: what was <paramref name="played"/> of the answer (the texts of the chunks whose sound
    /// had started), tags and memory marks removed, ending with <see cref="Marker"/>. Null when nothing was heard (no turn
    /// of its own) or when all of <paramref name="shown"/> was (it was not cut off).</summary>
    public static string? Kept(string played, string shown)
    {
        var heard = Clean(played);
        if (heard.Length == 0) return null;
        var whole = Clean(shown);
        return whole.Length > 0 && heard.Length >= whole.Length ? null : heard + Marker;
    }

    private static string Clean(string text) =>
        TextNormalizer.OneLine(MemoryTags.Strip(SoundTags.StripForDisplay(text))).Trim();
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

    /// <summary>Replaces the turn at <paramref name="index"/> (an answer cut off while it was read aloud).
    /// False when there is no such turn.</summary>
    public bool Replace(int index, ConversationTurn turn)
    {
        if (index < 0 || index >= _turns.Count) return false;
        _turns[index] = turn;
        return true;
    }

    public void Clear()
    {
        _turns.Clear();
        Generation++;
    }

    /// <summary>The latest whole turns whose total length fits in <paramref name="maxChars"/>,
    /// oldest first. A latest turn larger than the cap is left out; 0 gives no turns.</summary>
    /// <summary>The user side of a turn made of a relance the assistant said on its own: it keeps the roles alternating.</summary>
    public const string SilenceMarker = "(silence)";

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
