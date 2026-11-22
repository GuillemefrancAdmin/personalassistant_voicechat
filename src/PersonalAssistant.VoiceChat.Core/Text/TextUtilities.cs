using System.Text.Json;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Text;

public static class TextNormalizer
{
    /// <summary>Keeps model text on one line and turns typographic spaces and
    /// non-breaking hyphens (gpt-oss writes U+2011 in "Assure-toi") into plain
    /// ones, which the TTS reads reliably.</summary>
    public static string OneLine(string text) => text
        .Replace('\r', ' ').Replace('\n', ' ')
        .Replace('‑', '-').Replace(' ', ' ').Replace(' ', ' ');
}

/// <summary>Voice Studio (OmniVoice) inline sound tags.</summary>
public static partial class SoundTags
{
    private const string Names = "laughter|sigh|confirmation-[a-z]+|question-[a-z]+|surprise-[a-z]+|dissatisfaction-[a-z]+";

    [GeneratedRegex(@"^\[\s*(" + Names + @")\s*\]$", RegexOptions.IgnoreCase)]
    private static partial Regex KnownTag();

    [GeneratedRegex(@"\[[^\]\n]{1,30}\]")]
    private static partial Regex AnyBracket();

    [GeneratedRegex(@"\s*\[(?:" + Names + @")\]", RegexOptions.IgnoreCase)]
    private static partial Regex DisplayTag();

    /// <summary>OmniVoice only renders lowercase tags ([surprise-oh]); models
    /// sometimes write [Surprise-oh], which is then read aloud. Lowercases known
    /// tags and drops any other bracketed text so it is never spoken.</summary>
    public static string NormalizeForSynthesis(string text) => AnyBracket().Replace(text, m =>
    {
        var known = KnownTag().Match(m.Value);
        return known.Success ? $"[{known.Groups[1].Value.ToLowerInvariant()}]" : "";
    });

    /// <summary>Removes the tags (and the space before them) from text shown on screen.</summary>
    public static string StripForDisplay(string text) => DisplayTag().Replace(text, "").TrimStart();
}

public static partial class RelayCutter
{
    [GeneratedRegex(@"[.!?…](?=\s)")]
    private static partial Regex SentenceEnd();

    /// <summary>End of the first sentence ending past <paramref name="maxWords"/> words that the
    /// latest delta completes (a sentence end followed by whitespace), or null. Caps an
    /// opener that runs on instead of staying generic.</summary>
    /// <param name="before">Opener text before the latest delta.</param>
    /// <param name="after">Opener text including the latest delta.</param>
    public static int? FindCut(string before, string after, int maxWords)
    {
        foreach (Match m in SentenceEnd().Matches(after))
        {
            var end = m.Index + m.Length;
            if (end >= before.Length && CountWords(after.AsSpan(0, end)) >= maxWords) return end;
        }
        return null;
    }

    internal static int CountWords(ReadOnlySpan<char> s)
    {
        var n = 0;
        var inWord = false;
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord) { inWord = true; n++; }
        }
        return n;
    }
}

/// <summary>Filters the relay continuation stream: strips markdown <c>*</c>/<c>#</c>
/// (gpt-oss adds them despite the prompt), removes the <c>[FIN]</c> end marker even
/// when split across deltas, drops a beginning that repeats what was already said, and
/// starts the continuation with a single space.</summary>
/// <param name="leadingSpace">Start the continuation with one space (false when the opener
/// already ends with one).</param>
/// <param name="alreadySaid">The text already spoken (the opening, or the search acknowledgement): a
/// continuation starting with it, compared without case, punctuation or extra spaces, has it removed.</param>
public sealed class ContinuationFilter(bool leadingSpace = true, string? alreadySaid = null)
{
    public const string EndMarker = "[FIN]";
    private readonly string _sep = leadingSpace ? " " : "";
    private readonly string _said = Normalize(alreadySaid ?? "");
    private string _pending = "";
    private bool _first = true;
    private string _head = "";
    private bool _decided = string.IsNullOrEmpty(alreadySaid) || Normalize(alreadySaid ?? "").Length == 0;

