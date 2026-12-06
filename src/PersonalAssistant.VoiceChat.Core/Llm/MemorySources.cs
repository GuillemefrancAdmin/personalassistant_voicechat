using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Llm;

/// <summary>A long-term memory the proxy gave the model for an answer: its tag (« M1 ») and text.</summary>
public sealed record UsedMemory(string Tag, string Text);

/// <summary>A memory of an answer, with whether the answer cites it.</summary>
public sealed record CitedMemory(string Tag, string Text, bool Cited);

/// <summary>The Mem0 hook's headers on a LiteLLM response (see deploy/litellm/README.md).</summary>
public static class MemoryHeaders
{
    /// <summary>Request header asking for tagged memories and citations.</summary>
    public const string Cite = "X-Mem0-Cite";
    /// <summary>Request header naming the user's question (base64 of UTF-8): the proxy searches and stores memories
    /// with it instead of the last user message (the relay continuation's last one is an instruction to continue).</summary>
    public const string Query = "X-Mem0-Query";
    /// <summary>Request header asking the proxy to give memories but store nothing from the exchange.</summary>
    public const string Readonly = "X-Mem0-Readonly";
    /// <summary>Request header naming what the assistant had just said (base64 of UTF-8, at most <see cref="ContextMaxChars"/>
    /// characters): the proxy uses it as context only, to understand a short reply when it extracts facts, and never stores it.</summary>
    public const string Context = "X-Mem0-Context";
    /// <summary>Request header (« 1 ») asking the proxy for the user's whole profile with the answer, for a question about them.</summary>
    public const string Profile = "X-Mem0-Profile";
    /// <summary>Request header naming the person speaking (their voice profile id): the proxy keeps each person's memories
    /// in their own store. Not sent for the guest.</summary>
    public const string Speaker = "X-Mem0-Speaker";
    /// <summary>The <see cref="Speaker"/> value every unrecognised person shares: one common memory store, never the account
    /// owner's. Voice profile ids are 32 hex characters, so it cannot clash with one.</summary>
    public const string GuestSpeaker = "guest";
    /// <summary>Request header (« list », « add » or « delete ») asking the proxy to work on the speaker's memory store itself and answer
    /// with JSON, without calling a model (see deploy/litellm/README.md, Memory maintenance).</summary>
    public const string Maintain = "X-Mem0-Maintain";
    /// <summary>Request header (« 1 ») asking the proxy for no memory at all: none given, nothing stored.</summary>
    public const string Skip = "X-Mem0-Skip";
    public const int ContextMaxChars = 300;

    /// <summary>True for an id the proxy accepts as a speaker: 1 to 64 letters, digits, « - » or « _ ».</summary>
    public static bool IsSpeakerId(string? id) =>
        id is { Length: > 0 and <= 64 } && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_');

    /// <summary>Adds the <see cref="Speaker"/> header for <paramref name="speakerId"/> when it is a valid id.</summary>
    public static void AddSpeaker(IDictionary<string, string> headers, string? speakerId)
    {
        if (IsSpeakerId(speakerId)) headers[Speaker] = speakerId!;
    }

    /// <summary>The headers of a request that must leave no memory: the app's own checks (« Dis bonjour. »), which Mem0
    /// otherwise stored as « the user greeted the assistant » at every launch.</summary>
    public static readonly IReadOnlyDictionary<string, string> StoreNothing = new Dictionary<string, string> { [Readonly] = "1" };
    public const string Count = "x-mem0-count";
    public const string Memories = "x-mem0-memories";

