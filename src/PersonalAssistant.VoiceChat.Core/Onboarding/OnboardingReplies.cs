using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Onboarding;

/// <summary>The words that steer the onboarding, whatever the question: skip, later, cancel, yes, no.</summary>
public enum OnboardingControl { None, Skip, Later, Cancel, Yes, No, Never, Repeat, Keep }

/// <summary>Replies recognised without a model. A control word counts only when it is the whole reply (« passer » skips,
/// « je vais passer à Québec » is an answer).</summary>
public static partial class OnboardingReplies
{
    private const string Please = @"(?:\s+s'il\s+(?:te|vous)\s+pla[iî]t)?";

    [GeneratedRegex(@"^(?:ok\s+|bon\s+|euh\s+)?(?:je\s+)?(?:pass(?:e|er|ez|é)|on\s+passe|passons|saut(?:e|er|ez)|suivant|suivante|pas\s+envie|je\s+(?:ne\s+)?(?:veux|pr[ée]f[èe]re)\s+pas\s+(?:r[ée]pondre|dire))" + Please + "$")]
    private static partial Regex SkipRe();

    [GeneratedRegex(@"^(?:ok\s+|bon\s+)?(?:plus\s+tard|pas\s+maintenant|une\s+autre\s+fois|on\s+verra\s+plus\s+tard|on\s+(?:continue|reprend)\s+plus\s+tard|je\s+n'ai\s+pas\s+le\s+temps)" + Please + "$")]
    private static partial Regex LaterRe();

    [GeneratedRegex(@"^(?:ok\s+)?(?:annule|annuler|annulez|laisse\s+tomber|laissez\s+tomber|j'arr[êe]te|on\s+arr[êe]te|abandonne|ça\s+suffit|ca\s+suffit)" + Please + "$")]
    private static partial Regex CancelRe();

    [GeneratedRegex(@"^(?:ok\s+)?(?:r[ée]p[èe]te|r[ée]p[ée]tez|encore(?:\s+une\s+fois)?|rejoue|rejoue[- ]les|redis|vas-y\s+encore)" + Please + "$")]
    private static partial Regex RepeatRe();

    [GeneratedRegex(@"^(?:ok\s+)?(?:garde(?:-le|-la|r)?(?:\s+(?:comme\s+[çc]a|tel\s+quel))?|[çc]a\s+(?:me\s+)?va(?:\s+(?:tr[èe]s\s+)?bien)?|comme\s+(?:[çc]a|avant)|ne\s+change\s+(?:rien|pas)|reste\s+comme\s+[çc]a|je\s+(?:le\s+)?garde|laisse(?:-le)?\s+comme\s+[çc]a|on\s+garde)" + Please + "$")]
    private static partial Regex KeepRe();

    private static string Clean(string text) =>
        text.ToLowerInvariant().Replace('’', '\'').Trim().TrimStart('«', '"', '\'', ' ').TrimEnd('.', '!', '?', '»', '"', ' ', ',');

    /// <summary>The control the whole reply is, or <see cref="OnboardingControl.None"/> (the reply is an answer).</summary>
    public static OnboardingControl Control(string text)
    {
        var t = Clean(text);
        if (t.Length == 0 || t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 9) return OnboardingControl.None;
        if (SkipRe().IsMatch(t)) return OnboardingControl.Skip;
        if (LaterRe().IsMatch(t)) return OnboardingControl.Later;
        if (CancelRe().IsMatch(t)) return OnboardingControl.Cancel;
        if (KeepRe().IsMatch(t)) return OnboardingControl.Keep;
        if (RepeatRe().IsMatch(t)) return OnboardingControl.Repeat;
        return RegistrationReplies.Quick(text) switch
        {
            RegistrationReply.Yes => OnboardingControl.Yes,
            RegistrationReply.No => OnboardingControl.No,
            RegistrationReply.Never => OnboardingControl.Never,
            RegistrationReply.Cancel => OnboardingControl.Cancel,
            _ => OnboardingControl.None,
        };
    }

    private static readonly (string Word, int Number)[] Ordinals =
    [
        ("premier", 1), ("première", 1), ("premiere", 1), ("un", 1), ("une", 1), ("1", 1), ("1er", 1), ("1re", 1),
        ("deuxième", 2), ("deuxieme", 2), ("second", 2), ("seconde", 2), ("deux", 2), ("2", 2), ("2e", 2),
        ("troisième", 3), ("troisieme", 3), ("trois", 3), ("3", 3), ("3e", 3),
        ("quatrième", 4), ("quatrieme", 4), ("quatre", 4), ("4", 4), ("4e", 4),
        ("cinquième", 5), ("cinquieme", 5), ("cinq", 5), ("5", 5), ("5e", 5),
        ("sixième", 6), ("sixieme", 6), ("six", 6), ("6", 6), ("6e", 6),
    ];

    /// <summary>The voice number in « la deuxième », « numéro 2 », « celle-là, la trois », or null.</summary>
    public static int? Number(string text)
    {
        var words = Clean(text).Split([' ', '-', ',', '\''], StringSplitOptions.RemoveEmptyEntries);
        // « la une » and « la deuxième » both end with the number: the last number word wins.
        for (var i = words.Length - 1; i >= 0; i--)
            foreach (var (word, number) in Ordinals)
                if (words[i] == word) return number;
        return null;
    }

    /// <summary>« homme » or « femme » when the whole reply says it (« une femme », « un homme », « féminin »), or null.</summary>
    public static string? Sex(string text)
    {
        var t = Clean(text);
        if (Regex.IsMatch(t, @"\b(femme|f[ée]minin|fille|dame|woman|female)\b")) return Sexes.Woman;
        if (Regex.IsMatch(t, @"\b(homme|masculin|gar[çc]on|mec|monsieur|man|male)\b")) return Sexes.Man;
        return null; // whole words only: « romantique » is not « man »
    }

    /// <summary>true for « vouvoie-moi », « on se vouvoie », « vous »; false for « tutoie-moi », « tu », « on se tutoie »;
    /// null when neither is said.</summary>
    public static bool? Tutoiement(string text)
    {
        var t = Clean(text);
        if (Regex.IsMatch(t, @"\bvouvoi|\bvous\b")) return false;
        if (Regex.IsMatch(t, @"\btutoi|\btu\b|\btoi\b")) return true;
        return null;
    }
}
