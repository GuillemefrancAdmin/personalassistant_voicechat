using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Updates;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Updates: versions published on GitHub are found, downloaded and verified (<see cref="UpdateChecker"/>), offered in
/// a banner, and installed on « Mettre à jour » (or an agent's <c>install_update</c>): once nothing is recorded, generated,
/// spoken or replayed, the installer starts silently with <c>/UPDATE</c> and the app quits; the installer starts the new
/// version.</summary>
public partial class MainViewModel
{
    public const string InstallerArguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE";
    public const string NoUpdateReadyText = "aucune mise à jour prête";

    private UpdateChecker _updates = null!;
    /// <summary>« Plus tard » hides the banner for the version shown, until the next start or a newer version.</summary>
    private readonly UpdateBanner _banner = new();

    public static string UpdatesFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PersonalAssistantVoiceChat", "updates");

    private void InitUpdates(UserPreferences prefs, IReleaseSource? source, string? folder)
    {
        AutoUpdate = prefs.AutoUpdate;
        // A source given from outside (a test's fake) replaces GitHub's; the folder moves with it so nothing is
        // downloaded into the user's application data.
        if (source is null && Settings.UpdatesConfigured)
        {
            // Redirects are followed by the caller, not the client, so the token never goes to the signed storage
            // address (see HttpClients.Releases).
            source = new GitHubReleaseClient(HttpClients.Releases(), Settings.GitHubUpdateRepo, Settings.GitHubUpdateToken);
        }
        var running = Core.Updates.ReleaseVersion.FromAppVersion(AppVersion) ?? new Version(0, 0, 0);
        _updates = new UpdateChecker(source, running, folder ?? UpdatesFolder, _time, () => AutoUpdate,
            TimeSpan.FromHours(Settings.UpdateCheckHours), AppLog.Write);
        _updates.UpdateReady += ready => Post(() =>
        {
            Report("update_available", new { version = ready.Version });
            RefreshUpdates();
        });
        _updates.StateChanged += () => Post(RefreshUpdates);
        if (!_updates.Configured) AppLog.Write("update: checks off (GITHUB_UPDATE_TOKEN is empty)");
        _updates.Start();
    }

    /// <summary>« Vérifier les mises à jour » (remembered, shared by the computer, on by default).</summary>
    [ObservableProperty]
    public partial bool AutoUpdate { get; set; } = true;

    partial void OnAutoUpdateChanged(bool value)
    {
        AppLog.Write($"update: automatic checks {(value ? "on" : "off")}");
        QueueSave();
    }

    /// <summary>A token is set: the option can be used.</summary>
    public bool UpdatesAvailable => _updates?.Configured == true;

    public string AutoUpdateTooltip => UpdatesAvailable
        ? string.Format(Strings.Updates_ChercheUneNouvelleVersion1, Settings.UpdateCheckHours)
        : UpdateChecker.MissingTokenText;

    /// <summary>The version ready to install, or null.</summary>
    public string? UpdateReadyVersion => _updates?.Ready?.Version;

    public bool ShowUpdateBanner => _banner.Shows(UpdateReadyVersion, UpdateInstalling);

    public string UpdateBannerText => UpdateInstalling
        ? string.Format(Strings.Updates_VersionInstallationDesQueL, UpdateReadyVersion)
        : UpdateChecker.ReadyText(UpdateReadyVersion ?? "");

    /// <summary>« Mettre à jour » was pressed (or install_update called): waiting for a quiet moment, then installing.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowUpdateBanner), nameof(UpdateBannerText))]
    public partial bool UpdateInstalling { get; set; }

    /// <summary>Why the installer could not start (shown in the banner), or empty.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdateError))]
    public partial string UpdateError { get; set; } = "";

    public bool HasUpdateError => UpdateError.Length > 0;

    [ObservableProperty]
    public partial bool CheckingUpdates { get; set; }

    /// <summary>The last check's outcome: « À jour », « Version x.y.z prête », the error, or why checks are off.</summary>
    public string? UpdateStatus => _updates is null ? null
        : _updates.LastStatus ?? (_updates.Configured ? null : UpdateChecker.MissingTokenText);

