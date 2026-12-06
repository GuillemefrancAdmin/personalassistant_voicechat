using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Search;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

/// <summary>The two sexes the app knows, for French agreement (« ravi » / « ravie »). Stored as the French words.</summary>
public static class Sexes
{
    public const string Man = "homme";
    public const string Woman = "femme";

    /// <summary>« homme » or « femme » from what was typed or said (« un homme », « féminin », « woman »…), or null.</summary>
    public static string? Parse(string? text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        if (t.Contains("femme") || t.Contains("féminin") || t.Contains("feminin") || t.Contains("woman") || t.Contains("female") || t.Contains("fille"))
            return Woman;
        if (t.Contains("homme") || t.Contains("masculin") || t.Contains("man") || t.Contains("male") || t.Contains("garçon") || t.Contains("garcon"))
            return Man;
        return null;
    }

    public static string Genre(string sex) => sex == Woman ? "une femme" : "un homme";
    public static string Agreement(string sex) => sex == Woman ? "féminin" : "masculin";
}

/// <summary>Who the assistant is for one person: the name, sex, character and tu / vous they chose, or the computer's values
/// (<see cref="AppSettings"/>) for whatever they did not choose.</summary>
public sealed record AssistantIdentity(string Name, string Sex, string Character, bool Tutoiement)
{
    /// <summary>The computer's own identity (what the guest and a person who chose nothing get).</summary>
    public static AssistantIdentity Of(AppSettings s) => new(
        s.AssistantName.Trim().Length > 0 ? s.AssistantName.Trim() : "Georges",
        Sexes.Parse(s.AssistantSex) ?? Sexes.Man, s.AssistantCharacterPrompt, s.AssistantTutoiement);

    /// <summary>The person's choices over the computer's values; a null (never chosen) follows the computer. The computer's
    /// values are the guest's own choices (<paramref name="computer"/>, what Assistant › Identité changes with nobody
    /// recognised) over <c>.env</c>.</summary>
    public static AssistantIdentity For(PersonalSettings? mine, AppSettings s, PersonalSettings? computer = null)
    {
        var d = Over(Of(s), computer);
        return Over(d, mine);
    }

    private static AssistantIdentity Over(AssistantIdentity d, PersonalSettings? choice) => choice is null ? d : new AssistantIdentity(
        choice.AssistantName is { Length: > 0 } n ? n : d.Name,
        Sexes.Parse(choice.AssistantSex) ?? d.Sex,
        choice.AssistantCharacter ?? d.Character,
        choice.AssistantTutoiement ?? d.Tutoiement);
}

/// <summary>Everything the models are told about the person who is speaking and the assistant they talk to: the assistant's
/// identity for them, their sex and card, and since when the assistant has been at their service. The guest has only
/// the computer's identity. <paramref name="Id"/>: the voice profile id (null for the guest), which names the person to the
/// memory proxy.</summary>
public sealed record Persona(
    AssistantIdentity Assistant, string? Name = null, string? Sex = null, string? About = null, DateTimeOffset? Since = null,
    string? Id = null)
{
    /// <summary>The most characters of a card that go into a prompt.</summary>
    public const int MaxAboutChars = 600;

    public static Persona Guest(AppSettings s, PersonalSettings? computer = null) => new(AssistantIdentity.For(null, s, computer));

    /// <summary>The persona of a recognised person, from their settings and their voice profile.</summary>
    public static Persona Of(PersonalSettings? mine, AppSettings s, string? name, DateTimeOffset? since, PersonalSettings? computer = null) =>
        new(AssistantIdentity.For(mine, s, computer), name, Sexes.Parse(mine?.Sex), mine?.About, since);

    /// <summary>The persona with a known speaker's first name (the speaker recognition's name wins over a stale one).</summary>
    public Persona Named(string? name) => string.IsNullOrWhiteSpace(name) ? this : this with { Name = name };

    /// <summary>The card as it goes into a prompt: trimmed, on one line, cut at <see cref="MaxAboutChars"/>.</summary>
    public static string CleanAbout(string? about)
    {
        var one = string.Join(' ', (about ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        one = new string(one.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return one.Length > MaxAboutChars ? one[..MaxAboutChars].TrimEnd() + "…" : one;
    }

    /// <summary>« aujourd'hui », « 3 jours », « environ 2 semaines », « environ 2 mois », « environ 1 an et 2 mois »…</summary>
    public static string Duration(DateOnly since, DateOnly today)
    {
        var days = today.DayNumber - since.DayNumber;
        if (days <= 0) return "aujourd'hui même";
        if (days < 14) return days == 1 ? "1 jour" : $"{days} jours";
        if (days < 60) { var w = days / 7; return $"environ {w} semaines"; }
        var months = (today.Year - since.Year) * 12 + today.Month - since.Month - (today.Day < since.Day ? 1 : 0);
        if (months < 12) return $"environ {months} mois";
        var years = months / 12;
        var rest = months % 12;
        var y = years == 1 ? "1 an" : $"{years} ans";
        return rest == 0 ? $"environ {y}" : $"environ {y} et {rest} mois";
    }

    /// <summary>The sentence telling the models since when the assistant has been at the person's service, or "" (no date,
    /// no name, or an empty prompt).</summary>
    public string SinceSentence(AppSettings s, DateTimeOffset now)
    {
        if (Since is not { } created || string.IsNullOrWhiteSpace(Name) || s.SpeakerSincePrompt.Trim().Length == 0) return "";
        var local = TimeZoneInfo.ConvertTime(created, TimeZoneInfo.Local);
        var since = DateOnly.FromDateTime(local.DateTime);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local).DateTime);
        return s.SpeakerSincePrompt
            .Replace("{name}", SpeakerPrompts.Sanitize(Name), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", FrenchDates.Date(since), StringComparison.OrdinalIgnoreCase)
            .Replace("{duree}", Duration(since, today), StringComparison.OrdinalIgnoreCase);
    }
}
