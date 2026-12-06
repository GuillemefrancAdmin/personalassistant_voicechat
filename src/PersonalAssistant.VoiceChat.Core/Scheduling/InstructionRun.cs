using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Scheduling;

/// <summary>Runs an instruction task: the sentence is answered like a typed question (memory, web search, notebooks as the person has
/// them on), with no history, no confirmation for searches, and nothing stored in the memory. Text only.</summary>
public static class InstructionRun
{
    /// <summary>The answer request of <paramref name="task"/> for <paramref name="person"/> with their own settings.</summary>
    public static AnswerRequest Request(ScheduledTask task, Persona? person, bool relay, bool webSearch, bool browsePages, bool notebooks,
        Func<string, PersonalSettings?>? settingsFor = null, Func<string, Persona?>? personaFor = null) =>
        new([], PipelineMode.Answer, Expressive: false, Relay: relay, QuestionText: task.Instruction)
        {
            WebSearch = relay && webSearch,
            BrowsePages = relay && webSearch && browsePages,
            Notebooks = relay && notebooks,
            AutoSearch = true,
            History = null,
            Person = person,
            PersonaFor = personaFor,
            SettingsFor = settingsFor,
            StoreNothing = true,
        };

    /// <summary>The text of the answer. Throws <see cref="ModelException"/> when the pipeline ends without any text.</summary>
    public static async Task<string> AnswerAsync(AnswerPipeline pipeline, AnswerRequest request, CancellationToken ct)
    {
        var text = new System.Text.StringBuilder();
        await foreach (var e in pipeline.RunAsync(request, ct).ConfigureAwait(false))
            if (e is TextDelta d) text.Append(d.Text);
        var answer = SoundTags.StripForDisplay(text.ToString()).Trim();
        if (answer.Length == 0) throw new ModelException("La tâche n'a pas reçu de réponse.", failure: ModelFailure.BadReply);
        return answer;
    }
}
