using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.Core.Diagnostics;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Unexpected errors: the crash window after an error the app survived, the banner after one it did not (offered
/// once, at the next start), and a report shown in Outils › Journal. The reports are Core's <see cref="CrashReport"/>
/// files next to the log; <see cref="App"/> writes them.</summary>
public sealed partial class MainViewModel
{
    private string? _lastCrashOffered;

    /// <summary>Where the crash reports are (next to the log).</summary>
    public string CrashDirectory { get; private set; } = AppLog.Directory;

    /// <summary>The latest crash known in this run: the one the window showed, or the one found at start.</summary>
    [ObservableProperty]
    public partial CrashInfo? LastCrash { get; private set; }

    /// <summary>The report the crash window shows (keys removed), or "".</summary>
    [ObservableProperty]
    public partial string CrashText { get; private set; } = "";

    /// <summary>The report found at start, offered by the banner until « Voir le rapport » or « Ignorer ».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCrashBanner))]
    public partial CrashInfo? CrashBanner { get; private set; }

    public bool ShowCrashBanner => CrashBanner is not null;

    /// <summary>Outils › Journal shows this report instead of the log (« Voir le rapport », « Ouvrir le journal »).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(JournalShowsReport), nameof(JournalShowsLog))]
    public partial string? JournalReport { get; private set; }

    [ObservableProperty]
    public partial string JournalReportName { get; private set; } = "";

    public bool JournalShowsReport => JournalReport is not null;
    public bool JournalShowsLog => JournalReport is null;

    /// <summary>The crash window asks to be shown (true) or closed (false); <see cref="MainWindow"/> does it.</summary>
    public event Action<bool>? CrashWindowRequested;

    /// <summary>How « Copier le rapport » reaches the clipboard (replaced in tests).</summary>
    internal Action<string> SetClipboard { get; set; } = text => System.Windows.Clipboard.SetText(text);

    private void InitCrash(string? lastOffered)
    {
        _lastCrashOffered = lastOffered;
        if (CrashReport.FindUnseen(CrashDirectory, lastOffered) is not { } unseen) return;
        AppLog.Write($"crash: the last run ended with an error ({unseen.Name}): offered once");
        CrashBanner = unseen;
        LastCrash = unseen;
        _lastCrashOffered = unseen.Name;
        QueueSave();
        Post(() => Report("crash_reported", new { time = unseen.Time, summary = unseen.Summary, fatal = true, report = unseen.Name }));
    }

    /// <summary>A crash report was just written: the window shows it when the app goes on after an error on the window's
    /// thread; an error of a background task is only reported.</summary>
    internal void ReportCrash(string path, bool showWindow)
    {
        var info = new CrashInfo(path, _time.GetLocalNow(), "", Fatal: false);
        try
        {
            info = CrashReport.Latest(CrashDirectory) is { } latest && latest.Path == path ? latest : info;
            if (showWindow) CrashText = CrashReport.Read(path, Secrets);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CrashText = e.Message;
        }
        LastCrash = info;
        Report("crash_reported", new { time = info.Time, summary = info.Summary, fatal = false, report = info.Name });
        if (showWindow) CrashWindowRequested?.Invoke(true);
    }

    /// <summary>The latest report as text, keys removed (get_crash_report), or null when there is none.</summary>
    internal string? LatestCrashReportText() =>
        CrashReport.Latest(CrashDirectory) is { } latest ? CrashReport.Read(latest.Path, Secrets) : null;

    /// <summary>« Continuer »: closes the crash window; the app goes on.</summary>
    [RelayCommand]
    private void ContinueAfterCrash() => CrashWindowRequested?.Invoke(false);

    /// <summary>« Redémarrer » of the crash window: starts over as « Redémarrer » does elsewhere.</summary>
    [RelayCommand]
    private void RestartAfterCrash()
    {
        CrashWindowRequested?.Invoke(false);
        Restart();
    }

    /// <summary>« Ouvrir le journal » of the crash window: Outils › Journal on the report.</summary>
    [RelayCommand]
    private void OpenCrashInJournal()
    {
        CrashWindowRequested?.Invoke(false);
        if (LastCrash is { } crash) ShowReportInJournal(crash.Path);
        else OpenTool(LogView);
    }

    /// <summary>« Copier le rapport »: the report, keys removed, on the clipboard.</summary>
    [RelayCommand]
    private void CopyCrashReport()
    {
        try { SetClipboard(CrashText); }
        catch (System.Runtime.InteropServices.ExternalException) { } // the clipboard is momentarily locked by another app
    }

    /// <summary>« Voir le rapport » of the banner.</summary>
    [RelayCommand]
    private void ViewCrashReport()
    {
        if (CrashBanner is not { } crash) return;
        CrashBanner = null;
        ShowReportInJournal(crash.Path);
    }

    /// <summary>« Ignorer » of the banner.</summary>
    [RelayCommand]
    private void DismissCrashBanner() => CrashBanner = null;

    /// <summary>« Revenir au journal »: the log again in Journal.</summary>
    [RelayCommand]
    private void ShowLogInJournal()
    {
        JournalReport = null;
        JournalReportName = "";
        RefreshLog();
    }

    private void ShowReportInJournal(string path)
    {
        try { JournalReport = CrashReport.Read(path, Secrets); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { JournalReport = e.Message; }
        JournalReportName = string.Format(Strings.Crash_ReportName, Path.GetFileName(path));
        OpenTool(LogView);
    }
}
