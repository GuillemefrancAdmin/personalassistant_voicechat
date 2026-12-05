using System.Diagnostics;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The window's side of « Connexion Google requise »: the banner follows the proxy's login, « Plus tard » hides
/// it, « Se connecter à Google » signs in once (a second click joins), and the spoken line is said once per session. A
/// real <see cref="MainViewModel"/>; the proxy and the sign-in are fakes.</summary>
public sealed class NotebookSignInCommandTests
{
    private const string Expired = """{"status": "error", "error": "Failed to list notebooks: Authentication expired. Run 'nlm login' in your terminal to re-authenticate."}""";
    private const string Listed = """{"status": "success", "notebooks": [{"id": "114e", "title": "Thermoacoustic Stirling Engine", "source_count": 10}]}""";

    private static async Task Until(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException(what);
            await Task.Delay(20);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
    }

    /// <summary>A sign-in with a fake nlm: the login waits on <paramref name="gate"/> (the user signing in), the check answers
    /// <paramref name="checkExit"/> and then runs <paramref name="onChecked"/> (the proxy sees the shared login).</summary>
    private static NotebookSignIn SignIn(TaskCompletionSource<int?>? gate = null, Action? onChecked = null, List<string>? runs = null,
        int checkExit = 0) => new(
        findTool: () => "nlm",
        run: async (start, _, ct) =>
        {
            runs?.Add(start.Arguments);
            if (start.Arguments == "login")
                return new ProcessRun(gate is not null ? await gate.Task.WaitAsync(ct) : 0, ["Opening Chrome…"]);
            if (checkExit == 0) onChecked?.Invoke();
            return new ProcessRun(checkExit, [checkExit == 0 ? "✓ Authentication valid!" : "✗ Authentication failed: expired"]);
        });

