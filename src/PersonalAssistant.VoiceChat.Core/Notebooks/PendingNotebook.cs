namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>A question about the notebooks waiting for the user to say which notebook (the assistant asked, or the named
/// notebook was not found): the question, when it expires, and who asked (a short reply may not be identified).</summary>
public sealed record PendingNotebook(string Question, DateTimeOffset ExpiresAt, string? SpeakerId = null, string? SpeakerName = null);
