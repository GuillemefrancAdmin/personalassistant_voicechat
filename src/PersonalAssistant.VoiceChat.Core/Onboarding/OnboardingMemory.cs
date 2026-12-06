using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Onboarding;

/// <summary>Sends an answer of the about-you step to the long-term memory (Mem0, in the LiteLLM proxy). The proxy stores facts
/// from what goes through the relay model, so the answer is sent as a message to it, with the question as context. The memory
/// is shared by everyone, so the note names the person (« Marie : Je suis infirmière »). Nothing is sent for a skipped question,
/// and a failure never stops the onboarding.</summary>
public static class OnboardingMemory
{
    /// <summary>What the relay model is told: nothing to do but acknowledge, since only what is stored matters.</summary>
    public const string Instruction = "Reply with the single word « Noté. » and nothing else.";

    /// <summary>The message the memory is given: the person's name, then what they said.</summary>
    public static string Note(string firstName, string answer) => $"{firstName.Trim()} : {answer.Trim()}";

    /// <summary>The request headers: the question as context only (it explains the answer, and is never stored itself), and the
    /// person's voice profile id so the answer goes to their own memory.</summary>
    public static IReadOnlyDictionary<string, string> Headers(string question, string? profileId = null)
    {
        var headers = new Dictionary<string, string>();
        if (MemoryHeaders.EncodeContext(question) is { } context) headers[MemoryHeaders.Context] = context;
        MemoryHeaders.AddSpeaker(headers, profileId);
        return headers;
    }

    /// <summary>Sends the answer. Returns false when it was not sent (no relay model, empty answer) or failed.</summary>
    public static async Task<bool> StoreAsync(
        LiteLlmClient client, AppSettings settings, string firstName, string question, string answer, CancellationToken ct,
        string? profileId = null)
    {
        // Only the relay model's requests reach the memory (the fast model is kept out of it for speed).
        if (!settings.RelayAvailable || string.IsNullOrWhiteSpace(answer) || string.IsNullOrWhiteSpace(firstName)) return false;
        try
        {
            var payload = ChatPayloads.Text(settings.ContinueModel, Instruction, Note(firstName, answer), stream: false, maxTokens: 8);
            if (settings.ContinueReasoningEffort.Length > 0) payload["reasoning_effort"] = settings.ContinueReasoningEffort;
            await client.CompleteAsync(payload, ct, Headers(question, profileId)).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is ModelException or HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }
}
