using System.Windows;
using Microsoft.Win32;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.Themes;

/// <summary>Puts the chosen theme on screen: swaps the colour tokens (Tokens.Dark.xaml / Tokens.Light.xaml, merged first in
/// the application's resources) and Fluent's own theme, so every window changes at once. « Système » follows the Windows app
/// mode, including when Windows changes it while the app runs.</summary>
internal static class ThemeService
{
    private static string _choice = ThemeChoices.System;
    private static bool _watching;

    /// <summary>The theme shown now: "dark" or "light".</summary>
    public static string Applied { get; private set; } = ThemeChoices.Dark;

    /// <summary>Raised on the UI thread after the tokens were swapped, with the theme now shown.</summary>
    public static event Action<string>? AppliedChanged;

    /// <summary>Shows <paramref name="choice"/> ("system", "dark" or "light"), and, for « Système », keeps following Windows.</summary>
    public static void Apply(string choice)
    {
        _choice = ThemeChoices.Resolve(choice);
        if (!_watching)
        {
            _watching = true;
            SystemEvents.UserPreferenceChanged += OnWindowsPreferenceChanged;
        }
        Refresh();
    }

    private static void OnWindowsPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_choice != ThemeChoices.System || e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)) return;
        Application.Current?.Dispatcher.BeginInvoke(Refresh);
    }

    private static void Refresh()
    {
        var app = Application.Current;
        if (app is null) return;
        var applied = ThemeChoices.Applied(_choice, WindowsTheme.UsesLightApps());
        var merged = app.Resources.MergedDictionaries;
        var at = IndexOfTokens(merged);
        if (applied == Applied && at >= 0 && IsTokens(merged[at], applied))
        {
            AppliedChanged?.Invoke(applied); // same colours: windows still re-apply their frame (the backdrop may have changed)
            return;
        }
        var tokens = new ResourceDictionary
        {
            Source = new Uri($"/PersonalAssistant.VoiceChat.App;component/Themes/Tokens.{(applied == ThemeChoices.Light ? "Light" : "Dark")}.xaml", UriKind.Relative),
        };
        // Replaced where it is, not inserted first: Fluent's own dictionary (added by ThemeMode) sits among them, and the last
        // dictionary that defines a key wins.
        if (at >= 0) merged[at] = tokens;
        else merged.Insert(0, tokens);
        app.ThemeMode = applied == ThemeChoices.Light ? ThemeMode.Light : ThemeMode.Dark;
        Applied = applied;
        AppliedChanged?.Invoke(applied);
    }

    private static int IndexOfTokens(IList<ResourceDictionary> merged)
    {
        for (var i = 0; i < merged.Count; i++)
            if (merged[i].Source?.OriginalString.Contains("Tokens.", StringComparison.Ordinal) == true) return i;
        return -1;
    }

    private static bool IsTokens(ResourceDictionary dictionary, string applied) =>
        dictionary.Source?.OriginalString.EndsWith($"Tokens.{(applied == ThemeChoices.Light ? "Light" : "Dark")}.xaml", StringComparison.Ordinal) == true;
}
