namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>Whether windows get the Mica backdrop (Windows 11 with transparency effects on) or a solid themed background.</summary>
public static class BackdropPolicy
{
    /// <summary>First Windows 11 build that takes the system backdrop attribute (22H2).</summary>
    public const int MicaMinimumBuild = 22621;

    /// <param name="osBuild">The Windows build number (10.0.<c>osBuild</c>).</param>
    /// <param name="transparencyEffects">Windows' « Effets de transparence » setting.</param>
    public static bool UseMica(int osBuild, bool transparencyEffects) => osBuild >= MicaMinimumBuild && transparencyEffects;
}
