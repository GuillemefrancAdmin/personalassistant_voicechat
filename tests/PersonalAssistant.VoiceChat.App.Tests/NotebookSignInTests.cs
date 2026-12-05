using System.Diagnostics;
using System.IO;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>« Se connecter à Google »: each way it can end, with a fake <c>nlm</c>, fake cookies and a fake proxy.
/// No process is started and nothing goes over the network.</summary>
public sealed class NotebookSignInTests
{
    private const string Cookies = """[{"name": "SID", "value": "secret-canary", "domain": ".google.com"}]""";

    private sealed class Fakes
    {
        public string? Tool = @"C:\tools\nlm.exe";
        public int? Exit = 0;
        public string? CookiesJson = Cookies;
        public SaveTokensResult Save = new(true, false, null);
        public readonly List<ProcessStartInfo> Started = [];
        public readonly List<string> Sent = [];
        public TimeSpan? Limit;

        public NotebookSignIn Build() => new(
            (header, _) => { Sent.Add(header); return Task.FromResult(Save); },
            () => Tool,
            (start, limit, _) => { Started.Add(start); Limit = limit; return Task.FromResult(Exit); },
            () => CookiesJson);
    }

    [Fact]
    public async Task A_sign_in_runs_nlm_login_and_pushes_the_cookies()
    {
        var f = new Fakes();
        var outcome = await f.Build().SignInAsync(CancellationToken.None);

        Assert.Equal(SignInOutcome.Restored, outcome.Outcome);
        var start = Assert.Single(f.Started);
        Assert.Equal(@"C:\tools\nlm.exe", start.FileName);
        Assert.Equal("login", start.Arguments);
        Assert.True(start.CreateNoWindow);
        Assert.Equal(NotebookSignIn.DefaultLimit, f.Limit);
        Assert.Equal("SID=secret-canary", Assert.Single(f.Sent));
        Assert.DoesNotContain("secret-canary", outcome.Message);
    }

    [Fact]
    public async Task Without_nlm_nothing_starts_and_the_install_command_is_given()
    {
        var f = new Fakes { Tool = null };
        var outcome = await f.Build().SignInAsync(CancellationToken.None);
        Assert.Equal(SignInOutcome.ToolMissing, outcome.Outcome);
        Assert.Contains(NotebookAuth.InstallCommand, outcome.Message);
        Assert.Empty(f.Started);
        Assert.Empty(f.Sent);
    }

    [Fact]
    public async Task A_closed_sign_in_is_cancelled_and_a_late_one_timed_out_and_neither_sends_anything()
    {
        var cancelled = new Fakes { Exit = 1 };
        Assert.Equal(SignInOutcome.Cancelled, (await cancelled.Build().SignInAsync(CancellationToken.None)).Outcome);
        Assert.Empty(cancelled.Sent);

        var late = new Fakes { Exit = null }; // stopped at the time limit
        Assert.Equal(SignInOutcome.TimedOut, (await late.Build().SignInAsync(CancellationToken.None)).Outcome);
        Assert.Empty(late.Sent);
    }

    [Fact]
    public async Task A_proxy_that_does_not_allow_the_tool_is_named_and_other_failures_are_failed()
    {
        var refused = new Fakes { Save = new(false, true, "HTTP 403: not allowed") };
        var outcome = await refused.Build().SignInAsync(CancellationToken.None);
        Assert.Equal(SignInOutcome.ProxyRefused, outcome.Outcome);
        Assert.Contains("save_auth_tokens", outcome.Message);

        var noCookies = new Fakes { CookiesJson = null };
        Assert.Equal(SignInOutcome.Failed, (await noCookies.Build().SignInAsync(CancellationToken.None)).Outcome);
        Assert.Empty(noCookies.Sent);

        var broken = new Fakes { CookiesJson = "not json" };
        Assert.Equal(SignInOutcome.Failed, (await broken.Build().SignInAsync(CancellationToken.None)).Outcome);

        var rejected = new Fakes { Save = new(false, false, "invalid cookies") };
        var failed = await rejected.Build().SignInAsync(CancellationToken.None);
        Assert.Equal(SignInOutcome.Failed, failed.Outcome);
        Assert.Contains("invalid cookies", failed.Message);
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
            var signIn = new NotebookSignIn((_, _) => Task.FromResult(new SaveTokensResult(true, false, null)),
                findTool: () => script, readCookies: () => null, limit: TimeSpan.FromMilliseconds(500));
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
