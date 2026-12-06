namespace PersonalAssistant.VoiceChat.Core.Face;

/// <summary>One style of the voice display: its id (in preferences and for agents) and its French label.</summary>
public sealed record VoiceDisplayOption(string Id, string Label);

/// <summary>The looks the record card can take: the 3D head, a glowing lens, a sphere of light, a ring of bars, or the
/// level waveform. Ids are lower-case ASCII; an unknown id falls back to <see cref="Default"/>.</summary>
public static class VoiceDisplays
{
    public const string Face = "face";
    public const string Eye = "eye";
    public const string Orb = "orb";
    public const string Ring = "ring";
    public const string Waveform = "waveform";

    public const string Default = Face;

    public static readonly IReadOnlyList<VoiceDisplayOption> All =
    [
        new(Face, "Visage"),
        new(Eye, "Œil"),
        new(Orb, "Orbe"),
        new(Ring, "Anneau"),
        new(Waveform, "Onde"),
    ];

    public static IReadOnlyList<string> Ids { get; } = [.. All.Select(o => o.Id)];

    /// <summary>The id behind a value typed by a person or an agent (case and spaces ignored; the French labels and the
    /// accented « œil » are accepted too), or null when it names no style.</summary>
    public static string? Parse(string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0) return null;
        foreach (var o in All)
            if (v == o.Id || v == o.Label.ToLowerInvariant()) return o.Id;
        return v is "oeil" ? Eye : null;
    }

    public static bool IsKnown(string? value) => Parse(value) is not null;

    /// <summary>The style in force for stored settings: the style when it is known, otherwise what the old « Visage
    /// animé » option said (on: the face, off: the waveform), so settings saved before styles existed keep their look.</summary>
    public static string Resolve(string? voiceDisplay, bool face) =>
        Parse(voiceDisplay) ?? (face ? Face : Waveform);

    /// <summary>What the old « Visage animé » option means as a style: on is the head, off is the waveform.</summary>
    public static string ForFaceOption(bool on) => on ? Face : Waveform;

    /// <summary>The style takes a colour (Œil, Orbe, Anneau).</summary>
    public static bool UsesColor(string id) => id is Eye or Orb or Ring;

    /// <summary>The style needs the voice's mouth analysis (everything but the waveform, which only reads levels).</summary>
    public static bool UsesMouthAnalysis(string id) => id != Waveform;

    public static string LabelOf(string id) => All.FirstOrDefault(o => o.Id == id)?.Label ?? id;
}

/// <summary>A colour as red, green and blue bytes, so Core stays free of WPF.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>This colour moved <paramref name="amount"/> (0 to 1) of the way to white.</summary>
    public Rgb Lighter(double amount) => new(Mix(R, 255, amount), Mix(G, 255, amount), Mix(B, 255, amount));

    private static byte Mix(byte from, byte to, double t) => (byte)Math.Clamp(Math.Round(from + (to - from) * t), 0, 255);
}

/// <summary>A style's two colours: the main one, and the accent (the hot centre of the eye, the second end of the ring).</summary>
public readonly record struct DisplayPalette(Rgb Primary, Rgb Accent);

/// <summary>One colour choice of the voice display: its id and French label.</summary>
public sealed record VoiceDisplayColorOption(string Id, string Label);

/// <summary>The colours offered for Œil, Orbe and Anneau. « Auto » gives each style its own.</summary>
public static class VoiceDisplayColors
{
    public const string Auto = "auto";
    public const string Red = "red";
    public const string Amber = "amber";
    public const string Blue = "blue";
    public const string Violet = "violet";
    public const string Green = "green";

    public static readonly IReadOnlyList<VoiceDisplayColorOption> All =
    [
        new(Auto, "Auto"),
        new(Red, "Rouge"),
        new(Amber, "Ambre"),
        new(Blue, "Bleu"),
        new(Violet, "Violet"),
        new(Green, "Vert"),
    ];

    public static IReadOnlyList<string> Ids { get; } = [.. All.Select(o => o.Id)];

    /// <summary>The id behind a typed value (case and spaces ignored; French labels accepted), or null.</summary>
    public static string? Parse(string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0) return null;
        foreach (var o in All)
            if (v == o.Id || v == o.Label.ToLowerInvariant()) return o.Id;
        return null;
    }

    public static bool IsKnown(string? value) => Parse(value) is not null;

    /// <summary>The id in force for a stored value: the colour when it is known, otherwise « auto ».</summary>
    public static string Resolve(string? value) => Parse(value) ?? Auto;

    /// <summary>What the assistant looks like when it is the user's turn: a cool cyan, distinct from every colour above.</summary>
    public static readonly Rgb Listening = new(34, 211, 238);

    /// <summary>The Auto eye: a warm amber, deeper than the « Ambre » choice so the two stay apart.</summary>
    private static readonly Rgb EyeAuto = new(255, 140, 26);
    private static readonly Rgb RedMain = new(255, 59, 48);
    private static readonly Rgb AmberMain = new(255, 176, 32);
    private static readonly Rgb BlueMain = new(56, 140, 255);
    private static readonly Rgb VioletMain = new(168, 85, 247);
    private static readonly Rgb GreenMain = new(52, 211, 153);

    /// <summary>The colours to draw <paramref name="style"/> with. Auto: a warm amber eye, a blue-violet orb, an orange-to-magenta ring.</summary>
    public static DisplayPalette Palette(string style, string? color)
    {
        var id = Resolve(color);
        if (id == Auto)
            return style switch
            {
                VoiceDisplays.Eye => new(EyeAuto, new Rgb(255, 232, 190)),
                VoiceDisplays.Orb => new(new Rgb(112, 110, 255), new Rgb(196, 120, 255)),
                _ => new(new Rgb(251, 146, 60), new Rgb(217, 70, 239)),
            };
        var main = id switch { Red => RedMain, Amber => AmberMain, Blue => BlueMain, Violet => VioletMain, _ => GreenMain };
        return new(main, main.Lighter(0.55));
    }
}
