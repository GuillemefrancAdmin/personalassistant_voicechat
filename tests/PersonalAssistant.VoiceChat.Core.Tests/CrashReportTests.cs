using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Diagnostics;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class CrashReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pa-crash-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private static Exception Thrown(string message)
    {
        try { throw new InvalidOperationException(message); }
        catch (Exception e) { return e; }
    }

    [Fact]
    public void A_report_holds_the_context_and_no_key_or_token()
    {
        var e = Thrown("call failed with Bearer abc.def-123 and LITELLM_API_KEY=sk-live-0123456789abcdef"); // secret-scan:allow (fake values the redaction must remove)
        string[] log = ["12:00:00.000 send answer", "12:00:01.000 header Authorization: Bearer xyz987", "12:00:02.000 key=mysecretvalue"]; // secret-scan:allow (fake values the redaction must remove)
        var text = CrashReport.Compose(e, CrashReport.Dispatcher, false, "0.1.51", "Windows 11", log, DateTimeOffset.Now, ["mysecretvalue"]);
        Assert.Contains("Version: 0.1.51", text);
        Assert.Contains("Where: dispatcher", text);
        Assert.Contains("Summary: InvalidOperationException: call failed", text);
        Assert.Contains("send answer", text);
        foreach (var secret in new[] { "abc.def-123", "sk-live-0123456789abcdef", "xyz987", "mysecretvalue" }) // secret-scan:allow (fake values the redaction must remove)
            Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void Only_the_last_fifty_log_lines_are_kept()
    {
        var log = Enumerable.Range(1, 80).Select(i => $"line {i:000}").ToList();
        var text = CrashReport.Compose(Thrown("x"), CrashReport.Domain, true, "1", "w", log, DateTimeOffset.Now);
        Assert.DoesNotContain("line 030", text);
        Assert.Contains("line 031", text);
        Assert.Contains("line 080", text);
    }

    [Fact]
    public void A_fatal_report_is_offered_once_and_a_handled_one_never()
    {
        var at = new DateTimeOffset(2026, 12, 5, 21, 0, 0, TimeSpan.FromHours(-5));
        CrashReport.Write(_dir, Thrown("handled"), CrashReport.Dispatcher, false, "1", "w", [], at);
        Assert.Null(CrashReport.FindUnseen(_dir, null)); // shown in the crash window already
        var path = CrashReport.Write(_dir, Thrown("fatal one"), CrashReport.Domain, true, "1", "w", [], at.AddMinutes(1));
        var unseen = CrashReport.FindUnseen(_dir, null);
        Assert.NotNull(unseen);
        Assert.Equal(Path.GetFileName(path), unseen.Name);
        Assert.Equal("InvalidOperationException: fatal one", unseen.Summary);
        Assert.True(unseen.Fatal);
        Assert.Null(CrashReport.FindUnseen(_dir, unseen.Name)); // offered: not again
        Assert.Equal("InvalidOperationException: fatal one", CrashReport.Latest(_dir)!.Summary); // the newest of either kind
    }

    [Fact]
    public void Two_reports_in_the_same_second_both_stay()
    {
        var at = DateTimeOffset.Now;
        var a = CrashReport.Write(_dir, Thrown("a"), CrashReport.Task, false, "1", "w", [], at);
        var b = CrashReport.Write(_dir, Thrown("b"), CrashReport.Task, false, "1", "w", [], at);
        Assert.NotEqual(a, b);
        Assert.True(File.Exists(a) && File.Exists(b));
    }

    [Fact]
    public void The_same_error_more_than_three_times_in_ten_seconds_is_not_survived()
    {
        var clock = new FakeTimeProvider();
        var guard = new CrashGuard(clock);
        var e = Thrown("loop");
        Assert.True(guard.MaySurvive(e));
        Assert.True(guard.MaySurvive(e));
        Assert.True(guard.MaySurvive(e));
        Assert.True(guard.MaySurvive(Thrown("another")));
        Assert.False(guard.MaySurvive(e));
        clock.Advance(TimeSpan.FromSeconds(11));
        Assert.True(guard.MaySurvive(e));
    }
}
