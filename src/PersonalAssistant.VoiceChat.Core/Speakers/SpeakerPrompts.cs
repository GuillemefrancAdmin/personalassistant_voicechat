using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>Adds the recognised speaker's first name to a system prompt (design decision 5).</summary>
public static class SpeakerPrompts
{
    /// <summary>The name as it goes into a prompt: control characters removed, trimmed, at most 40 characters.</summary>
    public static string Sanitize(string name)
    {
        var clean = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > SpeakerProfileStore.MaxNameLength ? clean[..SpeakerProfileStore.MaxNameLength].TrimEnd() : clean;
    }

    /// <summary>The prompt with the assistant's name added (<c>ASSISTANT_IDENTITY_PROMPT</c>, {nom} = <c>ASSISTANT_NAME</c>).
    /// An empty identity prompt leaves it unchanged.</summary>
    public static string WithAssistantName(string system, AppSettings settings)
    {
        var identity = settings.AssistantIdentityPrompt.Trim();
        if (identity.Length == 0) return system;
        var name = Sanitize(settings.AssistantName);
        return $"{system} {identity.Replace("{nom}", name.Length > 0 ? name : "Georges", StringComparison.OrdinalIgnoreCase)}";
    }

    /// <summary>The prompt with the greet text (the name is to be said) or the context text (the name is
    /// known, not to be said unless the question calls for it) added after it. No name leaves it unchanged.</summary>
    public static string Apply(string system, string? name, bool greet, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(name)) return system;
        var clean = Sanitize(name);
        if (clean.Length == 0) return system;
        var template = greet ? settings.SpeakerGreetPrompt : settings.SpeakerContextPrompt;
        return $"{system} {template.Replace("{name}", clean)}";
    }
}
