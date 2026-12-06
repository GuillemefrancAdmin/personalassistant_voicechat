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

/// <summary>Checks the relay opener against the rules of <c>OPENER_PROMPT</c> that Gemma E4B still breaks now and then
/// (seen 2026-11-28: « Le Louvre, je vois ! », « Vous voulez savoir quoi maintenant ? »): never a question, never a
/// comment on the question. A broken opener is replaced by a short neutral one before anything of it is spoken.</summary>
public static class OpenerGuard
{
    /// <summary>Said instead of a broken opener, the first one not among the recent openers.</summary>
    public static readonly IReadOnlyList<string> Fallbacks = ["D'accord.", "Avec plaisir !", "Bien sûr.", "Alors."];

    private static readonly string[] Forbidden =
    [
        "je vois", "vous demandez", "vous voulez savoir", "tu demandes", "tu veux savoir", "bonne question",
        "belle question", "excellente question", "quelle question",
    ];

    /// <summary>Why <paramref name="opener"/> breaks the rules (« question », or the forbidden phrase), or null.</summary>
    public static string? Problem(string opener)
    {
        var text = opener.Trim();
        if (text.Contains('?')) return "question";
        var lower = text.Replace('’', '\'').ToLowerInvariant();
        return Forbidden.FirstOrDefault(lower.Contains);
    }

    /// <summary>The fallback to say: the first one not said recently.</summary>
    public static string Fallback(IReadOnlyList<string> recent) =>
        Fallbacks.FirstOrDefault(f => !recent.Contains(f)) ?? Fallbacks[0];
}

/// <summary>Keeps a model's reasoning out of the answer: everything between <c>&lt;think&gt;</c> and
/// <c>&lt;/think&gt;</c> is held back, even with the tags split across deltas. The relay model sometimes reasons in
/// its content despite <c>reasoning_effort: none</c> (seen 2026-11-28: an unclosed block of 8,000 characters ending
/// with « Final content: … »). An unclosed block keeps only what follows its last « Final content: »-style marker
/// once the stream ends, else nothing.</summary>
public sealed class ThinkFilter
{
    public const string Open = "<think>";
    public const string Close = "</think>";
    private static readonly string[] FinalMarkers =
        ["final content:", "final answer:", "final response:", "réponse finale :", "réponse finale:", "answer:"];
    private string _held = ""; // a possible partial tag at the end of what came in
    private readonly System.Text.StringBuilder _thought = new();

    /// <summary>True while inside a reasoning block.</summary>
    public bool Thinking { get; private set; }

    /// <summary>Characters of reasoning held back so far (all blocks).</summary>
    public int ThinkingChars { get; private set; }

    /// <summary>Feeds one delta; returns the text outside reasoning blocks that is safe to pass on.</summary>
    public string Push(string delta)
    {
        var text = _held + delta;
        _held = "";
        var output = new System.Text.StringBuilder();
        while (text.Length > 0)
        {
            var tag = Thinking ? Close : Open;
            var at = text.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                if (Thinking) Hold(text[..at]); else output.Append(text[..at]);
                if (!Thinking) _thought.Clear();
                Thinking = !Thinking;
                text = text[(at + tag.Length)..];
                continue;
            }
            // Keep back an end that could be the start of the tag.
            var keep = 0;
            for (var k = Math.Min(tag.Length - 1, text.Length); k > 0; k--)
            {
                if (tag.StartsWith(text[^k..], StringComparison.OrdinalIgnoreCase)) { keep = k; break; }
            }
            var body = text[..^keep];
            if (Thinking) Hold(body); else output.Append(body);
            _held = text[^keep..];
            break;
        }
        return output.ToString();
    }

    private void Hold(string text)
    {
        _thought.Append(text);
        ThinkingChars += text.Length;
    }

    /// <summary>What is left once the stream ends: a held partial tag that never completed, or, for a block never
    /// closed, the text after its last final-answer marker (empty when there is none).</summary>
    public string Flush()
    {
        var held = _held;
        _held = "";
        if (!Thinking) return held;
        _thought.Append(held);
        var thought = _thought.ToString();
        foreach (var marker in FinalMarkers)
        {
            var at = thought.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) return thought[(at + marker.Length)..].Trim().Trim('"', '«', '»', ' ');
        }
        return "";
    }
}