    /// <summary>True once any continuation text has been emitted.</summary>
    public bool Continued { get; private set; }

    /// <summary>Lower-case letters and digits, single spaces: how repeats are compared.</summary>
    internal static string Normalize(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        var space = false;
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                if (space && sb.Length > 0) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(ch));
                space = false;
            }
            else space = true;
        }
        return sb.ToString();
    }

    /// <summary>While the start of the continuation could still be a repeat, keeps it back. Returns the text to
    /// pass on once it is known (the repeat removed), or null while undecided.</summary>
    private string? Dedupe(string delta, bool end)
    {
        if (_decided) return delta;
        _head += delta;
        var head = Normalize(_head);
        if (head.Length < _said.Length && _said.StartsWith(head, StringComparison.Ordinal) && !end)
            return null; // still a possible repeat
        _decided = true;
        if (!head.StartsWith(_said, StringComparison.Ordinal) || (head.Length > _said.Length && head[_said.Length] != ' '))
            return _head; // not a repeat
        // Drop the raw prefix that holds the repeat, and the punctuation and spaces after it.
        var cut = 0;
        while (cut < _head.Length && Normalize(_head[..cut]).Length < _said.Length) cut++;
        while (cut < _head.Length && !char.IsLetterOrDigit(_head[cut]) && _head[cut] is not ('«' or '"' or '(' or '[')) cut++;
        return _head[cut..];
    }

    /// <summary>Feeds one raw delta; returns the text to emit (possibly empty).</summary>
    public string Push(string rawDelta)
    {
        var stripped = rawDelta.Replace("*", "").Replace("#", "");
        if (stripped.Length == 0) return "";
        var delta = Dedupe(stripped, end: false);
        if (string.IsNullOrEmpty(delta)) return "";
        _pending = (_pending + delta).Replace(EndMarker, "");
        var keep = 0;
        for (var k = EndMarker.Length - 1; k > 0; k--)
        {
            if (_pending.EndsWith(EndMarker[..k], StringComparison.Ordinal)) { keep = k; break; }
        }
        var output = _pending[..^keep];
        _pending = _pending[^keep..];
        if (_first)
        {
            output = output.TrimStart();
            if (output.Length == 0) return "";
            output = _sep + output;
            _first = false;
        }
        if (output.Length > 0) Continued = true;
        return output;
    }

    /// <summary>Returns what is left once the stream ends (possibly empty).</summary>
    public string Flush()
    {
        if (!_decided)
        {
            var rest = Dedupe("", end: true) ?? "";
            if (rest.Length > 0) _pending += rest;
        }
        var tail = _pending.Replace(EndMarker, "").Trim();
        _pending = "";
        if (tail.Length == 0 || EndMarker.StartsWith(tail, StringComparison.Ordinal)) return "";
        var output = (_first ? _sep : "") + tail;
        _first = false;
        Continued = true;
        return output;
    }
}

/// <summary>Token usage reported in an OpenAI-style stream.</summary>
public sealed record TokenUsage(int? PromptTokens, int? CompletionTokens);

/// <summary>One parsed OpenAI-style SSE line.</summary>
public readonly record struct SseChunk(bool IsDone, string? Delta, TokenUsage? Usage);

public static class SseLineParser
{
    /// <summary>Parses one SSE line; returns null for lines that carry nothing
    /// (not <c>data:</c>, empty, or invalid JSON).</summary>
    public static SseChunk? Parse(string line)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) return null;
        var data = line[5..].Trim();
        if (data.Length == 0) return null;
        if (data == "[DONE]") return new SseChunk(true, null, null);
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            TokenUsage? usage = null;
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                usage = new TokenUsage(GetInt(u, "prompt_tokens"), GetInt(u, "completion_tokens"));
            string? delta = null;
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0
                && choices[0].TryGetProperty("delta", out var d) && d.ValueKind == JsonValueKind.Object
                && d.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                delta = c.GetString();
            return new SseChunk(false, delta, usage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static int? GetInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
}
