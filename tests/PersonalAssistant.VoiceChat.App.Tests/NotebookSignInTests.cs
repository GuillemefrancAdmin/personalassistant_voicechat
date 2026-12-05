using System.Diagnostics;
using System.IO;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>« Se connecter à Google »: each way it can end, with a fake <c>nlm</c> (and two real-process tests with stand-in
/// scripts). Nothing goes over the network: the sign-in sends nothing to the proxy.</summary>
public sealed class NotebookSignInTests
{
    private sealed class Fakes
    {
        public string? Tool = @"C:\tools\nlm.exe";
        public int? Exit = 0;
        public int? CheckExit = 0;
        public string[] CheckOutput = ["✓ Authentication valid!"];
        public readonly List<string> Logged = [];
        public readonly List<ProcessStartInfo> Started = [];
        public TimeSpan? Limit;

        public NotebookSignIn Build() => new(
            () => Tool,
            (start, limit, _) =>
            {
                Started.Add(start);
                if (start.Arguments == "login") Limit = limit;
                return Task.FromResult(start.Arguments == "login"
                    ? new ProcessRun(Exit, ["Opening Chrome…"])
                    : new ProcessRun(CheckExit, CheckOutput));
            },
            log: Logged.Add);
    }

    [Fact]
    public async Task A_sign_in_runs_nlm_login_then_checks_it()
    {
        var f = new Fakes();
        var outcome = await f.Build().SignInAsync(CancellationToken.None);

        Assert.Equal(SignInOutcome.Restored, outcome.Outcome);
        Assert.Equal(["login", "login --check"], f.Started.Select(s => s.Arguments));
        var start = f.Started[0];
        Assert.Equal(@"C:\tools\nlm.exe", start.FileName);
        Assert.True(start.CreateNoWindow);
        Assert.True(start.RedirectStandardInput); // closed at once: nlm never waits for the keyboard
        Assert.True(start.RedirectStandardOutput);
        Assert.Equal("utf-8", start.Environment["PYTHONIOENCODING"]);
        Assert.Contains("notebooks: nlm | Opening Chrome…", f.Logged);
        Assert.Contains("notebooks: nlm login --check exited 0", f.Logged);

        Assert.Equal(NotebookSignIn.DefaultLimit, f.Limit);
    }

    [Fact]
    public async Task Without_nlm_nothing_starts_and_the_install_command_is_given()
    {
        var f = new Fakes { Tool = null };
        var outcome = await f.Build().SignInAsync(CancellationToken.None);
        Assert.Equal(SignInOutcome.ToolMissing, outcome.Outcome);
        Assert.Contains(NotebookAuth.InstallCommand, outcome.Message);
        Assert.Empty(f.Started);
    }

    [Fact]
    public async Task A_closed_sign_in_is_cancelled_and_a_late_one_timed_out_and_neither_is_checked()
    {
        var cancelled = new Fakes { Exit = 1 };
        Assert.Equal(SignInOutcome.Cancelled, (await cancelled.Build().SignInAsync(CancellationToken.None)).Outcome);
        Assert.DoesNotContain(cancelled.Started, st => st.Arguments == "login --check");

        var late = new Fakes { Exit = null }; // stopped at the time limit
        Assert.Equal(SignInOutcome.TimedOut, (await late.Build().SignInAsync(CancellationToken.None)).Outcome);
        Assert.DoesNotContain(late.Started, st => st.Arguments == "login --check");
    }

    [Fact]
    public async Task A_login_that_fails_its_check_is_invalid()
    {
        var f = new Fakes { CheckExit = 2, CheckOutput = ["✗ Authentication failed: Authentication expired."] };
        var outcome = await f.Build().SignInAsync(CancellationToken.None);
        Assert.Equal(SignInOutcome.Invalid, outcome.Outcome);
        Assert.Contains("Authentication expired", outcome.Message);
    }

    [Fact]
    public async Task Nlm_blocked_by_RedirectionGuard_is_a_failure_that_says_what_to_do()
    {
        // 2026-12-05: started by the per-user installer, the app passed RedirectionGuard on to nlm (uv's junction refused).
        var signIn = new NotebookSignIn(findTool: () => "nlm", run: (_, _, _) => Task.FromResult(new ProcessRun(103,
            ["did not find executable at 'C:/Users/u/AppData/Roaming/uv/python/cpython-3.13-windows-x86_64-none/python.exe': The path cannot be traversed because it contains an untrusted mount point."])));
        var outcome = await signIn.SignInAsync(CancellationToken.None);
        Assert.Equal(SignInOutcome.Failed, outcome.Outcome);
        Assert.Contains("menu Démarrer", outcome.Message);
    }

    [Fact]
    public async Task A_cancelled_sign_in_is_cancelled()
    {
        using var cts = new CancellationTokenSource();
        var signIn = new NotebookSignIn(findTool: () => "nlm",
            run: async (_, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return new ProcessRun(0, []); });
        var running = signIn.SignInAsync(cts.Token);
        cts.Cancel();
        Assert.Equal(SignInOutcome.Cancelled, (await running).Outcome);
    }

    [Fact]
    public async Task The_real_runner_never_waits_for_the_keyboard_and_stops_at_once_when_cancelled()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pa-vc-signin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // A prompt: with stdin closed it reads end-of-file and the script goes on at once.
            // The same script stands for « login » and « login --check ».
            var prompt = Path.Combine(dir, "prompt.cmd");
            File.WriteAllText(prompt, "@echo off" + Environment.NewLine + "set /p ANSWER=Press Enter" + Environment.NewLine
                + "echo answered" + Environment.NewLine + "exit /b 0" + Environment.NewLine);
            var logged = new List<string>();
            var signIn = new NotebookSignIn(
                findTool: () => prompt, limit: TimeSpan.FromSeconds(20), log: logged.Add);
            var watch = Stopwatch.StartNew();
            Assert.Equal(SignInOutcome.Restored, (await signIn.SignInAsync(CancellationToken.None)).Outcome);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
            Assert.Contains(logged, l => l.Contains("answered"));

            // Cancelled while it runs: stopped at once, children included.
            var slow = Path.Combine(dir, "nlm.cmd");
            File.WriteAllText(slow, "@ping -n 30 127.0.0.1 >nul" + Environment.NewLine);
            using var cts = new CancellationTokenSource();
            var stopped = new NotebookSignIn(findTool: () => slow);
            watch.Restart();
            var running = stopped.SignInAsync(cts.Token);
            await Task.Delay(500);
            cts.Cancel();
            Assert.Equal(SignInOutcome.Cancelled, (await running).Outcome);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task The_real_runner_stops_a_process_at_the_time_limit()
    {
        // A stand-in for nlm that would run for half a minute: the limit stops it, children included.
        var dir = Path.Combine(Path.GetTempPath(), "pa-vc-signin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var script = Path.Combine(dir, "nlm.cmd");
        File.WriteAllText(script, "@ping -n 30 127.0.0.1 >nul" + Environment.NewLine);
        try
        {
            var signIn = new NotebookSignIn(
                findTool: () => script, limit: TimeSpan.FromMilliseconds(500));
            var watch = Stopwatch.StartNew();
            var outcome = await signIn.SignInAsync(CancellationToken.None);
            Assert.Equal(SignInOutcome.TimedOut, outcome.Outcome);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
