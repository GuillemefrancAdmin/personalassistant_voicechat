using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Core.Updates;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>A component of « À propos », read aloud as its name, version and licence.</summary>
public sealed record AboutComponent(string Name, string Version, string Licence, string Url)
{
    public override string ToString() => string.Format(Strings.About_ComponentSpoken, Name, Version, Licence);

    /// <summary>The name of its link button: « Ouvrir le site de NAudio ».</summary>
    public string OpenName => string.Format(Strings.About_OpenComponent_Name, Name);
}

/// <summary>A version of the changelog shown in « À propos », read aloud as its title.</summary>
public sealed record AboutVersion(string Title, IReadOnlyList<string> Lines)
{
    public override string ToString() => Title;
}

/// <summary>What changed and what the app is: the « Nouveautés » banner on the first start of a newer version (once, never
/// on the very first start) and Outils › « À propos » (version, licence, components, repository, changelog). Both read
/// <c>CHANGELOG.md</c> and <c>THIRD-PARTY-NOTICES.md</c> next to the exe (Core's <see cref="ChangelogReader"/> and
/// <see cref="ThirdPartyNotices"/>).</summary>
public sealed partial class MainViewModel
{
    /// <summary>« À propos »: a tool of Outils.</summary>
    public const string AboutView = "about";

    /// <summary>The licence's file next to the exe.</summary>
    public const string LicenceFileName = "LICENSE";

    private string _lastSeenVersion = "";
    private string _docsDirectory = AppContext.BaseDirectory;
    private bool _aboutLoaded;

    /// <summary>The version the banner shows, or null when it is not shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWhatsNew), nameof(WhatsNewTitle))]
    public partial string? WhatsNewVersion { get; private set; }

    /// <summary>That version's changelog lines.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> WhatsNewLines { get; private set; } = [];

    public bool ShowWhatsNew => WhatsNewVersion is not null;

    public string WhatsNewTitle => string.Format(Strings.WhatsNew_Title, WhatsNewVersion);

    public bool AboutActive => ToolsView == AboutView;

    /// <summary>« Version 0.2.0 (build 0.2.0+4c5a8e1) ».</summary>
    public string AboutVersionText => string.Format(Strings.About_Version, AppVersion, AppBuild);

    /// <summary>The repository's page on GitHub.</summary>
    public string RepositoryUrl => "https://github.com/" + Settings.GitHubUpdateRepo;

    /// <summary>The components of THIRD-PARTY-NOTICES.md (read when « À propos » first opens).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AboutComponent> AboutComponents { get; private set; } = [];

    /// <summary>Every version of CHANGELOG.md, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AboutVersion> AboutChangelog { get; private set; } = [];

    /// <summary>Said when a file is missing (a development copy run outside its build folder).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAboutMissing))]
    public partial string AboutMissing { get; private set; } = "";

    public bool HasAboutMissing => AboutMissing.Length > 0;

    /// <summary>At start: shows « Nouveautés » when this version is newer than the last one started here and the computer
    /// was already set up, then remembers this version.</summary>
    private void InitWhatsNew(string? lastSeen, bool setupDone, string? docsDirectory)
    {
        _docsDirectory = docsDirectory ?? AppContext.BaseDirectory;
        _lastSeenVersion = AppVersion;
        if (lastSeen != AppVersion) QueueSave();
        if (!WhatsNew.ShouldShow(AppVersion, lastSeen, setupDone)) return;
        if (ChangelogReader.Section(ChangelogReader.ReadFile(Path.Combine(_docsDirectory, ChangelogReader.FileName)), AppVersion) is not { } section)
        {
            AppLog.Write($"whats new: {AppVersion} after {lastSeen ?? "an older version"}, but CHANGELOG.md has no section for it");
            return;
        }
        AppLog.Write($"whats new: {AppVersion} after {lastSeen ?? "an older version"}: shown once");
        WhatsNewLines = section.Lines;
        WhatsNewVersion = section.Version;
        Post(() => Report("whats_new_shown", new { version = section.Version, lines = section.Lines }));
    }

    /// <summary>« Fermer » of the banner: it does not come back for this version.</summary>
    [RelayCommand]
    private void DismissWhatsNew()
    {
        if (WhatsNewVersion is null) return;
        WhatsNewVersion = null;
        WhatsNewLines = [];
    }

    /// <summary>« Tout voir dans À propos » of the banner: Outils on « À propos ».</summary>
    [RelayCommand]
    private void ShowWhatsNewInAbout()
    {
        DismissWhatsNew();
        OpenTool(AboutView);
    }

    /// <summary>Reads the changelog and the notices (again when they were missing).</summary>
    private void LoadAbout()
    {
        if (_aboutLoaded) return;
        var changelog = ChangelogReader.ReadFile(Path.Combine(_docsDirectory, ChangelogReader.FileName));
        var notices = ChangelogReader.ReadFile(Path.Combine(_docsDirectory, ThirdPartyNotices.FileName));
        AboutChangelog = ChangelogReader.Parse(changelog)
            .Select(s => new AboutVersion(s.Date.Length > 0 ? string.Format(Strings.About_VersionDated, s.Version, s.Date) : s.Version, s.Lines))
            .ToList();
        AboutComponents = ThirdPartyNotices.Parse(notices)
            .Select(c => new AboutComponent(c.Name, c.Version, c.Licence, c.Url))
            .ToList();
        var missing = new List<string>();
        if (changelog is null) missing.Add(ChangelogReader.FileName);
        if (notices is null) missing.Add(ThirdPartyNotices.FileName);
        AboutMissing = missing.Count == 0 ? "" : string.Format(Strings.About_Missing, string.Join(", ", missing), _docsDirectory);
        _aboutLoaded = missing.Count == 0;
    }

    /// <summary>The repository link of « À propos »: GitHub in the default browser.</summary>
    [RelayCommand]
    private void OpenRepository() => OpenLink(RepositoryUrl);

    /// <summary>A component's project link of « À propos ».</summary>
    [RelayCommand]
    private void OpenComponent(AboutComponent? component)
    {
        if (component is not null) OpenLink(component.Url);
    }

    /// <summary>The licence link of « À propos »: the LICENSE file next to the exe, else the Apache licence page.</summary>
    [RelayCommand]
    private void OpenLicence()
    {
        var file = Path.Combine(_docsDirectory, LicenceFileName);
        OpenLink(File.Exists(file) ? file : "https://www.apache.org/licenses/LICENSE-2.0");
    }

    private void OpenLink(string target)
    {
        try { OpenUri(target); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Write($"about: could not open {target}: {e.Message}");
        }
    }
}
