namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>A setting as the « Serveur » view and the control point list it.</summary>
/// <param name="Value">The value after the next start (environment &lt; .env &lt; the user's overrides).</param>
/// <param name="Overridden">The user changed it: it is in the overrides file.</param>
/// <param name="PendingRestart">It differs from the value the running app uses.</param>
public sealed record ServerSetting(SettingInfo Info, string Value, bool Overridden, bool PendingRestart);

/// <summary>Reads and saves the user's overrides of the <c>.env</c> settings (<c>settings.env</c> in the app's data
/// folder), so a change survives a reinstall that replaces <c>.env</c>. Saving checks the result with the startup rules
/// first and writes nothing when anything is invalid. Settings apply at the next start.</summary>
public sealed class ServerSettingsEditor(
    string envPath, string overridesPath, IReadOnlyDictionary<string, string> environment, AppSettings running)
{
    public const string OverridesFileName = "settings.env";

    public string OverridesPath => overridesPath;

    /// <summary>The settings in force, for the next start.</summary>
    private Dictionary<string, string> Merged(IReadOnlyDictionary<string, string> overrides)
    {
        var merged = new Dictionary<string, string>(environment, StringComparer.Ordinal);
        foreach (var (k, v) in EnvFile.Read(envPath)) merged[k] = v;
        foreach (var (k, v) in overrides) merged[k] = v;
        return merged;
    }

    /// <summary>Every setting of <see cref="SettingsCatalog"/>, with the value after the next start.</summary>
    public IReadOnlyList<ServerSetting> List()
    {
        var overrides = EnvFile.Read(overridesPath);
        var next = AppSettings.FromValues(Merged(overrides));
        return [.. SettingsCatalog.All.Select(i =>
        {
            var value = i.Read(next);
            return new ServerSetting(i, value, overrides.ContainsKey(i.Key), value != i.Read(running));
        })];
    }

    /// <summary>Some saved change is not in force yet: the app must restart.</summary>
    public bool RestartNeeded => List().Any(s => s.PendingRestart);

    /// <summary>Applies <paramref name="changes"/> (a null value removes the override: back to <c>.env</c> or the
    /// default) and saves them when the result is valid. Returns the problems, empty when saved.</summary>
    public IReadOnlyList<string> Save(IReadOnlyDictionary<string, string?> changes)
    {
        var errors = new List<string>();
        var overrides = EnvFile.Read(overridesPath);
        foreach (var (rawKey, value) in changes)
        {
            if (SettingsCatalog.Find(rawKey) is not { } info)
            {
                errors.Add($"{rawKey} is not a setting of the app.");
                continue;
            }
            if (value is null) overrides.Remove(info.Key);
            else overrides[info.Key] = OneLine(value);
        }
        if (errors.Count > 0) return errors;
        var check = AppSettings.FromValues(Merged(overrides));
        if (check.Errors.Count > 0) return check.Errors;
        EnvFile.Write(overridesPath, overrides,
            "Réglages modifiés dans la vue « Serveur » : ils remplacent ceux de .env et restent après une réinstallation.");
        return [];
    }

    /// <summary>A <c>.env</c> value is one line: line breaks in a pasted prompt become spaces.</summary>
    private static string OneLine(string value) =>
        string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