/// <summary>Chinese, Japanese and Korean characters in a French answer. The Qwen relay model sometimes swaps a French
/// word for a Chinese one (« Qu'est-ce que tu veux探讨 ? », seen 2026-12-06): the French voice cannot say it and the
/// screen shows a stray word. Removed character by character, so a run split across deltas goes too.</summary>
public static class ForeignScript
{
    /// <summary>True for a CJK ideograph, kana, hangul syllable or CJK punctuation.</summary>
    public static bool IsForeign(char ch) => ch is (>= '　' and <= 'ヿ') or (>= '㐀' and <= '䶿')
        or (>= '一' and <= '鿿') or (>= '가' and <= '힯') or (>= '豈' and <= '﫿');

    /// <summary>The text without those characters; <paramref name="dropped"/> gets what was removed.</summary>
    public static string Strip(string text, out string dropped)
    {
        dropped = "";
        if (!text.Any(IsForeign)) return text;
        var kept = new System.Text.StringBuilder(text.Length);
        var removed = new System.Text.StringBuilder();
        foreach (var ch in text) (IsForeign(ch) ? removed : kept).Append(ch);
        dropped = removed.ToString();
        // « veux 探讨 avec » leaves two spaces: keep one.
        return System.Text.RegularExpressions.Regex.Replace(kept.ToString(), @"(?<=\S) {2,}(?=\S)", " ");
    }
}

