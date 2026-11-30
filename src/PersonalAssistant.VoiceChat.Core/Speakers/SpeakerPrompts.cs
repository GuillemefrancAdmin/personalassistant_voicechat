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

    /// <summary>The prompt with who the assistant is added: its name (<c>ASSISTANT_IDENTITY_PROMPT</c>), its character
    /// (<c>ASSISTANT_CHARACTER_PROMPT</c>), {nom} being <c>ASSISTANT_NAME</c> in both, and « tu » or « vous »
    /// (<c>ASSISTANT_TUTOIEMENT</c>), and, for a question about the user (<paramref name="aboutUser"/>), how to answer
    /// from memory (<c>ABOUT_USER_PROMPT</c>). An empty identity, character or about-user prompt adds nothing for it.</summary>
    public static string WithAssistant(string system, AppSettings settings, bool aboutUser = false)
    {
        var name = Sanitize(settings.AssistantName);
        if (name.Length == 0) name = "Georges";
        var parts = new List<string> { system };
        foreach (var text in new[] { settings.AssistantIdentityPrompt, settings.AssistantCharacterPrompt })
            if (text.Trim() is { Length: > 0 } t) parts.Add(t.Replace("{nom}", name, StringComparison.OrdinalIgnoreCase));
        parts.Add(settings.AssistantTutoiement ? DefaultPrompts.AddressTu : DefaultPrompts.AddressVous);
        if (aboutUser && settings.AboutUserPrompt.Trim() is { Length: > 0 } about) parts.Add(about);
        return string.Join(' ', parts);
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
