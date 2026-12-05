using System.IO;
namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Finds the App project's source files from the test's output folder, for tests that read the XAML as text.</summary>
internal static class RepoFiles
{
    public static string AppDirectory { get; } = Find();

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var app = Path.Combine(dir.FullName, "src", "PersonalAssistant.VoiceChat.App");
            if (Directory.Exists(app)) return app;
        }
        throw new DirectoryNotFoundException("src/PersonalAssistant.VoiceChat.App not found above " + AppContext.BaseDirectory);
    }

    /// <summary>The views and styles: every XAML file of the App project except the theme token files and build output.</summary>
    public static IEnumerable<string> ViewXaml() =>
        Directory.EnumerateFiles(AppDirectory, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !Path.GetFileName(f).StartsWith("Tokens.", StringComparison.Ordinal)
                     && Path.GetFileName(f) != "App.xaml");
}
