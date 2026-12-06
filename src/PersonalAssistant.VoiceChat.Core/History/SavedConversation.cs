using System.Text.Json.Serialization;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.History;

/// <summary>One saved entry of a conversation: a transcript, or a question and its answer, with its
/// stats and the names of its audio files (in the conversation's folder), as shown in the window.</summary>
public sealed record SavedEntry
{
    public const string ExchangeKind = "exchange";
    public const string TranscriptKind = "transcript";

    /// <summary><see cref="ExchangeKind"/> or <see cref="TranscriptKind"/>.</summary>
    public required string Kind { get; init; }
    /// <summary>Position in the conversation, from 1 (the oldest).</summary>
    public int Number { get; init; }
    public DateTimeOffset Time { get; init; }
    public string? Question { get; init; }
    /// <summary>The answer as shown (sound tags stripped).</summary>
    public string? Answer { get; init; }
    /// <summary>The transcript (Transcrire mode).</summary>
    public string? Text { get; init; }
    /// <summary>The search Gemma proposed, waiting for « oui » / « non », or empty.</summary>
    public string SearchProposed { get; init; } = "";
    public IReadOnlyList<string> Searches { get; init; } = [];
    /// <summary>Turn number in the conversation when the Conversation option was on.</summary>
    public int? Turn { get; init; }
    public string? Speaker { get; init; }
    public bool FromControl { get; init; }
    public MessageStats Stats { get; init; } = new();
    /// <summary>File name of the question recording (16 kHz mono), or null.</summary>
    public string? QuestionAudio { get; init; }
    /// <summary>File name of the answer's voice (24 kHz mono), or null.</summary>
    public string? AnswerAudio { get; init; }
    /// <summary>The long-term memories the proxy gave the model for this answer (tag and text); which ones the
    /// answer cites is read from its tags.</summary>
    public IReadOnlyList<UsedMemory> Memories { get; init; } = [];
    /// <summary>The web pages read for this answer (« Lire les pages web »): title and address, not the content.</summary>
    public IReadOnlyList<Browsing.PageVisit> Pages { get; init; } = [];
    /// <summary>The notebook asked, the sources its answer cites, and the notebooks created during this answer.</summary>
    public IReadOnlyList<Notebooks.NotebookLine> Notebooks { get; init; } = [];

    [JsonIgnore]
    public bool IsExchange => Kind == ExchangeKind;
    [JsonIgnore]
    public bool HasAudio => QuestionAudio is not null || AnswerAudio is not null;
    /// <summary>What the title is made from: the question, or the transcript.</summary>
    [JsonIgnore]
    public string TitleSource => (IsExchange ? Question : Text) ?? "";
}

/// <summary>A conversation as saved: its entries (oldest first) and the turns sent as context.</summary>
public sealed record SavedConversation
{
    public const int TitleMaxChars = 60;
    public const string EmptyTitle = "Nouvelle conversation";

    public required string Id { get; init; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset LastUsed { get; init; }
    public IReadOnlyList<SavedEntry> Entries { get; init; } = [];
    public IReadOnlyList<ConversationTurn> Turns { get; init; } = [];

    /// <summary>A fixed title (the « Tâches » conversation); null: the title is made from the first question.</summary>
    public string? TitleOverride { get; init; }

    /// <summary>The emotion the conversation is spoken with (a <c>ConversationEmotion</c> id), chosen by the model at its first answer; null:
    /// none chosen yet (older conversations, or « Émotion de la voix » never on).</summary>
    public string? Emotion { get; init; }

    public string Title => TitleOverride ?? MakeTitle(Entries.Select(e => e.TitleSource).FirstOrDefault(s => s.Trim().Length > 0));

    [JsonIgnore]
    public int ExchangeCount => Entries.Count;

    [JsonIgnore]
    public ConversationSummary Summary => new(Id, Title, LastUsed, ExchangeCount);

    /// <summary>The first question (or transcript) on one line, cut at <see cref="TitleMaxChars"/> with
    /// "…"; « Nouvelle conversation » when there is none.</summary>
    public static string MakeTitle(string? first)
    {
        var line = string.Join(' ', (first ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length == 0) return EmptyTitle;
        return line.Length <= TitleMaxChars ? line : line[..TitleMaxChars].TrimEnd() + "…";
    }

    /// <summary>A new empty conversation; its id sorts by creation time.</summary>
    public static SavedConversation New(DateTimeOffset now) => new()
    {
        Id = $"{now.UtcDateTime:yyyyMMdd-HHmmss}-{Random.Shared.Next(0x10000):x4}",
        Created = now,
        LastUsed = now,
    };
}

/// <summary>A conversation in the list: id, title, last-used time and number of exchanges.</summary>
public sealed record ConversationSummary(string Id, string Title, DateTimeOffset LastUsed, int ExchangeCount);
