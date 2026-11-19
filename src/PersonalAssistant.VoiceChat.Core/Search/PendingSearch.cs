namespace PersonalAssistant.VoiceChat.Core.Search;

/// <summary>A search Gemma proposed and the user has not answered yet: the original
/// question, the proposed query, and when the proposal expires.</summary>
public sealed record PendingSearch(string Question, string Query, DateTimeOffset ExpiresAt);
