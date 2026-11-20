namespace PersonalAssistant.VoiceChat.Core.Search;

/// <summary>A search Gemma proposed and the user has not answered yet: the original
/// question, the proposed query, when the proposal expires, and who asked (a « oui » is
/// too short to be identified, so the answer after the search keeps that speaker's name).</summary>
public sealed record PendingSearch(
    string Question, string Query, DateTimeOffset ExpiresAt, string? SpeakerId = null, string? SpeakerName = null);
