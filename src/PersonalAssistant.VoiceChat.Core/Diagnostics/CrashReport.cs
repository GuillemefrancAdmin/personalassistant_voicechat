using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Diagnostics;

/// <summary>A crash report found next to the log: its file, when it happened, its one-line summary, and whether the app
/// ended with it (fatal) or went on (the crash window was shown).</summary>
public sealed record CrashInfo(string Path, DateTimeOffset Time, string Summary, bool Fatal)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>Crash reports: <c>crash-yyyyMMdd-HHmmss.txt</c> next to <c>app.log</c>, with the version, Windows, where it
/// came from, the exception chain and the last log lines, keys and tokens removed. A fatal one is offered once at the
/// next start.</summary>
public static partial class CrashReport
{
    public const string Dispatcher = "dispatcher";
    public const string Domain = "domain";
    public const string Task = "task";
    public const int LogLines = 50;

    private const string Prefix = "crash-";

    /// <summary>"InvalidOperationException: the first line of its message", keys removed.</summary>
    public static string Summary(Exception e, IEnumerable<string>? secrets = null)
    {
        var inner = e is AggregateException { InnerExceptions.Count: 1 } a ? a.InnerExceptions[0] : e;
        var first = (inner.Message ?? "").Replace("\r", "").Split('\n')[0].Trim();
        return Redact($"{inner.GetType().Name}: {first}", secrets);
    }

    public static string Compose(Exception e, string origin, bool fatal, string version, string os, IReadOnlyList<string> logTail,
        DateTimeOffset at, IEnumerable<string>? secrets = null)
    {
        var list = secrets?.ToList() ?? [];
        var sb = new StringBuilder();
        sb.AppendLine("Personal Assistant Voicechat — crash report");
        sb.AppendLine($"Time: {at.ToString("o", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Version: {version}");
        sb.AppendLine($"OS: {os}");
        sb.AppendLine($"Where: {origin}");
        sb.AppendLine($"Fatal: {(fatal ? "yes" : "no")}");
        sb.AppendLine($"Summary: {Summary(e, list)}");
        sb.AppendLine();
        sb.AppendLine("Exception:");
        sb.AppendLine(e.ToString());
        sb.AppendLine();
        sb.AppendLine($"Last {Math.Min(LogLines, logTail.Count)} log lines:");
        foreach (var line in logTail.TakeLast(LogLines)) sb.AppendLine(line);
        return Redact(sb.ToString(), list);
    }

    /// <summary>Writes the report next to the log and returns its path (a second one in the same second gets a suffix).</summary>
    public static string Write(string directory, Exception e, string origin, bool fatal, string version, string os,
        IReadOnlyList<string> logTail, DateTimeOffset at, IEnumerable<string>? secrets = null)
    {
        Directory.CreateDirectory(directory);
        var stem = Prefix + at.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = System.IO.Path.Combine(directory, stem + ".txt");
        for (var i = 2; File.Exists(path); i++) path = System.IO.Path.Combine(directory, $"{stem}-{i}.txt");
        File.WriteAllText(path, Compose(e, origin, fatal, version, os, logTail, at, secrets));
        return path;
    }

    /// <summary>The newest report, or null.</summary>
    public static CrashInfo? Latest(string directory, bool fatalOnly = false)
    {
        if (!Directory.Exists(directory)) return null;
        return Directory.EnumerateFiles(directory, Prefix + "*.txt")
            .OrderByDescending(f => System.IO.Path.GetFileName(f), StringComparer.Ordinal)
            .Select(Info).OfType<CrashInfo>()
            .FirstOrDefault(c => !fatalOnly || c.Fatal);
    }

    /// <summary>The newest fatal report not offered yet (its name differs from <paramref name="lastOffered"/> and it is newer).</summary>
    public static CrashInfo? FindUnseen(string directory, string? lastOffered)
    {
        var latest = Latest(directory, fatalOnly: true);
        if (latest is null) return null;
        if (lastOffered is not null && string.CompareOrdinal(latest.Name, lastOffered) <= 0) return null;
        return latest;
    }

    /// <summary>A report's text, keys removed again (the file may predate a key change).</summary>
    public static string Read(string path, IEnumerable<string>? secrets = null) => Redact(File.ReadAllText(path), secrets);

    private static CrashInfo? Info(string path)
    {
        try
        {
            string? time = null, summary = null, fatal = null;
            foreach (var line in File.ReadLines(path).Take(10))
            {
                if (line.StartsWith("Time: ", StringComparison.Ordinal)) time = line[6..];
                else if (line.StartsWith("Summary: ", StringComparison.Ordinal)) summary = line[9..];
                else if (line.StartsWith("Fatal: ", StringComparison.Ordinal)) fatal = line[7..];
            }
            if (time is null || !DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
            return new CrashInfo(path, at, summary ?? "", fatal == "yes");
        }
        catch (IOException) { return null; }
    }

    /// <summary>The known keys, any <c>NAME_API_KEY=value</c>, bearer tokens and <c>sk-…</c> / <c>ghp_…</c> style keys.</summary>
    public static string Redact(string text, IEnumerable<string>? secrets)
    {
        text = LogRedaction.Redact(text, secrets ?? []);
        text = Bearer().Replace(text, "Bearer …");
        return TokenLike().Replace(text, "…");
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._\-~+/]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex Bearer();

    [GeneratedRegex(@"\b(?:sk|ghp|gho|github_pat)[-_][A-Za-z0-9_\-]{8,}")]
    private static partial Regex TokenLike();
}

/// <summary>Whether the app may go on after an error on the window's thread: not when the same error came back more than
/// three times in ten seconds (it would loop on the crash window).</summary>
public sealed class CrashGuard(TimeProvider? time = null)
{
    public const int MaxRepeats = 3;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Queue<(string Key, DateTimeOffset At)> _recent = new();

    public bool MaySurvive(Exception e)
    {
        var now = _time.GetUtcNow();
        while (_recent.Count > 0 && now - _recent.Peek().At > Window) _recent.Dequeue();
        var key = e.GetType().FullName + "|" + e.Message + "|" + e.TargetSite?.Name;
        _recent.Enqueue((key, now));
        return _recent.Count(r => r.Key == key) <= MaxRepeats;
    }
}
