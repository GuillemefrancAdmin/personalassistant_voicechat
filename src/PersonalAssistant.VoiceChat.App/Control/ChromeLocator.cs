using System.IO;
using Microsoft.Win32;

namespace PersonalAssistant.VoiceChat.App.Control;

/// <summary>Finds Google Chrome on this PC, for opening NotebookLM notebooks: the <c>App Paths\chrome.exe</c> registry
/// key (per user, then per machine), then the usual install folders. Null when Chrome is not installed.</summary>
internal static class ChromeLocator
{
    private const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";

    public static string? Find()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(AppPathsKey);
                if (key?.GetValue(null) is string value && value.Trim().Trim('"') is { Length: > 0 } path && File.Exists(path))
                    return path;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // unreadable key: try the next place
            }
        }
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                     Environment.SpecialFolder.LocalApplicationData,
                 })
        {
            var path = Path.Combine(Environment.GetFolderPath(folder), "Google", "Chrome", "Application", "chrome.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
