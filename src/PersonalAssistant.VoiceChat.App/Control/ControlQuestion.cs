using PersonalAssistant.VoiceChat.Control;

namespace PersonalAssistant.VoiceChat.App.Control;

/// <summary>A question an agent asked through the local control point, and how it ended.</summary>
public sealed class ControlQuestion(string id)
{
    public string Id { get; } = id;

    public TaskCompletionSource<QuestionResult> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
