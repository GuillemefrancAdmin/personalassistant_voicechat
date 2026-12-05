using System.IO;
using System.Windows;
using Microsoft.Win32;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.Themes;

/// <summary>The type ramp at Windows' text size. Styles.xaml holds the ramp at 100 %; this puts the same sizes multiplied by
/// the user's « Taille du texte » into the application's resources (which win over the merged defaults), at start and
/// whenever Windows says its settings changed, so every <c>DynamicResource</c> text size follows.</summary>
internal static class TypeScale
{
    private static readonly (string Key, double Size)[] Ramp =
    [
        ("FontSizeCaption", 12), ("FontSizeBody", 14), ("FontSizeBodyLarge", 16), ("FontSizeSubtitle", 20), ("FontSizeTitle", 28),
        ("LineHeightBodyLarge", 27),
    ];

    private static bool _watching;

    /// <summary>The factor in force (1 at the default text size).</summary>
    public static double Factor { get; private set; } = 1;

    public static void Apply()
    {
        var app = Application.Current;
        if (app is null) return;
        Factor = TextScaling.Factor(ReadPercent());
        foreach (var (key, size) in Ramp) app.Resources[key] = size * Factor;
        if (_watching) return;
        _watching = true;
        SystemEvents.UserPreferenceChanged += (_, _) => app.Dispatcher.BeginInvoke(() =>
        {
            var factor = TextScaling.Factor(ReadPercent());
            if (Math.Abs(factor - Factor) > 0.001) Apply();
        });
    }

    private static int? ReadPercent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            return key?.GetValue("TextScaleFactor") is int percent ? percent : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
