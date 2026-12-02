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
    /// (<c>ASSISTANT_CHARACTER_PROMPT</c>), {nom} being its name in both, its sex (<c>ASSISTANT_SEX_PROMPT</c>) and « tu » or
    /// « vous », and, for a question about the user (<paramref name="aboutUser"/>), how to answer from memory
    /// (<c>ABOUT_USER_PROMPT</c>). The name, sex, character and « tu » / « vous » are the person's own
    /// (<paramref name="identity"/>) or, without one, the computer's. An empty prompt adds nothing for it.</summary>
    public static string WithAssistant(string system, AppSettings settings, bool aboutUser = false, AssistantIdentity? identity = null)
    {
        identity ??= AssistantIdentity.Of(settings);
        var name = Sanitize(identity.Name);
        if (name.Length == 0) name = "Georges";
        var parts = new List<string> { system };
        foreach (var text in new[] { settings.AssistantIdentityPrompt, identity.Character })
            if (text.Trim() is { Length: > 0 } t) parts.Add(t.Replace("{nom}", name, StringComparison.OrdinalIgnoreCase));
        if (settings.AssistantSexPrompt.Trim() is { Length: > 0 } sexPrompt)
            parts.Add(sexPrompt.Replace("{genre}", Sexes.Genre(identity.Sex), StringComparison.OrdinalIgnoreCase)
                .Replace("{accord}", Sexes.Agreement(identity.Sex), StringComparison.OrdinalIgnoreCase));
        parts.Add(identity.Tutoiement ? DefaultPrompts.AddressTu : DefaultPrompts.AddressVous);
        if (aboutUser && settings.AboutUserPrompt.Trim() is { Length: > 0 } about) parts.Add(about);
        return string.Join(' ', parts);
    }

    /// <summary>What the models are told about the person speaking, from their <see cref="Persona"/>: their sex, what they said
    /// about themselves (the card, at most <see cref="Persona.MaxAboutChars"/> characters) and since when the assistant has
    /// been at their service. "" without a name, or when none of it is known.</summary>
    public static string About(Persona? person, AppSettings settings, DateTimeOffset now)
    {
        if (person?.Name is not { } raw || Sanitize(raw) is not { Length: > 0 } name) return "";
        var parts = new List<string>();
        if (person.Sex is { } sex && settings.SpeakerSexPrompt.Trim() is { Length: > 0 } sexPrompt)
            parts.Add(sexPrompt.Replace("{name}", name, StringComparison.OrdinalIgnoreCase)
                .Replace("{genre}", Sexes.Genre(sex), StringComparison.OrdinalIgnoreCase)
                .Replace("{accord}", Sexes.Agreement(sex), StringComparison.OrdinalIgnoreCase));
        if (Persona.CleanAbout(person.About) is { Length: > 0 } card && settings.SpeakerAboutPrompt.Trim() is { Length: > 0 } aboutPrompt)
            parts.Add(aboutPrompt.Replace("{name}", name, StringComparison.OrdinalIgnoreCase)
                .Replace("{about}", card, StringComparison.OrdinalIgnoreCase));
        if (person.SinceSentence(settings, now) is { Length: > 0 } since) parts.Add(since);
        return string.Join(' ', parts);
    }

    /// <summary>The prompt with the greet text (the name is to be said) or the context text (the name is
    /// known, not to be said unless the question calls for it) added after it. No name leaves it unchanged.</summary>
    public static string Apply(string system, string? name, bool greet, AppSettings settings, Persona? person = null,
        DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return system;
        var clean = Sanitize(name);
        if (clean.Length == 0) return system;
        var template = greet ? settings.SpeakerGreetPrompt : settings.SpeakerContextPrompt;
        var text = $"{system} {template.Replace("{name}", clean)}";
        // What is known of the person goes after their name, under the name the recognition gave.
        var about = About(person?.Named(clean), settings, now ?? TimeProvider.System.GetUtcNow());
        return about.Length > 0 ? $"{text} {about}" : text;
    }
}
