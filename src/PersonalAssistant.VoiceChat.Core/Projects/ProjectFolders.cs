using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PersonalAssistant.VoiceChat.Core.Projects;

public static class ProjectFolders
{
    private const int AlreadyExists = 183;
    private const int FileExists = 80;

    public static bool IsValidRoot(string path) =>
        path.Length == 0 || (Path.IsPathFullyQualified(path) && Directory.Exists(path));

    public static string Create(string root, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("La création de projets nécessite Windows.");
        if (!Path.IsPathFullyQualified(root))
            throw new ArgumentException("Le dossier racine doit être un chemin absolu.", nameof(root));
        if (!IsValidName(name))
            throw new ArgumentException("Le nom du projet n'est pas un nom de dossier Windows valide.", nameof(name));
        var fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
            throw new DirectoryNotFoundException($"Dossier racine introuvable : {fullRoot}");
        var destination = Path.GetFullPath(Path.Combine(fullRoot, name));
        if (!string.Equals(Path.GetDirectoryName(destination), Path.TrimEndingDirectorySeparator(fullRoot), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Le projet doit être directement dans le dossier racine.", nameof(name));

        if (!CreateDirectory(destination, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            if (error is AlreadyExists or FileExists)
                throw new IOException($"Un fichier ou dossier existe déjà : {destination}");
            throw new IOException($"Impossible de créer le dossier du projet : {new Win32Exception(error).Message}", new Win32Exception(error));
        }
        return destination;
    }

    public static bool IsValidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith(' ') || name.EndsWith('.'))
            return false;
        if (name.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c))) return false;
        var stem = name.Split('.')[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase))
            return false;
        return stem.Length != 4
            || !(stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            || !"123456789¹²³".Contains(stem[3]);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, IntPtr securityAttributes);
}
