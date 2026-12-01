using System.Text;

namespace PersonalAssistant.VoiceChat.Core.Diagnostics;

/// <summary>Reads the app log file for the « Journal » view and for an agent. The file is append-only and may be being
/// written right now, so it is opened for shared reading; an unreadable or missing file simply has no lines.</summary>
public static class AppLogReader
{
    /// <summary>The most recent <paramref name="lines"/> lines, newest first. Fewer when the file holds fewer.</summary>
    public static IReadOnlyList<string> Tail(string path, int lines)
    {
        if (lines <= 0) return [];
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            // Read the end of the file only: a long log should not be pulled whole into memory.
            long keep = Math.Min(file.Length, (long)lines * 4096L + 4096L);
            file.Seek(Math.Max(0, file.Length - keep), SeekOrigin.Begin);
            using var reader = new StreamReader(file, Encoding.UTF8);
            var all = new List<string>();
            while (reader.ReadLine() is { } line)
                if (line.Trim().Length > 0) all.Add(line);
            var tail = all.Count > lines ? all[^lines..] : all;
            tail.Reverse();
            return tail;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>How many lines the file holds in total, or 0 when it cannot be read.</summary>
    public static int CountLines(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(file, Encoding.UTF8);
            int n = 0;
            while (reader.ReadLine() is { } line)
                if (line.Trim().Length > 0) n++;
            return n;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>The whole file as text, oldest first — what « Copier » puts on the clipboard before capping it.</summary>
    public static string ReadAll(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(file, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}

/// <summary>Which log lines the app wrote as failures. The log has no levels: a failure is a wording convention, listed
/// here once and tested against real lines. A line matching any of these is drawn in red.</summary>
public static class LogFailureLines
{
    /// <summary>The conventions the app writes when something fails. Keep them here as they are added elsewhere.</summary>
    public static readonly string[] Patterns =
    [
        "failed (",          // warm-up and checks: « speaker model failed (…) »
        "send failed",       // « [Voice Studio] send failed … »
        "unreachable",       // a service that cannot be reached (« Voice Studio unreachable… », « injoignable »)
        "Whisper:",          // Whisper reports (« Whisper: HTTP 503 … », « Whisper: pas de transcription »)
        "HTTP 4",            // a request refused (4xx)
        "HTTP 5",            // a server that broke (5xx)
        "modèle introuvable",// a model file missing
        "Exception",         // an unhandled error written by the app
        "erreur",            // « … erreur … » in French messages
    ];

    public static bool IsFailure(string line) => Patterns.Any(p => line.Contains(p, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Replaces key values with <c>…</c>. The log is meant to leave the machine (copied into another chat), so no
/// value the app treats as a key may appear in what it shows or copies.</summary>
public static class LogRedaction
{
    private const string Mask = "…";

    /// <summary>Hides every non-empty value in <paramref name="secrets"/> from <paramref name="text"/>, and any key
    /// written as <c>NOM_API_KEY=valeur</c> or <c>NOM_TOKEN=valeur</c> in the log, even when its value is unknown here.</summary>
    public static string Redact(string text, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets.Where(s => !string.IsNullOrWhiteSpace(s)).OrderByDescending(s => s.Length))
            text = text.Replace(secret, Mask);
        return KeyAssignment().Replace(text, "$1=…" + Mask);
    }

    /// <summary>The values of the settings the app treats as keys — the ones never shown nor copied.</summary>
    public static IEnumerable<string> SecretValues(Configuration.AppSettings settings) =>
        [settings.LiteLlmApiKey, settings.WhisperApiKey, settings.VoicesApiKey, settings.ControlMcpToken, settings.GitHubUpdateToken];

    private static System.Text.RegularExpressions.Regex? _key;
    private static System.Text.RegularExpressions.Regex KeyAssignment() => _key ??= new(
        @"(\b[A-Z][A-Z0-9_]*_(?:API_KEY|TOKEN|SECRET))\s*[:=]\s*(\S+)",
        System.Text.RegularExpressions.RegexOptions.Compiled);
}
