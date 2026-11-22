using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Search;

/// <summary>French dates for the search prompts, from fixed tables so they don't depend on
/// the Windows display language.</summary>
public static class FrenchDates
{
    private static readonly string[] Weekdays = ["dimanche", "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi"];
    private static readonly string[] Months =
        ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"];

    private static string Day(DateOnly d) => d.Day == 1 ? "1er" : d.Day.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"18 novembre 2026" ("1er" for the first of the month).</summary>
    public static string Date(DateOnly d) => $"{Day(d)} {Months[d.Month - 1]} {d.Year}";

    /// <summary>"Nous sommes le mercredi 18 novembre 2026."</summary>
    public static string Sentence(DateOnly d) => $"Nous sommes le {Weekdays[(int)d.DayOfWeek]} {Date(d)}.";
}

/// <summary>How the user's reply to a proposed search was understood.</summary>
public static class ConfirmReply
{
    public const string Yes = "oui";
    public const string No = "non";
    public const string Other = "autre";
}

/// <summary>Parsing of Gemma's one-line answers and of the user's spoken reply.</summary>
public static partial class SearchReplies
{
    [GeneratedRegex(@"^(oui|ouais|ouep|yes|ok|okay|d'accord|dac|vas-y|vas y|go|bien sûr|certainement|absolument|" +
                    @"volontiers|parfait|allez|allez-y|cherche|fais-le|fais la recherche)\b")]
    private static partial Regex YesRe();

    [GeneratedRegex(@"^(non|nan|no|pas besoin|pas nécessaire|laisse|laissez|oublie|oubliez|c'est correct)\b")]
    private static partial Regex NoRe();

    [GeneratedRegex(@"^non\b", RegexOptions.IgnoreCase)]
    private static partial Regex DecisionNo();

    private static readonly char[] Space = [' ', '\t', '\r', '\n'];

    /// <summary>"oui" / "non" for the common short replies (6 words or fewer), null when Gemma
    /// has to decide.</summary>
    public static string? Quick(string reply)
    {
        var words = reply.ToLowerInvariant().Replace('’', '\'').Split(Space, StringSplitOptions.RemoveEmptyEntries);
        var text = string.Join(' ', words).TrimStart('«', '"', '\'', ' ');
        if (text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 6) return null;
        if (NoRe().IsMatch(text)) return ConfirmReply.No;
        if (YesRe().IsMatch(text)) return ConfirmReply.Yes;
        return null;
    }

    /// <summary>Gemma's classification word (OUI / NON / anything else) as a reply.</summary>
    public static string ParseClassification(string word)
    {
        var first = word.ToUpperInvariant().Trim(' ', '.', '!', '«', '»', '"')
            .Split(Space, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return first switch { "OUI" => ConfirmReply.Yes, "NON" => ConfirmReply.No, _ => ConfirmReply.Other };
    }

    /// <summary>The site the user named, from a decision line « SITE &lt;address&gt; » (https:// added when
    /// missing), or null: not a SITE line, or not an http(s) address with a dotted host.</summary>
    public static Uri? ParseSite(string line)
    {
        var first = (line.Split('\n').FirstOrDefault() ?? "").Trim().Trim('"', '«', '»', ' ');
        if (!first.StartsWith("SITE ", StringComparison.OrdinalIgnoreCase)) return null;
        var address = first[5..].Trim().Trim('"', '«', '»', '<', '>', ' ');
        if (!address.Contains("://", StringComparison.Ordinal)) address = "https://" + address;
        return Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Contains('.')
            ? u : null;
    }

    /// <summary>Gemma's search decision: the query, or "" for no search ("NON…" or empty).
    /// Keeps the first line without quotes or guillemets, at most 200 characters.</summary>
    public static string ParseDecision(string line)
    {
        var first = line.Split('\n').FirstOrDefault() ?? "";
        first = first.Trim().Trim('"', '«', '»', ' ');
        if (first.Length == 0 || DecisionNo().IsMatch(first)) return "";
        return first.Length > 200 ? first[..200] : first;
    }
}

/// <summary>One search result as LiteLLM returns it (any field may be missing).</summary>
public sealed record SearchResult(string? Title, string? Url, string? Snippet, string? Date);

/// <summary>Compact search results text for the model (port of <c>format_search_results</c>).</summary>
public static class SearchResultsFormatter
{
    public const int MaxChars = 3000; // keeps LM Studio's prompt processing fast

    private static readonly char[] Space = [' ', '\t', '\r', '\n'];

    private static string Collapse(string? s) => string.Join(' ', (s ?? "").Split(Space, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Host of the URL, lowercase, or "" (broken redirect links such as
    /// <c>http:///go/v1/…</c> have none).</summary>
    public static string Host(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        var rest = url.IndexOf("://", StringComparison.Ordinal) is var i and >= 0 ? url[(i + 3)..] : "";
        var end = rest.IndexOfAny(['/', '?', '#']);
        var authority = end >= 0 ? rest[..end] : rest;
        if (authority.LastIndexOf('@') is var at and >= 0) authority = authority[(at + 1)..];
        if (authority.StartsWith('[')) return authority.Trim('[', ']').ToLowerInvariant();
        if (authority.IndexOf(':') is var colon and >= 0) authority = authority[..colon];
        return authority.ToLowerInvariant();
    }

    /// <summary>(text for the model, results kept). Skips results without a host or title and
    /// repeated titles, keeps at most <paramref name="maxResults"/> (the searxng provider
    /// ignores <c>max_results</c>), within <see cref="MaxChars"/>.</summary>
    public static (string Text, int Kept) Format(string query, IEnumerable<SearchResult> results, int maxResults)
    {
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        foreach (var r in results)
        {
            if (lines.Count >= maxResults) break;
            var host = Host(r.Url);
            var title = Collapse(r.Title);
            if (host.Length == 0 || title.Length == 0 || !seen.Add(title.ToLowerInvariant())) continue;
            var snippet = Collapse(r.Snippet);
            var date = r.Date ?? "";
            if (date.Length > 10) date = date[..10];
            var domain = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
            var line = $"- {title} — {snippet}" + (date.Length > 0 ? $" ({date})" : "") + $" [{domain}]";
            if (total + line.Length > MaxChars && lines.Count > 0) break;
            lines.Add(line.Length > MaxChars ? line[..MaxChars] : line);
            total += line.Length + 1;
        }
        if (lines.Count == 0) return (NoResultsText(query), 0);
        return ($"Résultats de recherche pour « {query} » :\n" + string.Join('\n', lines), lines.Count);
    }

    public static string NoResultsText(string query) =>
        $"La recherche web n'a rien trouvé pour « {query} ». Réponds avec ce que tu sais " +
        "et dis brièvement que tu n'as pas trouvé d'information récente.";

    public static string FailedText(string reason) =>
        $"La recherche web n'a pas fonctionné ({reason}). Réponds avec ce que tu sais " +
        "et dis brièvement que tu n'as pas pu vérifier en ligne.";
}
