using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>« Se connecter à Google »: runs <c>nlm login</c> on this PC (it opens Google's sign-in in Chrome and waits
/// for NotebookLM), then gives the proxy's NotebookLM server the new cookies with <c>save_auth_tokens</c>. The cookie
/// values stay in memory for that one call: never logged, shown or returned.</summary>
public sealed class NotebookSignIn
{
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMinutes(5);

    private readonly Func<string?> _findTool;
    private readonly Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<int?>> _run;
    private readonly Func<string?> _readCookies;
    private readonly Func<string, CancellationToken, Task<SaveTokensResult>> _saveTokens;
    private readonly TimeSpan _limit;

    /// <param name="findTool">The path of <c>nlm</c>, or null when it is not installed.</param>
    /// <param name="run">Runs the process; its exit code, or null when it was stopped at the time limit.</param>
    /// <param name="readCookies">The content of the profile's <c>cookies.json</c>, or null when there is none.</param>
    /// <param name="saveTokens">The proxy's <c>save_auth_tokens</c>.</param>
    public NotebookSignIn(Func<string, CancellationToken, Task<SaveTokensResult>> saveTokens,
        Func<string?>? findTool = null, Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<int?>>? run = null,
        Func<string?>? readCookies = null, TimeSpan? limit = null)
    {
        _saveTokens = saveTokens;
        _findTool = findTool ?? FindTool;
        _run = run ?? RunAsync;
        _readCookies = readCookies ?? ReadDefaultCookies;
        _limit = limit ?? DefaultLimit;
    }

    /// <summary>Signs in and pushes the cookies. The caller reads the notebook list again to tell « restored » apart.</summary>
    public async Task<SignInOutcome> SignInAsync(CancellationToken ct)
    {
        if (_findTool() is not { } tool)
            return new(SignInOutcome.ToolMissing,
                $"L'outil de connexion NotebookLM (nlm) n'est pas installé sur ce PC. Installe-le avec « {NotebookAuth.InstallCommand} », puis réessaie.");
        var start = new ProcessStartInfo(tool, "login") { UseShellExecute = false, CreateNoWindow = true };
        int? exit;
        try
        {
            exit = await _run(start, _limit, ct).ConfigureAwait(false);
        }
        catch (Win32Exception e)
        {
            return new(SignInOutcome.Failed, $"Impossible de lancer la connexion Google : {e.Message}");
        }
        if (exit is null)
            return new(SignInOutcome.TimedOut, $"La connexion Google n'a pas abouti en {_limit.TotalMinutes:0} minutes. Réessaie avec « Se connecter à Google ».");
        if (exit != 0)
            return new(SignInOutcome.Cancelled, "La connexion Google n'a pas abouti (fenêtre fermée ou connexion annulée). Réessaie avec « Se connecter à Google ».");

        string? header;
        try
        {
            header = _readCookies() is { } json ? NotebookAuth.CookieHeader(json) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            header = null;
        }
        if (header is null)
            return new(SignInOutcome.Failed, "La connexion Google a réussi, mais ses cookies NotebookLM sont introuvables sur ce PC.");

        var saved = await _saveTokens(header, ct).ConfigureAwait(false);
        header = null;
        if (saved.Refused)
            return new(SignInOutcome.ProxyRefused,
                "Connexion Google réussie sur ce PC, mais le proxy refuse de la recevoir : l'outil save_auth_tokens du serveur notebooklm doit être autorisé pour la clé de l'application.");
        if (!saved.Ok)
            return new(SignInOutcome.Failed, $"Le proxy n'a pas accepté la nouvelle connexion : {saved.Error}");
        return new(SignInOutcome.Restored, "Connexion Google rétablie : tes carnets sont de nouveau accessibles.");
    }

    /// <summary><c>nlm</c> on PATH, else where <c>uv tool install</c> puts it.</summary>
    internal static string? FindTool()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "nlm.exe", "nlm.cmd", "nlm" } : ["nlm"];
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        foreach (var dir in dirs)
            foreach (var name in names)
            {
                try
                {
                    var path = Path.Combine(dir.Trim('"'), name);
                    if (File.Exists(path)) return path;
                }
                catch (ArgumentException) { } // a malformed PATH entry
            }
        return null;
    }

    /// <summary>The default profile's cookies, as <c>nlm login</c> writes them.</summary>
    internal static string? ReadDefaultCookies()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".notebooklm-mcp-cli", "profiles", "default", "cookies.json");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    /// <summary>Runs the process; stops it with its children at the time limit or when the app stops it.</summary>
    private static async Task<int?> RunAsync(ProcessStartInfo start, TimeSpan limit, CancellationToken ct)
    {
        using var process = Process.Start(start) ?? throw new Win32Exception("le processus n'a pas démarré");
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }
}
