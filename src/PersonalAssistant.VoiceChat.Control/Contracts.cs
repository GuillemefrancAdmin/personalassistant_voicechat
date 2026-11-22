using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Control;

/// <summary>What the control point can do with the app. Implemented by the desktop app over its
/// view model; every member runs the same code as the matching action in the window.</summary>
public interface IAssistantController
{
    Task<ControlState> GetStateAsync(CancellationToken ct);

    /// <summary>Applies every option given (null = unchanged), all validated first: on a refusal
    /// nothing is applied and a <see cref="ControlException"/> names the option.</summary>
    Task<ControlState> SetOptionsAsync(ControlOptions options, CancellationToken ct);

    /// <summary>Asks a question as text (Répondre mode). Returns once it is submitted.</summary>
    Task<QuestionTicket> AskTextAsync(string question, CancellationToken ct);

    /// <summary>Sends a WAV file, as a recording or as the microphone.</summary>
    Task<QuestionTicket> AskAudioAsync(byte[] wav, AudioInjection injection, CancellationToken ct);

    /// <summary>Same as Arrêter / Escape.</summary>
    Task<ControlState> StopAsync(CancellationToken ct);

    /// <summary>Same as "Nouvelle conversation".</summary>
    Task<ControlState> NewConversationAsync(CancellationToken ct);

    /// <summary>The current conversation: its id, title and entries, newest first.</summary>
    Task<HistoryPage> GetHistoryAsync(int limit, CancellationToken ct);

    /// <summary>The saved conversations, the most recently used first.</summary>
    Task<IReadOnlyList<ConversationInfo>> ListConversationsAsync(CancellationToken ct);
}

/// <summary>A refusal to show to the agent (the same refusals as in the window).</summary>
public sealed class ControlException(string message) : Exception(message);

public enum AudioInjection { Recording, Microphone }

public sealed record ControlVoice(string Id, string Name);

public sealed record ControlState
{
    /// <summary>"transcribe" or "answer".</summary>
    public required string Mode { get; init; }
    public bool Speak { get; init; }
    public bool Relay { get; init; }
    public bool WebSearch { get; init; }
    public bool Conversation { get; init; }
    public bool RecognizeSpeakers { get; init; }
    public bool Expressive { get; init; }
    public required string Chunking { get; init; }
    public IReadOnlyList<string> ChunkingOptions { get; init; } = [];
    public string? Voice { get; init; }
    public IReadOnlyList<ControlVoice> Voices { get; init; } = [];
    public bool Live { get; init; }
    public bool HandsFree { get; init; }
    /// <summary>The animated face is shown in the record card.</summary>
    public bool Face { get; init; }
    /// <summary>"off", "listening" (no speech) or "speech".</summary>
    public required string Listening { get; init; }
    public bool Recording { get; init; }
    public bool Generating { get; init; }
    public bool Speaking { get; init; }
    /// <summary>The search Gemma proposed, waiting for « oui » or « non ».</summary>
    public string? PendingSearch { get; init; }
    public int ConversationTurns { get; init; }
    /// <summary>Id of the current conversation.</summary>
    public string? ConversationId { get; init; }
    public string? Error { get; init; }
}

/// <summary>Options to change; null leaves one unchanged.</summary>
public sealed record ControlOptions
{
    public PipelineMode? Mode { get; init; }
    public bool? Speak { get; init; }
    public bool? Relay { get; init; }
    public bool? WebSearch { get; init; }
    public bool? Conversation { get; init; }
    public bool? RecognizeSpeakers { get; init; }
    public bool? Expressive { get; init; }
    public string? Chunking { get; init; }
    /// <summary>A voice id or name from <see cref="ControlState.Voices"/>.</summary>
    public string? Voice { get; init; }
    public bool? Live { get; init; }
    public bool? HandsFree { get; init; }
    /// <summary>Show (true) or hide (false) the animated face.</summary>
    public bool? Face { get; init; }
    /// <summary>Start (true) or stop (false) hands-free listening.</summary>
    public bool? Listening { get; init; }
}

/// <summary>A submitted question: its id, and the task that ends with its outcome.</summary>
public sealed record QuestionTicket(string Id, Task<QuestionResult> Completion);

public sealed record QuestionResult
{
    public required string Id { get; init; }
    /// <summary>"completed", "failed", "replaced" (by a newer question), "stopped", "empty" (nothing
    /// came back) or "dropped" (microphone audio too short to be a question).</summary>
    public required string Status { get; init; }
    public string? Question { get; init; }
    public string? Answer { get; init; }
    public IReadOnlyList<string> Searches { get; init; } = [];
    public string? ProposedSearch { get; init; }
    public string? Error { get; init; }
    public AnswerStats? Stats { get; init; }
}

/// <summary>The current conversation as <c>get_history</c> returns it.</summary>
public sealed record HistoryPage
{
    public required string ConversationId { get; init; }
    public required string Title { get; init; }
    /// <summary>Newest first.</summary>
    public IReadOnlyList<HistoryItem> Entries { get; init; } = [];
}

/// <summary>A saved conversation as <c>list_conversations</c> returns it.</summary>
public sealed record ConversationInfo
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public DateTimeOffset LastUsed { get; init; }
    public int Exchanges { get; init; }
    public bool Current { get; init; }
}

public sealed record HistoryItem
{
    /// <summary>"exchange" or "transcript".</summary>
    public required string Kind { get; init; }
    public int? Number { get; init; }
    public string? Question { get; init; }
    public string? Answer { get; init; }
    public string? Text { get; init; }
    public IReadOnlyList<string> Searches { get; init; } = [];
    public int? Turn { get; init; }
    public string? Speaker { get; init; }
    public bool FromControl { get; init; }
    public AnswerStats? Stats { get; init; }
    /// <summary>The question recording was saved (spoken questions).</summary>
    public bool HasQuestionAudio { get; init; }
    /// <summary>The answer's voice was saved (answers read aloud, once the voice has ended).</summary>
    public bool HasAnswerAudio { get; init; }
}
