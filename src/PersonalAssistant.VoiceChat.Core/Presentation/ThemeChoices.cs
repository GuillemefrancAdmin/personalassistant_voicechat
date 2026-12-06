namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>« Thème » in Réglages › Apparence: Système (follows the Windows app mode), Sombre or Clair.</summary>
public static class ThemeChoices
{
    public const string System = "system";
    public const string Dark = "dark";
    public const string Light = "light";

    public static readonly IReadOnlyList<ThemeChoice> All = [new(System, "Système"), new(Dark, "Sombre"), new(Light, "Clair")];

    public static IReadOnlyList<string> Ids { get; } = [.. All.Select(c => c.Id)];

    /// <summary>The id behind a value typed by a person or an agent (case and spaces ignored, French labels accepted), or
    /// null when it names no choice.</summary>
    public static string? Parse(string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0) return null;
        foreach (var c in All)
            if (v == c.Id || v == c.Label.ToLowerInvariant()) return c.Id;
        return v is "systeme" ? System : null;
    }

    public static bool IsKnown(string? value) => Parse(value) is not null;

    /// <summary>The choice in force for a stored value: itself when known, otherwise Système.</summary>
    public static string Resolve(string? value) => Parse(value) ?? System;

    /// <summary>The theme shown for a choice: Système takes the Windows app mode (<paramref name="windowsUsesLight"/>).</summary>
    public static string Applied(string choice, bool windowsUsesLight) => Resolve(choice) switch
    {
        Dark => Dark,
        Light => Light,
        _ => windowsUsesLight ? Light : Dark,
    };
}

public sealed record ThemeChoice(string Id, string Label)
{
    /// <summary>What a screen reader says for the choice.</summary>
    public override string ToString() => Label;
}
