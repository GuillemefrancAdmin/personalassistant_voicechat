namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>One version's section of <c>CHANGELOG.md</c>: its version, its date as written (or ""), and its lines.</summary>
public sealed record ChangelogSection(string Version, string Date, IReadOnlyList<string> Lines);

/// <summary>Reads <c>CHANGELOG.md</c>, the file shipped next to the exe: a section per version, newest first, headed
/// <c>## 0.2.0 — 2026-12-06</c> (a dash or a hyphen before the date, the date optional) and followed by <c>- line</c>
/// items. An indented line continues the item above it. Anything else (the title, an introduction, a heading that is
/// not a version, a line outside any item) is skipped, so a malformed line never hides the rest of the file.</summary>
public static class ChangelogReader
{
    /// <summary>The file's name next to the exe and at the repository root.</summary>
    public const string FileName = "CHANGELOG.md";

    /// <summary>Every version section, in the file's order.</summary>
    public static IReadOnlyList<ChangelogSection> Parse(string? text)
    {
        var sections = new List<ChangelogSection>();
        string? version = null;
        var date = "";
        List<string>? lines = null;

        void Close()
        {
            if (version is not null && lines is not null) sections.Add(new ChangelogSection(version, date, lines));
            version = null;
            lines = null;
        }

        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith('#'))
            {
                // Any heading ends the section; only « ## <version> » opens one (« ##0.1.8 », « ### … » do not).
                Close();
                if (line.StartsWith("## ", StringComparison.Ordinal) && Heading(line[3..]) is { } heading)
                {
                    (version, date) = heading;
                    lines = [];
                }
                continue;
            }
            if (lines is null) continue;
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                if (line.Length == trimmed.Length || lines.Count == 0) // an item; an indented one with no item above starts one
                {
                    var item = trimmed[2..].Trim();
                    if (item.Length > 0) lines.Add(item);
                    continue;
                }
            }
            // An indented line continues the item above it; an unindented line outside an item is skipped.
            if (trimmed.Length > 0 && line.Length > trimmed.Length && lines.Count > 0)
                lines[^1] = lines[^1] + " " + trimmed;
        }
        Close();
        return sections;
    }

    /// <summary>The section of that version (compared on x.y.z, so « 0.2 » finds « 0.2.0 »), or null when the file has none.</summary>
    public static ChangelogSection? Section(string? text, string version)
    {
        if (ReleaseVersion.FromAppVersion(version) is not { } wanted) return null;
        return Parse(text).FirstOrDefault(s => ReleaseVersion.FromAppVersion(s.Version) is { } v && v == wanted);
    }

    /// <summary>Reads the file, or null when it is missing or unreadable.</summary>
    public static string? ReadFile(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The version and date of a heading (« 0.2.0 — 2026-12-06 », « 0.2.0 - 2026-12-06 », « 0.2.0 »), or null
    /// when it does not start with a version.</summary>
    private static (string Version, string Date)? Heading(string heading)
    {
        heading = heading.Trim();
        var end = 0;
        while (end < heading.Length && (char.IsDigit(heading[end]) || heading[end] == '.')) end++;
        var version = heading[..end];
        if (ReleaseVersion.FromAppVersion(version) is not { } parsed) return null;
        var rest = heading[end..].Trim();
        if (rest.Length > 0 && rest[0] is not ('—' or '–' or '-')) return null; // « 0.2.0beta », « 0.2.0 (draft) »
        return (ReleaseVersion.Text(parsed), rest.TrimStart('—', '–', '-').Trim());
    }
}

/// <summary>When « Nouveautés » shows: on a start of a version newer than the last one started on this computer, once,
/// and never on the very first start (« Mise en route » shows instead).</summary>
public static class WhatsNew
{
    /// <summary>Whether to show the banner for <paramref name="running"/>. <paramref name="lastSeen"/> is null when no
    /// version was remembered (a first start, or an update from a version that did not remember it);
    /// <paramref name="setupDone"/> says whether this computer was already set up before this start.</summary>
    public static bool ShouldShow(string running, string? lastSeen, bool setupDone)
    {
        if (!setupDone || ReleaseVersion.FromAppVersion(running) is not { } now) return false;
        if (ReleaseVersion.FromAppVersion(lastSeen) is not { } seen) return true; // updated from a version before LastSeenVersion
        return ReleaseVersion.IsNewer(now, seen);
    }
}