    /// <summary>The memories of an <c>x-mem0-memories</c> value: base64 of UTF-8 JSON
    /// <c>[{"tag": "M1", "memory": "…"}]</c>. A missing or malformed value gives none.</summary>
    public static IReadOnlyList<UsedMemory> Decode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(value.Trim()));
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var list = new List<UsedMemory>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var tag = item.TryGetProperty("tag", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                var text = item.TryGetProperty("memory", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                if (!string.IsNullOrWhiteSpace(tag) && !string.IsNullOrWhiteSpace(text)) list.Add(new UsedMemory(tag.Trim(), text.Trim()));
            }
            return list;
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>The <see cref="Query"/> value for a question.</summary>
    public static string EncodeQuery(string question) => Convert.ToBase64String(Encoding.UTF8.GetBytes(question.Trim()));

    /// <summary>Headers of an answer stream for <paramref name="question"/>: the question, citations when asked, what the
    /// assistant had just said (<paramref name="context"/>), the profile request for a question about the user, and the person
    /// speaking (<paramref name="speakerId"/>, null for the guest); <paramref name="storeNothing"/> keeps the exchange out of the memory.</summary>
    public static IReadOnlyDictionary<string, string> ForAnswer(string question, bool cite, string? context = null, bool profile = false,
        string? speakerId = null, bool storeNothing = false)
    {
        var h = new Dictionary<string, string> { [Query] = EncodeQuery(question) };
        if (cite) h[Cite] = "1";
        if (EncodeContext(context) is { } c) h[Context] = c;
        if (profile) h[Profile] = "1";
        AddSpeaker(h, speakerId);
        if (storeNothing) h[Readonly] = "1";
        return h;
    }

    /// <summary>The <see cref="Context"/> value for <paramref name="text"/> (cut to its last <see cref="ContextMaxChars"/>
    /// characters), or null when there is nothing to say.</summary>
    public static string? EncodeContext(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        if (t.Length > ContextMaxChars) t = t[^ContextMaxChars..].TrimStart();
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(t));
    }

    /// <summary>What to tell the proxy the assistant had just said: the question it put to the user in its last sentences
    /// (« Tu as des enfants ? »), otherwise its last sentence. Sound tags (« [sigh] ») and citation tags are removed.
    /// Null for an empty answer.</summary>
    public static string? LastSentence(string? answer)
    {
        var text = Regex.Replace(answer ?? "", @"\[[^\]]{0,40}\]", " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        if (text.Length == 0) return null;
        var sentences = Regex.Split(text, @"(?<=[.!?…])\s+").Where(s => s.Length > 0).ToList();
        var question = sentences.Skip(Math.Max(0, sentences.Count - 3)).LastOrDefault(s => s.EndsWith('?'));
        var pick = question ?? sentences[^1];
        return pick.Length > ContextMaxChars ? pick[^ContextMaxChars..].TrimStart() : pick;
    }

    /// <summary>The memories of a response's headers, or none.</summary>
    public static IReadOnlyList<UsedMemory> From(HttpResponseMessage response) =>
        response.Headers.TryGetValues(Memories, out var values) ? Decode(values.FirstOrDefault()) : [];

    /// <summary>Two lists of the same answer merged by tag: the later text wins, order by first appearance.</summary>
    public static IReadOnlyList<UsedMemory> Merge(IReadOnlyList<UsedMemory> earlier, IReadOnlyList<UsedMemory> later)
    {
        if (earlier.Count == 0) return later;
        var list = earlier.ToList();
        foreach (var m in later)
        {
            var i = list.FindIndex(x => string.Equals(x.Tag, m.Tag, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) list[i] = m;
            else list.Add(m);
        }
        return list;
    }
}

/// <summary>Citation tags in an answer: <c>[M1]</c>, or several in one bracket (<c>[M1, M2]</c>).</summary>
public static partial class MemoryTags
{
    [GeneratedRegex(@"\[\s*(M\d+(?:\s*,\s*M\d+)*)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex Bracket();

    [GeneratedRegex(@"\s*\[\s*M\d+(?:\s*,\s*M\d+)*\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex BracketWithSpace();

    /// <summary>The tags the text cites, upper-cased, in order of first appearance.</summary>
    public static IReadOnlyList<string> Cited(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var tags = new List<string>();
        foreach (Match m in Bracket().Matches(text))
            foreach (var part in m.Groups[1].Value.Split(','))
            {
                var tag = part.Trim().ToUpperInvariant();
                if (!tags.Contains(tag)) tags.Add(tag);
            }
        return tags;
    }

    /// <summary>The text without its tags (and the space before each).</summary>
    public static string Strip(string text) => BracketWithSpace().Replace(text, "");

    /// <summary>Each memory with whether <paramref name="answer"/> cites it.</summary>
    public static IReadOnlyList<CitedMemory> Mark(IReadOnlyList<UsedMemory> memories, string? answer)
    {
        var cited = Cited(answer);
        return [.. memories.Select(m => new CitedMemory(m.Tag, m.Text, cited.Contains(m.Tag.ToUpperInvariant())))];
    }
}