/// <summary>Filters the relay continuation stream: strips markdown <c>*</c>/<c>#</c>
/// (gpt-oss adds them despite the prompt), removes the <c>[FIN]</c> end marker even
/// when split across deltas, drops a beginning that repeats what was already said, keeps reasoning blocks out
/// (<see cref="ThinkFilter"/>), and starts the continuation with a single space.</summary>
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
    // Echo check: a short exclamation at the start that only reacts again (« Ah, super ! » after « Super ! »).
    private bool _echoDecided = string.IsNullOrEmpty(alreadySaid) || Normalize(alreadySaid ?? "").Length == 0;
    private string _echoHead = "";
    private readonly HashSet<string> _saidWords = [.. Normalize(alreadySaid ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    // The opening already reacted (it starts with an interjection or ends with « ! »): a second « Ah, » is a tic. After
    // « D'accord, je lance la recherche. » a later « Ah, j'ai trouvé… » is natural and stays.
    private readonly bool _openingReacted = (alreadySaid ?? "").TrimEnd().EndsWith('!')
        || LeadingInterjection.IsMatch(alreadySaid ?? "");

    /// <summary>The longest start the echo check looks at, in words.</summary>
    public const int MaxEchoWords = 5;

    /// <summary>Words that only react (compared after <see cref="Normalize"/>).</summary>
    private static readonly HashSet<string> Interjections =
    [
        "ah", "oh", "eh", "hé", "he", "ha", "haha", "hihi", "oui", "ouais", "mais", "alors", "bon", "ben", "bah",
        "wow", "ouah", "waouh", "voilà", "voila", "tiens", "ça", "ca", "là", "la", "si",
    ];

    /// <summary>« Ah, » or « Oh, » opening the continuation: mid-answer it never sounds natural.</summary>
    private static readonly System.Text.RegularExpressions.Regex LeadingInterjection = new(
        @"^\s*(?:ah|oh|eh|bah|ben|hé|tiens)\s*,\s*(?=\S)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The continuation's start without a leading « Ah, » / « Oh, », its next letter capitalised.</summary>
    private string WithoutLeadingInterjection(string text)
    {
        if (!_openingReacted) return text;
        var m = LeadingInterjection.Match(text);
        if (!m.Success) return text;
        var rest = text[m.Length..];
        return char.ToUpperInvariant(rest[0]) + rest[1..];
    }

    private static int Words(string text) => Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Holds the start of the continuation until its first sentence end (or <see cref="MaxEchoWords"/> words),
    /// then drops it when it is a short exclamation made only of interjections and words of what was already said.
    /// Returns the text to pass on, or null while undecided.</summary>
    private string? Echo(string delta, bool end)
    {
        if (_echoDecided) return delta;
        _echoHead += delta;
        var text = _echoHead.TrimStart(LeadTrim);
        var stop = text.IndexOfAny(['!', '.', '?', '\u2026']);
        if (stop < 0)
        {
            if (!end && Words(text) <= MaxEchoWords) return null; // the first sentence may still be an echo
            _echoDecided = true;
            return WithoutLeadingInterjection(_echoHead);
        }
        _echoDecided = true;
        var clause = text[..stop];
        var words = Normalize(clause).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var echo = text[stop] == '!' && words.Length is > 0 and <= MaxEchoWords
            && words.All(w => Interjections.Contains(w) || _saidWords.Contains(w));
        return echo ? text[(stop + 1)..] : WithoutLeadingInterjection(_echoHead);
    }
    // Restatement check: a whole sentence anywhere in the continuation that says the opening again in other words
    // (« Je m'appelle Georges. » after « Je m'appelle Georges, pour que tu saches. », seen 2026-11-30 with the serial relay).
    private readonly bool _checkRestated = Normalize(alreadySaid ?? "").Length > 0;
    private string _sentence = "";

    /// <summary>A sentence of at least this many words is a restatement when <see cref="RestatedShare"/> of its words
    /// are words of the opening.</summary>
    public const int MinRestatedWords = 3;

    /// <summary>The share of a sentence's words found in the opening that makes it a restatement.</summary>
    public const double RestatedShare = 0.75;

    /// <summary>Inline tags (« [sigh] », « [FIN] ») are not words of the sentence.</summary>
    private static readonly System.Text.RegularExpressions.Regex Tag = new(@"\[[^\]]*\]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>True when the sentence mostly says again what the opening said.</summary>
    internal bool IsRestatement(string sentence)
    {
        var words = Normalize(Tag.Replace(sentence, " ")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < MinRestatedWords) return false;
        return words.Count(_saidWords.Contains) >= RestatedShare * words.Length;
    }

    /// <summary>Holds the continuation back sentence by sentence and drops each sentence that restates the opening.
    /// Returns the sentences to pass on (possibly empty).</summary>
    private string Restated(string delta, bool end)
    {
        if (!_checkRestated) return delta;
        _sentence += delta;
        var output = new System.Text.StringBuilder();
        var start = 0;
        for (var i = 0; i < _sentence.Length - 1; i++)
        {
            if (_sentence[i] is not ('.' or '!' or '?' or '…') || !char.IsWhiteSpace(_sentence[i + 1])) continue;
            var sentence = _sentence[start..(i + 1)];
            if (!IsRestatement(sentence)) output.Append(sentence);
            start = i + 1;
        }
        _sentence = _sentence[start..];
        if (end)
        {
            if (!IsRestatement(_sentence)) output.Append(_sentence);
            _sentence = "";
        }
        return output.ToString();
    }

    private readonly ThinkFilter _think = new();
    private readonly System.Text.StringBuilder _foreign = new();
    private bool _endedWithSpace;

    /// <summary>The Chinese, Japanese or Korean characters removed so far (<see cref="ForeignScript"/>), or "".</summary>
    public string ForeignDropped => _foreign.ToString();

    /// <summary>Characters of reasoning held back so far: the pipeline stops reading past a limit.</summary>
    public int ThinkingChars => _think.ThinkingChars;

    /// <summary>True while the stream is inside a reasoning block.</summary>
    public bool Thinking => _think.Thinking;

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
    public string Push(string rawDelta) => PushVisible(_think.Push(rawDelta));

    private string PushVisible(string rawDelta)
    {
        var stripped = ForeignScript.Strip(rawDelta.Replace("*", "").Replace("#", ""), out var foreign);
        if (foreign.Length > 0)
        {
            _foreign.Append(foreign);
            // « en 讨 » then « 论 parler »: the space before the word already went out.
            if (_endedWithSpace && stripped.StartsWith(' ')) stripped = stripped[1..];
        }
        if (stripped.Length > 0) _endedWithSpace = stripped.EndsWith(' ');
        if (stripped.Length == 0) return "";
        var delta = Dedupe(stripped, end: false);
        if (string.IsNullOrEmpty(delta)) return "";
        delta = Echo(delta, end: false);
        if (string.IsNullOrEmpty(delta)) return "";
        delta = Restated(delta, end: false);
        if (delta.Length == 0) return "";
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
            output = TrimLead(output);
            if (output.Length == 0) return "";
            output = _sep + output;
            _first = false;
        }
        if (output.Length > 0) Continued = true;
        return output;
    }

    /// <summary>The continuation's start without spaces or sentence punctuation: the opener already ended its
    /// sentence, and a relay model continuing it serially sometimes begins with a lone « . » (« bonne question. . C'est… »).</summary>
    private static readonly char[] LeadTrim = [' ', '\t', '\r', '\n', '\u00A0', '.', ',', ';', ':', '!', '?', '\u2026'];

    private static string TrimLead(string text) => text.TrimStart(LeadTrim);

    /// <summary>Returns what is left once the stream ends (possibly empty).</summary>
    public string Flush()
    {
        // The reasoning filter's leftovers (an unclosed block's final answer) go through the same steps first.
        var late = _think.Flush();
        var lead = late.Length > 0 ? PushVisible(late) : "";
        return lead + FlushVisible();
    }

    private string FlushVisible()
    {
        var late = "";
        if (!_decided)
        {
            var rest = Dedupe("", end: true) ?? "";
            if (rest.Length > 0) late += Echo(rest, end: true) ?? "";
        }
        if (!_echoDecided) late += Echo("", end: true) ?? "";
        // What Dedupe and Echo let through at the end, then the sentence still held, go through the restatement check.
        _pending += Restated(late, end: true);
        // Only the end is trimmed: the sentence held back by the restatement check keeps the space before it.
        var tail = _pending.Replace(EndMarker, "").TrimEnd();
        if (_first) tail = TrimLead(tail);
        _pending = "";
        if (tail.Trim().Length == 0 || EndMarker.StartsWith(tail.Trim(), StringComparison.Ordinal)) return "";
        var output = (_first ? _sep : "") + tail;
        _first = false;
        Continued = true;
        return output;
    }
}

/// <summary>Token usage reported in an OpenAI-style stream.</summary>
public sealed record TokenUsage(int? PromptTokens, int? CompletionTokens);

/// <summary>One parsed OpenAI-style SSE line; <paramref name="Created"/>: the notebooks the proxy reports it created
/// (<c>notebooklm_created</c>), or null.</summary>
public readonly record struct SseChunk(bool IsDone, string? Delta, TokenUsage? Usage,
    IReadOnlyList<Notebooks.CreatedNotebook>? Created = null);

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
            IReadOnlyList<Notebooks.CreatedNotebook>? created = null;
            if (root.TryGetProperty(Notebooks.CreatedNotebooks.StreamField, out var nc)
                && Notebooks.CreatedNotebooks.FromElement(nc) is { Count: > 0 } list)
                created = list;
            return new SseChunk(false, delta, usage, created);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static int? GetInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
}
