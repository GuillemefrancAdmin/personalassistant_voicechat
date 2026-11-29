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

    /// <summary>Writes <paramref name="values"/> as <c>KEY="VALUE"</c> lines, sorted, under a comment. Every value is
    /// quoted: <see cref="Parse"/> strips one pair of surrounding quotes and keeps any inside, so any one-line value
    /// (with spaces, quotes or <c>#</c>) reads back unchanged.</summary>
    public static void Write(string path, IReadOnlyDictionary<string, string> values, string? comment = null)
    {
        var lines = new List<string>();
        if (comment is not null) lines.Add("# " + comment);
        lines.AddRange(values.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}=\"{kv.Value}\""));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllLines(temp, lines, new System.Text.UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