    public DateTimeOffset? UpdateLastCheck => _updates?.LastCheck;

    /// <summary>Réglages' line: the running version, the last check and its outcome.</summary>
    public string UpdateSummary
    {
        get
        {
            var text = string.Format(Strings.Main_Version, AppVersion);
            if (UpdateLastCheck is { } at) text += string.Format(Strings.Updates_VerifieLe, at.ToLocalTime());
            if (UpdateStatus is { } status) text += $" · {status}";
            return text;
        }
    }

    private void RefreshUpdates()
    {
        foreach (var name in new[]
                 {
                     nameof(UpdateReadyVersion), nameof(ShowUpdateBanner), nameof(UpdateBannerText), nameof(UpdateStatus),
                     nameof(UpdateLastCheck), nameof(UpdateSummary), nameof(UpdatesAvailable), nameof(AutoUpdateTooltip),
                 })
            OnPropertyChanged(new PropertyChangedEventArgs(name));
    }

    /// <summary>« Vérifier maintenant » (and check_updates): a check at once, the option on or off.</summary>
    [RelayCommand]
    private Task CheckUpdates() => CheckUpdatesAsync();

    internal async Task<UpdateCheckResult> CheckUpdatesAsync()
    {
        CheckingUpdates = true;
        try { return await _updates.CheckNowAsync(CancellationToken.None); }
        finally
        {
            CheckingUpdates = false;
            RefreshUpdates();
        }
    }

    /// <summary>« Plus tard »: the banner goes away until the next start or a newer version.</summary>
    [RelayCommand]
    private void DismissUpdate()
    {
        _banner.Dismiss(UpdateReadyVersion);
        RefreshUpdates();
    }

    /// <summary>« Mettre à jour ».</summary>
    [RelayCommand]
    private void InstallUpdate()
    {
        if (BeginInstallUpdate() is { } refusal) UpdateError = refusal;
    }

    /// <summary>Starts the update (the window's button and install_update): reports <c>update_installing</c> at once, then waits
    /// for a quiet moment, saves the preferences, starts the installer and quits. Null when started, else why not.</summary>
    internal string? BeginInstallUpdate()
    {
        if (_updates.Ready is not { } ready || !File.Exists(ready.InstallerPath)) return NoUpdateReadyText;
        if (UpdateInstalling) return null; // already waiting
        UpdateError = "";
        UpdateInstalling = true;
        AppLog.Write($"update: install {ready.Version} requested");
        Report("update_installing", new { version = ready.Version });
        _ = InstallWhenQuietAsync(ready);
        return null;
    }

    private async Task InstallWhenQuietAsync(ReadyUpdate ready)
    {
        await Task.Delay(250); // an agent's install_update answers before the app quits
        string? waitingFor = null;
        while (UpdateBlocker() is { } blocker)
        {
            if (blocker != waitingFor) AppLog.Write($"update: waiting ({blocker})");
            waitingFor = blocker;
            await Task.Delay(500);
        }
        SavePreferences();
        try
        {
            AppLog.Write($"update: starting {ready.InstallerPath} {InstallerArguments}");
            Process.Start(new ProcessStartInfo(ready.InstallerPath, InstallerArguments) { UseShellExecute = false });
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Write($"update: the installer did not start: {e.Message}");
            UpdateInstalling = false;
            UpdateError = string.Format(Strings.Updates_LInstallateurNAPas, e.Message);
            Report("update_failed", new { version = ready.Version, error = e.Message });
            RefreshUpdates();
            return;
        }
        Quit();
    }

    /// <summary>Why the update must wait (a short code), or null when nothing is recorded, generated, spoken or replayed and no
    /// registration, enrolment or onboarding is open.</summary>
    internal string? UpdateBlocker()
    {
        if (IsRecording || VadState == VadState.Speech) return "recording";
        if (IsProcessing) return "generating";
        if (IsSpeaking || _speech.IsSpeaking) return "speaking";
        if (IsReplaying) return "replaying";
        if (RegistrationOpen) return "registration";
        if (OnboardingOpen) return "onboarding";
        if (IsEnrolling) return "enrolment";
        if (IsTrainingCommands) return "training";
        return null;
    }
}
