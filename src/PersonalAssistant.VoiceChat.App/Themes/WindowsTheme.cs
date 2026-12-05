using System.IO;
using Microsoft.Win32;

namespace PersonalAssistant.VoiceChat.App.Themes;

/// <summary>What Windows says about colours and effects, read from the user's registry settings.</summary>
internal static class WindowsTheme
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Windows' app mode is light (« Mode des applications »); dark when it cannot be read.</summary>
    public static bool UsesLightApps() => ReadFlag("AppsUseLightTheme", whenMissing: false);

    /// <summary>Windows' « Effets de transparence » are on (Mica needs them); on when it cannot be read.</summary>
    public static bool TransparencyEnabled() => ReadFlag("EnableTransparency", whenMissing: true);

    private static bool ReadFlag(string name, bool whenMissing)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue(name) is int value ? value != 0 : whenMissing;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return whenMissing;
        }
    }
}
