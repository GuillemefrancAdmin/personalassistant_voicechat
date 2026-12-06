using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>What an empty conversation shows: a greeting with the assistant's name, then, in Répondre mode, four sample
/// questions to click (three always, the fourth chosen by the options on), or in Transcrire mode one sentence on how to
/// dictate.</summary>
public sealed record Suggestions(string Greeting, string Hint, IReadOnlyList<string> Questions)
{
    public const string Story = "Raconte-moi une histoire courte";
    public const string Dinner = "Donne-moi une idée de repas pour ce soir";
    public const string Rainbow = "Explique-moi comment se forme un arc-en-ciel";
    /// <summary>With web search on.</summary>
    public const string Weather = "Quel temps fera-t-il demain ?";
    /// <summary>With « Carnets NotebookLM » on (it wins over web search: it shows what is special to this PC).</summary>
    public const string Notebooks = "Qu'y a-t-il dans mes carnets ?";
    /// <summary>The fourth when neither option is on.</summary>
    public const string Day = "Aide-moi à organiser ma journée";

    public static Suggestions For(PipelineMode mode, bool webSearch, bool notebooks, string? assistantName)
    {
        var name = string.IsNullOrWhiteSpace(assistantName) ? null : assistantName.Trim();
        var greeting = name is null ? "Bonjour !" : $"Bonjour, je suis {name}.";
        if (mode == PipelineMode.Transcribe)
            return new(greeting, "Parle ou appuie sur Enregistrer : ce que tu dis s'écrira ici.", []);
        var fourth = notebooks ? Notebooks : webSearch ? Weather : Day;
        return new(greeting, "Pose-moi une question à voix haute, ou essaie l'une de celles-ci :", [Story, Dinner, Rainbow, fourth]);
    }
}
