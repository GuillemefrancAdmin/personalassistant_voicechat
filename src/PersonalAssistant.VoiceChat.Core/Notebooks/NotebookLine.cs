using System.Text.Json.Serialization;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>A notebook line of an answer, shown and saved, never spoken: the notebook asked (« 📓 Carnet : … »), a source
/// its answer cites (« 📄 Source : … ») or a notebook the assistant created (« 📓 Carnet créé : … »).</summary>
public sealed record NotebookLine(string Kind, string Title, string? NotebookId = null, string? Url = null)
{
    public const string Asked = "asked";
    public const string Source = "source";
    public const string Created = "created";

    /// <summary>A notebook (asked or created) with an id: clicking it opens the notebook.</summary>
    [JsonIgnore]
    public bool CanOpen => Kind != Source && !string.IsNullOrWhiteSpace(NotebookId);

    /// <summary>Not openable: shown as plain text.</summary>
    [JsonIgnore]
    public bool IsPlain => !CanOpen;

    [JsonIgnore]
    public string Label => Kind switch
    {
        Created => "📓 Carnet créé : ",
        Source => "📄 Source : ",
        _ => "📓 Carnet : ",
    };
}
