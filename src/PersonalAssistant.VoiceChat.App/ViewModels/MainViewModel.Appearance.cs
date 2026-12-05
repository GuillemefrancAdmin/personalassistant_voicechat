using CommunityToolkit.Mvvm.ComponentModel;
using PersonalAssistant.VoiceChat.App.Themes;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>How the window looks: the theme. See the app-appearance capability.</summary>
public sealed partial class MainViewModel
{
    /// <summary>« Thème »: "system" (follows the Windows app mode), "dark" or "light". Shared by the computer, remembered.</summary>
    [ObservableProperty]
    public partial string Theme { get; set; } = ThemeChoices.System;

    /// <summary>The choices offered by « Thème ».</summary>
    public IReadOnlyList<ThemeChoice> ThemeOptions => ThemeChoices.All;

    /// <summary>The theme shown now, "dark" or "light" (what « Système » resolves to).</summary>
    public string ThemeApplied => ThemeChoices.Applied(Theme, WindowsTheme.UsesLightApps());

    partial void OnThemeChanged(string value)
    {
        OnPropertyChanged(nameof(ThemeApplied));
        QueueSave();
    }

    /// <summary>Windows changed its app mode while « Système » is chosen: the theme shown may have changed.</summary>
    public void RefreshThemeApplied() => OnPropertyChanged(nameof(ThemeApplied));
}
