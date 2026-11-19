namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>Minimal <c>.env</c> reader: <c>KEY=VALUE</c> lines, <c>#</c> comments,
/// blank lines ignored, matching surrounding quotes stripped, no variable expansion.</summary>
public static class EnvFile
{
    /// <summary>Reads the file; a missing file yields an empty dictionary.</summary>
    public static Dictionary<string, string> Read(string path) =>
        File.Exists(path) ? Parse(File.ReadAllLines(path)) : new Dictionary<string, string>(StringComparer.Ordinal);

    public static Dictionary<string, string> Parse(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("export ", StringComparison.Ordinal)) line = line[7..].TrimStart();
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
                value = value[1..^1];
            values[key] = value;
        }
        return values;
    }
}
