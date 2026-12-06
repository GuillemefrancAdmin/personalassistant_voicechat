using CommunityToolkit.Mvvm.ComponentModel;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>« Émotion de la voix »: the model chooses each conversation's tone at the start of its first answer, and the answer is spoken with
/// that tone's variant of the voice (when Voice Studio has one) at that tone's pace.</summary>
public partial class MainViewModel
{
    /// <summary>« Émotion de la voix » (belongs to the active person, like « Expressions »; remembered, on by default).</summary>
    [ObservableProperty]
    public partial bool VoiceEmotion { get; set; } = true;

    partial void OnVoiceEmotionChanged(bool value)
    {
        AppLog.Write($"voice emotion: {(value ? "on" : "off")}");
        QueueSave();
    }

    /// <summary>The emotion of the current conversation (a <see cref="ConversationEmotion"/> id), or null when the model chose none yet.</summary>
    public string? CurrentEmotion => _library.EmotionOf(_library.Current.Id);

    /// <summary>The emotion the model is told about for a question asked in <paramref name="conversationId"/>, or null when the option is off
    /// or the answer is not read aloud.</summary>
    private EmotionContext? EmotionFor(string conversationId, bool speak)
    {
        if (!speak || !VoiceEmotion) return null;
        var current = _library.EmotionOf(conversationId);
        return new EmotionContext(current ?? ConversationEmotion.Neutre, current is not null);
    }

    /// <summary>The model chose <paramref name="emotion"/> for this answer: it is kept for the conversation, and the voice (the emotion's
    /// variant of it) and the pace of the message are set before its first sentence is sent to Voice Studio.</summary>
    private void ApplyEmotion(string conversationId, SpeechMessage msg, string emotion, bool speak)
    {
        var changed = _library.SetEmotion(conversationId, emotion);
        var variant = _voiceList?.VariantOf(SynthesisVoice(), emotion);
        if (speak) _speech.SetStyle(msg, variant, ConversationEmotion.Speed(emotion));
        AppLog.Write($"emotion: {emotion}{(variant is not null ? $" (voice variant {variant})" : "")}{(changed ? " (changed)" : "")}");
        if (changed)
        {
            OnPropertyChanged(nameof(CurrentEmotion));
            Report("emotion_changed", new { id = msg.Id, conversation_id = conversationId, emotion });
        }
    }
}
