using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The « Réglages » window: a separate window over the main one, with a page per group of options. It is
/// opened like Outils (<see cref="SettingsWindowRequested"/>, <see cref="NotifySettingsWindow"/>).</summary>
public sealed partial class MainViewModel
{
    public const string ListeningPage = "listening";
    public const string AnswerPage = "answer";
    public const string WebPage = "web";
    public const string AppearancePage = "appearance";
    public const string UpdatesPage = "updates";

    /// <summary>The pages of Réglages, in menu order (what <c>settings_page</c> accepts).</summary>
    public static IReadOnlyList<string> SettingsPages { get; } = [ListeningPage, AnswerPage, WebPage, AppearancePage, UpdatesPage];

    /// <summary>The page Réglages shows, also while the window is closed (remembered while the app runs).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListeningPageActive), nameof(AnswerPageActive), nameof(WebPageActive), nameof(AppearancePageActive),
        nameof(UpdatesPageActive))]
    public partial string SettingsPage { get; private set; } = ListeningPage;

    /// <summary>The Réglages window is open (it reports it through <see cref="NotifySettingsWindow"/>).</summary>
    [ObservableProperty]
    public partial bool SettingsWindowOpen { get; private set; }

    public bool ListeningPageActive => SettingsPage == ListeningPage;
    public bool AnswerPageActive => SettingsPage == AnswerPage;
    public bool WebPageActive => SettingsPage == WebPage;
    public bool AppearancePageActive => SettingsPage == AppearancePage;
    public bool UpdatesPageActive => SettingsPage == UpdatesPage;

    /// <summary>The window asks to be shown (true) or closed (false); <see cref="MainWindow"/> does it.</summary>
    public event Action<bool>? SettingsWindowRequested;

    /// <summary>« Réglages » in the side bar menu and the rail's icon: opens the window, or brings it to the front.</summary>
    [RelayCommand]
    private void OpenSettingsWindow() => SetSettingsWindow(true);

    /// <summary>A page of the window's menu.</summary>
    [RelayCommand]
    private void ShowSettingsPage(string? page) => SelectSettingsPage(page is not null && SettingsPages.Contains(page) ? page : ListeningPage);

    /// <summary>Opens (true) or closes (false) Réglages. Asking for the state it already has does nothing new.</summary>
    internal void SetSettingsWindow(bool open)
    {
        if (open == SettingsWindowOpen && !open) return;
        if (open) RefreshMicrophones(); // « Micro » lists the devices plugged in now
        SettingsWindowRequested?.Invoke(open);
    }

    /// <summary>Selects that page and opens Réglages on it (an agent's <c>settings_page</c>).</summary>
    internal void OpenSettingsPage(string page)
    {
        SelectSettingsPage(page);
        SetSettingsWindow(true);
    }

    internal void SelectSettingsPage(string page)
    {
        if (SettingsPage == page) return;
        SettingsPage = page;
        Report("settings_page_changed", new { page });
    }

    /// <summary>The window says it opened or closed: the state and the events follow, once per real change.</summary>
    internal void NotifySettingsWindow(bool open)
    {
        if (open == SettingsWindowOpen) return;
        SettingsWindowOpen = open;
        Report(open ? "settings_window_opened" : "settings_window_closed", new { page = SettingsPage });
    }

    // ---- What a disabled option says under its label ----

    public string WhisperDisabledReason => Strings.Settings_WhisperOff_Reason;
    /// <summary>The browser itself did not start (not a setting turned off): Réglages says Edge or Chrome is needed.</summary>
    private bool _browserFailed;
    public string BrowseDisabledReason => _browserFailed || string.IsNullOrWhiteSpace(BrowserStatus) ? Strings.Settings_BrowserOff_Reason : Sentence(BrowserStatus);
    public string NotebooksDisabledReason => Sentence(NotebooksStatus);

    /// <summary>A status shown on its own line starts with a capital (« connexion Google expirée » → « Connexion… »).</summary>
    private static string Sentence(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];
    public string AutoUpdateDisabledReason => string.Format(Strings.Settings_UpdatesOff_Reason, PersonalAssistant.VoiceChat.Core.Updates.UpdateChecker.MissingTokenText);

    partial void OnBrowserStatusChanged(string value) => OnPropertyChanged(nameof(BrowseDisabledReason));
    partial void OnNotebooksStatusChanged(string value) => OnPropertyChanged(nameof(NotebooksDisabledReason));
}
