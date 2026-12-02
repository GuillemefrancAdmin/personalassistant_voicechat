using System.IO;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.ViewModels;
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
        using var window = new TestWindow(withReleases: false);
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
        using var window = new TestWindow(withReleases: true);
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
        using var window = new TestWindow(withReleases: true);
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
        using var window = new TestWindow(withReleases: false);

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
        using var window = new TestWindow(withReleases: true);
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
        using var window = new TestWindow(withReleases: true);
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
}