    /// <summary>The window reads the list (as at startup) and waits for the catalog's answer to reach the view.</summary>
    private static async Task ListNow(TestWindow t, Func<bool> done, string what)
    {
        // A refresh already running (the window's own at startup) is joined; ask again until the answer wanted arrives.
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException(what);
            await t.View.RefreshNotebooksAsync();
            await Dispatcher.Yield(DispatcherPriority.Background);
            await Task.Delay(20);
        }
    }

    [Fact]
    public Task An_expired_login_shows_the_banner_and_other_failures_do_not() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var events = new List<string>();
        t.View.Activity += (type, _) => events.Add(type);
        await ListNow(t, () => t.View.NotebooksStatus.StartsWith("le proxy"), "503 reported");
        Assert.Equal(MainViewModel.AuthOk, t.View.NotebooksAuth); // an unreachable proxy is not a login problem
        Assert.False(t.View.ShowSignInBanner);

        t.NotebookTool = name => name == "notebook_list" ? Expired : null;
        await ListNow(t, () => t.View.NotebooksAuth == MainViewModel.AuthExpired, "expired");
        Assert.True(t.View.ShowSignInBanner);
        Assert.Equal(NotebookAuth.ExpiredReason, t.View.NotebooksStatus);
        Assert.False(t.View.NotebooksAvailable);
        Assert.Single(events, e => e == "notebooks_auth_expired");

        t.View.Notebooks = false; // « Carnets NotebookLM » off: nothing to ask for
        Assert.False(t.View.ShowSignInBanner);
        t.View.Notebooks = true;
        t.View.DismissSignInCommand.Execute(null);
        Assert.False(t.View.ShowSignInBanner); // « Plus tard »
        Assert.Equal(MainViewModel.AuthExpired, t.View.NotebooksAuth);
    });

    [Fact]
    public Task Annuler_stops_a_running_sign_in_and_quitting_stops_it_too() => WpfHost.RunAsync(async () =>
    {
        var gate = new TaskCompletionSource<int?>(); // never set: the user never signs in
        var checks = 0;
        using (var t = new TestWindow(notebookSignIn: SignIn(gate, onChecked: () => checks++)))
        {
            t.NotebookTool = name => name == "notebook_list" ? Expired : null;
            await ListNow(t, () => t.View.NotebooksAuth == MainViewModel.AuthExpired, "expired");
            Assert.Equal(SignInOutcome.NoneRunning, (await t.View.CancelSignInAsync()).Outcome);

            var running = t.View.SignInToGoogleAsync();
            Assert.True(t.View.SigningIn); // « Annuler » shows
            await t.View.CancelGoogleSignInCommand.ExecuteAsync(null);
            var outcome = await running;
            Assert.Equal(SignInOutcome.Cancelled, outcome.Outcome);
            Assert.Equal(MainViewModel.AuthExpired, t.View.NotebooksAuth);
            Assert.True(t.View.ShowSignInBanner); // « Se connecter à Google » offered again
            Assert.Equal(0, checks);

            var again = t.View.SignInToGoogleAsync();
            t.View.Dispose(); // the app quits
            Assert.Equal(SignInOutcome.Cancelled, (await again.WaitAsync(TimeSpan.FromSeconds(5))).Outcome);
        }
        Assert.Equal(0, checks);
    });

    [Fact]
    public Task Signing_in_restores_the_notebooks_and_a_second_click_joins() => WpfHost.RunAsync(async () =>
    {
        var gate = new TaskCompletionSource<int?>();
        var runs = new List<string>();
        TestWindow? window = null;
        using var t = window = new TestWindow(notebookSignIn: SignIn(gate,
            onChecked: () => window!.NotebookTool = name => name == "notebook_list" ? Listed : null, runs: runs));
        t.NotebookTool = name => name == "notebook_list" ? Expired : null;
        var events = new List<(string Type, object? Data)>();
        t.View.Activity += (type, data) => events.Add((type, data));
        await ListNow(t, () => t.View.NotebooksAuth == MainViewModel.AuthExpired, "expired");

        var first = t.View.SignInToGoogleAsync();
        var second = t.View.SignInToGoogleAsync();
        Assert.Same(first, second);
        Assert.Equal(MainViewModel.AuthSigningIn, t.View.NotebooksAuth);
        Assert.True(t.View.ShowSignInBanner);
        gate.SetResult(0);
        var outcome = await first;

        Assert.Equal(SignInOutcome.Restored, outcome.Outcome);
        Assert.Single(runs, r => r == "login"); // one browser, not two
        Assert.Contains("login --check", runs);
        lock (t.ToolsCalled) Assert.DoesNotContain(t.ToolsCalled, n => n.Contains("save_auth")); // nothing pushed: the proxy shares the login
        Assert.Equal(MainViewModel.AuthOk, t.View.NotebooksAuth);
        Assert.False(t.View.ShowSignInBanner);
        Assert.True(t.View.NotebooksAvailable);
        Assert.Equal(["Thermoacoustic Stirling Engine"], t.View.NotebookTitles);
        Assert.Contains(events, e => e.Type == "notebooks_sign_in_started");
        var ended = Assert.Single(events, e => e.Type == "notebooks_sign_in_ended");
        Assert.Contains("restored", System.Text.Json.JsonSerializer.Serialize(ended.Data));
        Assert.DoesNotContain(events, e => System.Text.Json.JsonSerializer.Serialize(e.Data).Contains("secret-canary"));
    });

    [Fact]
    public Task A_valid_login_the_proxy_does_not_see_is_not_shared_and_an_invalid_one_is_named() => WpfHost.RunAsync(async () =>
    {
        // The check passes but the proxy still answers « expired »: it does not read this PC's login folder.
        using (var t = new TestWindow(notebookSignIn: SignIn()))
        {
            t.NotebookTool = name => name == "notebook_list" ? Expired : null;
            await ListNow(t, () => t.View.NotebooksAuth == MainViewModel.AuthExpired, "expired");
            var outcome = await t.View.SignInToGoogleAsync();
            Assert.Equal(SignInOutcome.NotShared, outcome.Outcome);
            Assert.Equal(MainViewModel.AuthExpired, t.View.NotebooksAuth);
            Assert.True(t.View.ShowSignInBanner);
            Assert.Contains(".notebooklm-mcp-cli", t.View.SignInBannerText);
        }

        var listedAfter = false;
        using (var t = new TestWindow(notebookSignIn: SignIn(onChecked: () => listedAfter = true, checkExit: 2)))
        {
            t.NotebookTool = name => name == "notebook_list" ? Expired : null;
            await ListNow(t, () => t.View.NotebooksAuth == MainViewModel.AuthExpired, "expired");
            var outcome = await t.View.SignInToGoogleAsync();
            Assert.Equal(SignInOutcome.Invalid, outcome.Outcome);
            Assert.Contains("pas valide", t.View.SignInBannerText);
            Assert.False(listedAfter);
        }
    });

    [Fact]
    public Task The_spoken_line_is_said_once_per_session_and_only_for_notebook_questions() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        Assert.False(t.View.TakeSignInLine("Qu'est-ce que dit mon carnet sur le Stirling ?")); // login fine: nothing to say
        t.NotebookTool = name => name == "notebook_list" ? Expired : null;
        await ListNow(t, () => t.View.NotebooksAuth == MainViewModel.AuthExpired, "expired");

        Assert.False(t.View.TakeSignInLine("Comment volent les avions ?"));
        Assert.True(t.View.TakeSignInLine("Qu'est-ce que dit mon carnet sur le Stirling ?"));
        Assert.False(t.View.TakeSignInLine("Et dans mon carnet de rénovation ?")); // once per session
    });
}
