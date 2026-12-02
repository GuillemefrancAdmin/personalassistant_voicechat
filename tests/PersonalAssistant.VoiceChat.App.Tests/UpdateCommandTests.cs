using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Updates;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>What the window's three update commands do: « Vérifier maintenant », « Plus tard » and « Mettre à jour ».
/// A real <see cref="MainViewModel"/> is built on temporary folders with a fake releases' source and an HTTP client
/// that answers 503 without the internet: no GitHub call, no browser, no model, no installer is ever started.</summary>
public sealed class UpdateCommandTests
{
    // Versions newer than the one the tests run in, so a published release always reads as an update.
    private static readonly Version Running = ReleaseVersion.FromAppVersion(MainViewModel.AppVersion) ?? new Version(0, 0, 0);
    private static readonly string Tag = $"v{Running.Major + 5}.1.2";
    private static readonly string VersionText = $"{Running.Major + 5}.1.2";
    private static readonly string NewerTag = $"v{Running.Major + 6}.1.2";
    private static readonly string NewerVersionText = $"{Running.Major + 6}.1.2";

    [Fact]
    public void InstallUpdate_refuses_when_no_version_is_ready()
    {
        using var window = new Window(withReleases: false);
        Assert.False(window.View.UpdatesAvailable);

        window.View.InstallUpdateCommand.Execute(null);

        Assert.Equal(MainViewModel.NoUpdateReadyText, window.View.UpdateError);
        Assert.True(window.View.HasUpdateError);
        Assert.False(window.View.UpdateInstalling);
        Assert.False(window.View.ShowUpdateBanner);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task InstallUpdate_refuses_when_the_ready_installer_is_no_longer_there()
    {
        using var window = new Window(withReleases: true);
        window.Releases.Publish(Tag);
        await window.View.CheckUpdatesAsync();
        Assert.Equal(VersionText, window.View.UpdateReadyVersion);
        Assert.StartsWith(window.Updates, window.Releases.DownloadedTo); // never the user's application data

        File.Delete(window.Releases.DownloadedTo!); // the installer was cleaned up after the check

        Assert.Equal(MainViewModel.NoUpdateReadyText, window.View.BeginInstallUpdate());
        Assert.False(window.View.UpdateInstalling);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task CheckUpdates_checks_once_and_reports_the_ready_version()
    {
        using var window = new Window(withReleases: true);
        window.Releases.Publish(Tag);

        await window.View.CheckUpdatesCommand.ExecuteAsync(null);

        Assert.Equal(1, window.Releases.Checks);
        Assert.Equal(1, window.Releases.Downloads); // the installer came from the fake source, into the test's own folder
        Assert.Equal(VersionText, window.View.UpdateReadyVersion);
        Assert.Equal(UpdateChecker.ReadyText(VersionText), window.View.UpdateStatus);
        Assert.NotNull(window.View.UpdateLastCheck);
        Assert.False(window.View.CheckingUpdates);
        Assert.Contains(VersionText, window.View.UpdateSummary);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task CheckUpdates_says_checks_are_off_without_a_token()
    {
        using var window = new Window(withReleases: false);

        var result = await window.View.CheckUpdatesAsync();

        Assert.Equal(UpdateCheckKind.NotConfigured, result.Kind);
        Assert.Equal(UpdateChecker.MissingTokenText, window.View.UpdateStatus);
        Assert.Equal(UpdateChecker.MissingTokenText, window.View.AutoUpdateTooltip);
        Assert.False(window.View.CheckingUpdates);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task DismissUpdate_hides_the_banner_until_a_newer_version_is_ready()
    {
        using var window = new Window(withReleases: true);
        window.Releases.Publish(Tag);
        await window.View.CheckUpdatesAsync();
        Assert.True(window.View.ShowUpdateBanner);

        window.View.DismissUpdateCommand.Execute(null);

        Assert.False(window.View.ShowUpdateBanner);
        Assert.Equal(VersionText, window.View.UpdateReadyVersion); // only the banner went away, the update is still ready

        window.Releases.Publish(NewerTag);
        await window.View.CheckUpdatesAsync();

        Assert.Equal(NewerVersionText, window.View.UpdateReadyVersion);
        Assert.True(window.View.ShowUpdateBanner);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task The_banner_stays_while_an_installation_waits()
    {
        using var window = new Window(withReleases: true);
        window.Releases.Publish(Tag);
        await window.View.CheckUpdatesAsync();
        window.View.DismissUpdateCommand.Execute(null);
        Assert.False(window.View.ShowUpdateBanner);

        // The state BeginInstallUpdate sets once the installer is on disk; set here so no installer is ever started.
        window.View.UpdateInstalling = true;

        Assert.True(window.View.ShowUpdateBanner);
        Assert.Contains("installation dès que l'assistant a fini", window.View.UpdateBannerText);
        Assert.Equal(0, window.GithubCalls);
    }

    // ---- The harness -------------------------------------------------------------------------------------------

    /// <summary>A real view model on temporary folders. The waveform display keeps the 3D head's model out, an empty
    /// <c>.env</c> keeps the browser, the voice commands' model and the speaker model out (their files are simply absent,
    /// which is reported as unavailable rather than loaded), and the releases' source is <see cref="FakeReleases"/>.
    /// Every folder the constructor writes to is under <c>root</c>, including the ready installer.</summary>
    private sealed class Window : IDisposable
    {
        public readonly FakeReleases Releases = new();
        public int GithubCalls = 0; // the only host the update path could reach
        public readonly MainViewModel View;
        private readonly string root = Path.Combine(Path.GetTempPath(), "pa-vc-update-tests-" + Guid.NewGuid().ToString("N"));
        public readonly string Updates;

        public Window(bool withReleases)
        {
            Updates = Path.Combine(root, "updates");
            Directory.CreateDirectory(root);
            var preferencesPath = Path.Combine(root, "preferences.json");
            File.WriteAllText(preferencesPath, """{ "voiceDisplay": "waveform", "face": false }""");
            var http = new HttpClient(new NeverUsedHandler(this));
            View = new MainViewModel(AppSettings.FromValues(new Dictionary<string, string>()), http, http, preferencesPath,
                appDirectory: Path.Combine(root, "app"), conversationsRoot: Path.Combine(root, "conversations"),
                updateSource: withReleases ? Releases : null, updatesFolder: Path.Combine(root, "updates"));
        }

        public void Dispose()
        {
            View.Dispose();
            try { Directory.Delete(root, true); }
            catch (Exception) { } // a leftover temporary folder must not fail a test
        }
    }

    /// <summary>A published release whose installer stays in memory: the bytes and their SHA-256, given the way GitHub's
    /// asset <c>digest</c> gives it. Nothing goes over the network.</summary>
    private sealed class FakeReleases : IReleaseSource
    {
        private readonly byte[] installer = Encoding.ASCII.GetBytes("not a real installer");
        private ReleaseCheck latest = new(ReleaseStatus.NotFound, null, "aucune version publiée");

        public int Checks = 0;
        public int Downloads = 0;
        public string? DownloadedTo;

        public void Publish(string tag)
        {
            var name = $"PersonalAssistantVoiceChat-Setup-{tag[1..]}.exe";
            var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(installer));
            latest = new(ReleaseStatus.Ok, new GitHubRelease(tag, ReleaseVersion.FromTag(tag),
                new[] { new ReleaseAsset(1, name, installer.Length, digest) }), null);
        }

        public Task<ReleaseCheck> GetLatestAsync(CancellationToken ct)
        {
            Checks++;
            return Task.FromResult(latest);
        }

        public async Task<DownloadOutcome> DownloadAsync(ReleaseAsset asset, string path, CancellationToken ct)
        {
            Downloads++;
            DownloadedTo = path;
            await File.WriteAllBytesAsync(path + ".partial", installer, ct).ConfigureAwait(false);
            File.Move(path + ".partial", path, overwrite: true);
            return new(ReleaseStatus.Ok, null);
        }

        public Task<string?> ReadTextAsync(ReleaseAsset asset, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    /// <summary>Answers every request with 503, never reaching the internet, and counts the requests to GitHub's API: the
    /// only host the update path could reach. The assistant's own warm-up probe of the local LLM goes through here as
    /// well, which is why the count is scoped to GitHub rather than to "any request at all".</summary>
    private sealed class NeverUsedHandler(Window owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.Host == "api.github.com") owner.GithubCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
