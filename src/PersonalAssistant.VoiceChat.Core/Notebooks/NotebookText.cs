using System.Text;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>Gemma's notebook decision.</summary>
public enum NotebookDecisionKind { None, Pick, Which, Unknown }

/// <param name="Index">The picked notebook, 0-based in the list given to Gemma.</param>
/// <param name="Question">The standalone question for the notebook (empty: use the user's question).</param>
public sealed record NotebookDecision(NotebookDecisionKind Kind, int Index = -1, string Question = "")
{
    public static readonly NotebookDecision None = new(NotebookDecisionKind.None);
}

public static partial class NotebookReplies
{
    [GeneratedRegex(@"^CARNET\b\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Carnet();

    [GeneratedRegex(@"^(\d{1,3})\s*[:\-–—.)]?\s*(.*)$")]
    private static partial Regex Numbered();

    /// <summary>Reads Gemma's line: <c>NON</c>, <c>CARNET n : question</c>, <c>CARNET ?</c> or <c>CARNET INCONNU</c>.
    /// Anything else, or a number outside 1..<paramref name="count"/>, is no notebook.</summary>
    public static NotebookDecision Parse(string? reply, int count)
    {
        var line = (reply ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        line = line.Trim(' ', '"', '\'', '«', '»', '*', '`');
        var m = Carnet().Match(line);
        if (!m.Success) return NotebookDecision.None;
        var rest = m.Groups[1].Value.Trim();
        if (rest.StartsWith('?')) return new(NotebookDecisionKind.Which);
        if (rest.StartsWith("INCONNU", StringComparison.OrdinalIgnoreCase)) return new(NotebookDecisionKind.Unknown);
        var n = Numbered().Match(rest);
        if (!n.Success || !int.TryParse(n.Groups[1].Value, out var number) || number < 1 || number > count)
            return NotebookDecision.None;
        var question = n.Groups[2].Value.Trim().Trim('"', '«', '»').Trim();
        return new(NotebookDecisionKind.Pick, number - 1, question.Length > 500 ? question[..500] : question);
    }

    /// <summary>The numbered titles given to Gemma ("1. etape de gestion de projet").</summary>
    public static string Numbered(IReadOnlyList<NotebookInfo> notebooks) =>
        string.Join('\n', notebooks.Select((n, i) => $"{i + 1}. {n.Title}"));

    /// <summary>The titles said aloud: « A, B et C ».</summary>
    public static string Spoken(IReadOnlyList<string> titles) => titles.Count switch
    {
        0 => "",
        1 => $"« {titles[0]} »",
        _ => string.Join(", ", titles.Take(titles.Count - 1).Select(t => $"« {t} »")) + $" et « {titles[^1]} »",
    };
}

/// <summary>Cleans NotebookLM's markdown answer for the relay model and the voice: no citation marks, no markdown.</summary>
public static partial class NotebookText
{
    public const int MaxChars = 6000;

    // [1], [1, 2], [3-5], [1, 3-5], 【1】, and superscript digits.
    [GeneratedRegex(@"\s*(?:\[\s*\d+(?:\s*[-–,]\s*\d+)*\s*\]|【\s*\d+(?:\s*[-–,]\s*\d+)*\s*】|[⁰¹²³⁴⁵⁶⁷⁸⁹]+)")]
    private static partial Regex Citation();

    [GeneratedRegex(@"\[([^\]\n]+)\]\((?:[^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*(?:[-*+•]|\d+[.)])\s+", RegexOptions.Multiline)]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^[ \t]*\|?[ \t]*:?-{3,}:?[ \t]*(?:\|[ \t]*:?-{3,}:?[ \t]*)*\|?[ \t]*(?:\n|$)", RegexOptions.Multiline)]
    private static partial Regex TableRule();

    [GeneratedRegex(@"(\*\*|__|~~|`+)")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"(?<![\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?![\w*])")]
    private static partial Regex Italic();

    [GeneratedRegex(@"^\s*>\s?", RegexOptions.Multiline)]
    private static partial Regex Quote();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    /// <summary>Removes the citation marks only.</summary>
    public static string StripCitations(string text) => Citation().Replace(text, "");

    /// <summary>Plain text from NotebookLM's markdown answer: citations, headings, bullets, emphasis, table rules and
    /// link addresses removed (link text kept), table cells joined with commas, capped at <see cref="MaxChars"/>.</summary>
    public static string Clean(string? markdown)
    {
        var s = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        s = StripCitations(s);
        s = Link().Replace(s, "$1");
        s = TableRule().Replace(s, "");
        s = string.Join('\n', s.Split('\n').Select(TableRow));
        s = Heading().Replace(s, "");
        s = Bullet().Replace(s, "");
        s = Quote().Replace(s, "");
        s = Emphasis().Replace(s, "");
        s = Italic().Replace(s, "$1");
        s = Spaces().Replace(s, " ");
        s = string.Join('\n', s.Split('\n').Select(l => l.Trim()));
        s = BlankLines().Replace(s, "\n\n").Trim();
        return s.Length > MaxChars ? s[..MaxChars] : s;
    }

    private static string TableRow(string line)
    {
        var t = line.Trim();
        if (!(t.StartsWith('|') && t.EndsWith('|') && t.Length > 1)) return line;
        var cells = t.Trim('|').Split('|').Select(c => c.Trim()).Where(c => c.Length > 0);
        return string.Join(", ", cells) + ".";
    }
}

/// <summary>Removes citation marks and markdown emphasis from streamed text, even when a mark is split across chunks:
/// a trailing « [1, » is held back until it closes or turns out not to be a citation.</summary>
public sealed partial class CitationStreamFilter
{
    private readonly StringBuilder _held = new();

    [GeneratedRegex(@"\s*[\[【][\d\s,\-–]*$")]
    private static partial Regex OpenMark();

    [GeneratedRegex(@"(\*\*|__|`+)")]
    private static partial Regex Emphasis();

    /// <summary>The text that can be passed on now.</summary>
    public string Push(string delta)
    {
        _held.Append(delta);
        var text = _held.ToString();
        var open = OpenMark().Match(text);
        var keep = "";
        if (open.Success && text.Length - open.Index <= 16)
        {
            keep = text[open.Index..];
            text = text[..open.Index];
        }
        // A lone "*" at the end may be the start of "**".
        if (keep.Length == 0 && text.EndsWith('*'))
        {
            keep = "*";
            text = text[..^1];
        }
        _held.Clear().Append(keep);
        return Clean(text);
    }

    /// <summary>Whatever was held back, cleaned, at the end of the stream.</summary>
    public string Flush()
    {
        var text = _held.ToString();
        _held.Clear();
        return Clean(text);
    }

    private static string Clean(string text) => Emphasis().Replace(NotebookText.StripCitations(text), "");
}
