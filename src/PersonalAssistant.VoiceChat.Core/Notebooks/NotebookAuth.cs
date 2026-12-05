using System.Globalization;
using System.Text;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>The proxy's NotebookLM login: recognising its expiry in a failure text, and the words the app says about it.</summary>
public static class NotebookAuth
{
    /// <summary>The proxy's NotebookLM server tool that takes fresh cookies.</summary>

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

    /// <summary>The question speaks of the notebooks (« carnet », « notebook »), case and accents ignored.</summary>
    public static bool MentionsNotebook(string question)
    {
        var plain = new string(question.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        return plain.Contains("carnet") || plain.Contains("notebook");
    }
}

/// <summary>How a sign-in ended: <c>restored</c>, <c>tool_missing</c>, <c>cancelled</c>, <c>timeout</c>,
/// <c>invalid</c>, <c>not_shared</c> or <c>failed</c> (or <c>none_running</c> for a cancel with nothing to stop), with the French message the window and an agent show.</summary>
public sealed record SignInOutcome(string Outcome, string Message)
{
    public const string Restored = "restored";
    public const string ToolMissing = "tool_missing";
    public const string Cancelled = "cancelled";
    public const string TimedOut = "timeout";
    /// <summary>The login on this PC is valid but the proxy still says it expired: its NotebookLM server does not read
    /// this PC's <c>~/.notebooklm-mcp-cli</c>.</summary>
    public const string NotShared = "not_shared";
    public const string Failed = "failed";
    /// <summary>The sign-in finished but <c>nlm login --check</c> says the login on this PC is not valid: nothing sent.</summary>
    public const string Invalid = "invalid";
    /// <summary>A cancel asked while no sign-in runs.</summary>
    public const string NoneRunning = "none_running";
}
