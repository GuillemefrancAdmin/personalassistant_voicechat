namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>Remembers who spoke last, so a known speaker is greeted by name only when it changes (design decision 6).</summary>
public static class SpeakerTracking
{
    /// <summary>The previous speaker id after an answer completed. A known voice becomes the previous speaker; a
    /// voice that was compared and not recognised clears it (the next known speaker is greeted); a recording that
    /// was too short or had no profile to compare with, or a recognition that failed or timed out, leaves it
    /// unchanged, so a « oui » between two questions doesn't make the assistant greet again.</summary>
    public static string? Next(string? previousId, SpeakerResult? result) => result switch
    {
        null => previousId,
        { Known: true } => result.Id,
        { Skipped: not null } => previousId,
        { Error: not null } => previousId,
        { Score: not null } => null,
        _ => previousId,
    };
}
