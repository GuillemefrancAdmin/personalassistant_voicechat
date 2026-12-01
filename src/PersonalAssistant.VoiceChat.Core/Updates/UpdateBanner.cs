namespace PersonalAssistant.VoiceChat.Core.Updates;

/// <summary>When the « Version x.y.z prête » banner shows. « Plus tard » hides it for the version shown, until the app starts
/// again (this state is not kept) or a newer version is ready. While an install waits for a quiet moment, it stays visible.</summary>
public sealed class UpdateBanner
{
    private string? _dismissed;

    /// <summary>The version last hidden with « Plus tard », or null.</summary>
    public string? Dismissed => _dismissed;

    public bool Shows(string? readyVersion, bool installing) =>
        readyVersion is not null && (readyVersion != _dismissed || installing);

    /// <summary>« Plus tard »: hides the banner for <paramref name="readyVersion"/>.</summary>
    public void Dismiss(string? readyVersion) => _dismissed = readyVersion;
}
