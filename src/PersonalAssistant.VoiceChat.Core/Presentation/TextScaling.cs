namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>Windows' « Taille du texte » (Settings › Accessibilité), as the factor interface text is multiplied by.</summary>
public static class TextScaling
{
    public const int MinimumPercent = 100;
    public const int MaximumPercent = 225;

    /// <summary>The factor for Windows' text size in percent (100 to 225). A missing or out-of-range value gives a factor
    /// of 1 or the nearest limit: text is never made smaller than the ramp's sizes.</summary>
    public static double Factor(int? percent) =>
        percent is { } p ? Math.Clamp(p, MinimumPercent, MaximumPercent) / 100.0 : 1.0;
}
