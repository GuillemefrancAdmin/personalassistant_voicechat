namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>The text of the notification-area icon.</summary>
public static class TrayText
{
    /// <summary>Windows shows at most 63 characters of an icon's tooltip.</summary>
    public const int MaxTooltipChars = 63;

    /// <summary>« Personal Assistant Voicechat — à l'écoute »: the app's name, then its state, cut with « … » when it does not fit.</summary>
    public static string Tooltip(string appName, string state)
    {
        var text = string.IsNullOrWhiteSpace(state) ? appName : $"{appName} — {state.Trim()}";
        return text.Length <= MaxTooltipChars ? text : text[..(MaxTooltipChars - 1)].TrimEnd() + "…";
    }
}
