using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>The proxy's NotebookLM login: recognising its expiry in a failure text, turning a local sign-in's cookies into
/// the Cookie header <c>save_auth_tokens</c> takes, and the words the app says about it. Cookie values never leave the
/// caller: nothing here logs them.</summary>
public static class NotebookAuth
{
    /// <summary>The proxy's NotebookLM server tool that takes fresh cookies.</summary>
    public const string SaveTokensTool = "save_auth_tokens";

    /// <summary>The reason notebook answers give while the login is expired.</summary>
    public const string ExpiredReason = "connexion Google expirée";

    /// <summary>Said once per session when a question needs a notebook while the login is expired.</summary>
    public const string SpokenLine = "Au fait, je n'ai plus accès à tes carnets NotebookLM : ta connexion Google a expiré. Tu peux te reconnecter depuis la fenêtre, avec « Se connecter à Google ».";

    /// <summary>The command that installs the sign-in tool (<c>nlm</c>).</summary>
    public const string InstallCommand = "uv tool install notebooklm-mcp-cli";

    /// <summary>notebooklm-mcp-cli's failure for an expired login (« Authentication expired. Run 'nlm login' … »).</summary>
    public static bool IsExpired(string? error) =>
        error is not null && (error.Contains("Authentication expired", StringComparison.OrdinalIgnoreCase)
            || error.Contains("nlm login", StringComparison.OrdinalIgnoreCase));

    /// <summary>The Cookie header (<c>name=value; …</c>) from a <c>cookies.json</c> written by <c>nlm login</c> (a list of
    /// browser cookies), keeping google.com's. Null when the file holds none.</summary>
    public static string? CookieHeader(string cookiesJson)
    {
        using var doc = JsonDocument.Parse(cookiesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var parts = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            var name = c.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var value = c.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var domain = c.TryGetProperty("domain", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(name) || value is null) continue;
            var host = domain.TrimStart('.');
            if (!host.Equals("google.com", StringComparison.OrdinalIgnoreCase)
                && !host.EndsWith(".google.com", StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(name)) continue; // the first of a name wins, as a browser sends the most specific one
            parts.Add($"{name}={value}");
        }
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    /// <summary>The question speaks of the notebooks (« carnet », « notebook »), case and accents ignored.</summary>
    public static bool MentionsNotebook(string question)
    {
        var plain = new string(question.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        return plain.Contains("carnet") || plain.Contains("notebook");
    }
}

/// <summary>How a sign-in ended: <c>restored</c>, <c>tool_missing</c>, <c>cancelled</c>, <c>timeout</c>,
/// <c>proxy_refused</c> or <c>failed</c>, with the French message the window and an agent show.</summary>
public sealed record SignInOutcome(string Outcome, string Message)
{
    public const string Restored = "restored";
    public const string ToolMissing = "tool_missing";
    public const string Cancelled = "cancelled";
    public const string TimedOut = "timeout";
    public const string ProxyRefused = "proxy_refused";
    public const string Failed = "failed";
}
