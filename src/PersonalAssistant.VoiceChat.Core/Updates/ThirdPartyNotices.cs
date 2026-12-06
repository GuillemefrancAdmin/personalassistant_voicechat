namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>A component the app ships with: its name, version (or "—"), licence and project address.</summary>
public sealed record ThirdPartyComponent(string Name, string Version, string Licence, string Url);

/// <summary>Reads <c>THIRD-PARTY-NOTICES.md</c>, shipped next to the exe: the rows of its table
/// <c>| Component | Version | Licence | Project |</c>. The header, the separator and rows that do not have four cells
/// are skipped.</summary>
public static class ThirdPartyNotices
{
    public const string FileName = "THIRD-PARTY-NOTICES.md";

    public static IReadOnlyList<ThirdPartyComponent> Parse(string? text)
    {
        var components = new List<ThirdPartyComponent>();
        var headerSeen = false;
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('|') || !line.EndsWith('|') || line.Length < 2) continue;
            var cells = line[1..^1].Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length != 4) continue;
            if (cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':'))) continue; // | --- | --- |
            if (!headerSeen) { headerSeen = true; continue; } // | Component | Version | Licence | Project |
            if (cells[0].Length == 0) continue;
            components.Add(new ThirdPartyComponent(cells[0].Replace("`", ""), cells[1], cells[2], cells[3]));
        }
        return components;
    }
}
