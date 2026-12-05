using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>« Se connecter à Google »: runs <c>nlm login</c> on this PC (it opens Google's sign-in in Chrome when needed)
/// and checks the login with <c>nlm login --check</c>. Nothing is sent to the proxy: its NotebookLM server reads this PC's
/// <c>~/.notebooklm-mcp-cli</c> folder, so the caller just reads the notebook list again. A <c>save_auth_tokens</c> push is
/// not used: that tool keeps only the "essential" cookies, which Google no longer accepts, and it broke the login.</summary>
public sealed class NotebookSignIn
{
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMinutes(5);
    /// <summary>The limit for <c>nlm login --check</c>, one call to NotebookLM.</summary>
    public static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(30);
    /// <summary>The output lines of <c>nlm</c> kept for the log and the message.</summary>
    public const int OutputLines = 40;

    private readonly Func<string?> _findTool;
    private readonly Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<ProcessRun>> _run;
    private readonly TimeSpan _limit;
    private readonly Action<string> _log;

    /// <param name="findTool">The path of <c>nlm</c>, or null when it is not installed.</param>
    /// <param name="run">Runs the process: its exit code (null when stopped at the time limit) and last output lines.</param>
    public NotebookSignIn(Func<string?>? findTool = null, Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<ProcessRun>>? run = null,
        TimeSpan? limit = null, Action<string>? log = null)
    {
        _log = log ?? (_ => { });
        _findTool = findTool ?? FindTool;
        _run = run ?? RunAsync;
        _limit = limit ?? DefaultLimit;
    }

    /// <summary>Signs in on this PC and checks the login. « restored » means a valid login here: the caller reads the
    /// notebook list again to see that the proxy uses it (or not: <see cref="SignInOutcome.NotShared"/>).</summary>
    public async Task<SignInOutcome> SignInAsync(CancellationToken ct)
    {
        if (_findTool() is not { } tool)
            return new(SignInOutcome.ToolMissing,
                $"L'outil de connexion NotebookLM (nlm) n'est pas installé sur ce PC. Installe-le avec « {NotebookAuth.InstallCommand} », puis réessaie.");
        ProcessRun login, check;
        try
        {
            login = await _run(Start(tool, "login"), _limit, ct).ConfigureAwait(false);
            Log("login", login);
            ct.ThrowIfCancellationRequested(); // stopped by « Annuler » or a quit (its lines are logged above)
            if (login.ExitCode is null)
                return new(SignInOutcome.TimedOut, $"La connexion Google n'a pas abouti en {_limit.TotalMinutes:0} minutes. Réessaie avec « Se connecter à Google ».");
            if (login.ExitCode != 0 && login.Output.Any(l => l.Contains("untrusted mount point", StringComparison.OrdinalIgnoreCase)))
                return new(SignInOutcome.Failed, "Windows a empêché nlm de démarrer : son Python est atteint par une jonction, refusée "
                    + "à une application lancée par l'installateur (RedirectionGuard). Quitte l'application, relance-la depuis le menu "
                    + "Démarrer, puis réessaie « Se connecter à Google ».");
            if (login.ExitCode != 0)
                return new(SignInOutcome.Cancelled, "La connexion Google n'a pas abouti (fenêtre fermée ou connexion annulée)"
                    + Detail(login) + ". Réessaie avec « Se connecter à Google ».");

            // nlm login can end without a usable login (an old session in its Chrome profile): NotebookLM itself says.
            check = await _run(Start(tool, "login --check"), CheckLimit, ct).ConfigureAwait(false);
            Log("login --check", check);
            ct.ThrowIfCancellationRequested();
        }
        catch (Win32Exception e)
        {
            return new(SignInOutcome.Failed, $"Impossible de lancer la connexion Google : {e.Message}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new(SignInOutcome.Cancelled, "Connexion Google annulée.");
        }
        if (check.ExitCode != 0)
            return new(SignInOutcome.Invalid, "La connexion Google sur ce PC n'est pas valide" + Detail(check)
                + ". Réessaie avec « Se connecter à Google ».");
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

    /// <summary><c>nlm</c> in a hidden console that never waits for the keyboard (stdin is closed at once) and whose
    /// output is read (its last lines go to the log; <c>nlm</c> prints the account and status, never cookie values).</summary>
    private static ProcessStartInfo Start(string tool, string arguments)
    {
        var start = new ProcessStartInfo(tool, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        start.Environment["PYTHONIOENCODING"] = "utf-8"; // « ✓ » must not fail on a redirected console
        start.Environment["NO_COLOR"] = "1";
        return start;
    }

    private void Log(string step, ProcessRun run)
    {
        _log($"notebooks: nlm {step} exited {(run.ExitCode is { } code ? code.ToString() : "when stopped (time limit or « Annuler »)")}");
        foreach (var line in run.Output) _log($"notebooks: nlm | {line}");
    }

    /// <summary>« : <the last meaningful line> », or "".</summary>
    private static string Detail(ProcessRun run) =>
        run.Output.LastOrDefault(l => l.Trim().Length > 0) is { } last ? $" ({last.Trim().TrimStart('✗', '✓').Trim()})" : "";

    /// <summary>Runs the process; stops it with its children at the time limit, or at once (on the cancelling thread,
    /// so a quitting app leaves nothing behind) when <paramref name="ct"/> is cancelled. Either way it returns a null exit
    /// code with the lines read so far, so they can be logged.</summary>
    private static async Task<ProcessRun> RunAsync(ProcessStartInfo start, TimeSpan limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new Win32Exception("le processus n'a pas démarré");
        var lines = new Queue<string>();
        void Keep(object _, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (lines)
            {
                lines.Enqueue(e.Data);
                while (lines.Count > OutputLines) lines.Dequeue();
            }
        }
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (start.RedirectStandardInput) process.StandardInput.Close(); // a prompt reads end-of-file instead of waiting

        void Stop()
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } // already gone
        }
        ProcessRun Result(int? exit)
        {
            lock (lines) return new(exit, lines.ToArray());
        }
        using var stopOnCancel = ct.Register(Stop);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
            process.WaitForExit(); // the last output lines
            return Result(process.ExitCode);
        }
        catch (OperationCanceledException)
        {
            Stop();
            return Result(null);
        }
    }
}

/// <summary>A finished process: its exit code (null when stopped at the time limit) and its last output lines.</summary>
public sealed record ProcessRun(int? ExitCode, IReadOnlyList<string> Output);
