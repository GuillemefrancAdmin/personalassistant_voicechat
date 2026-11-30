using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Text;

/// <summary>Recognises a question about the user themselves or about what the assistant remembers of them
/// (« Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? », « Tu te souviens de mon projet ? »,
/// « Quel genre de projet est-ce que j'aime ? »). For those the app asks the proxy for the user's whole profile: the search
/// by the question alone misses notes worded differently. A wrong match only adds notes; a miss is today's behaviour.</summary>
public static class PersonalQuestions
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Asking the assistant to remember or tell what it knows of the person.
    private static readonly Regex Memory = new(
        @"\b(te|vous)\s+(souviens|souvenez|rappelles|rappelez)\b"
        + @"|\b(souviens|souvenez|rappelles|rappelez)[- ](tu|vous)\b"
        + @"|\b(as|avez)[- ]?(tu|vous)?\s+(retenu|gard[ée]|m[ée]moris[ée]|not[ée]|enregistr[ée])\b"
        + @"|\b(sais|savez|connais|connaissez)\b[^?.!]{0,30}\b(moi|mon|ma|mes|ce que j'|ce que je|qui je suis|où j'|où je)\b",
        Options);

    // « Qu'est-ce que tu sais de moi », « que sais-tu de moi », « ce que tu sais sur moi ».
    private static readonly Regex KnowAboutMe = new(
        @"\b(sais|savez|connais|connaissez|retiens|retenez|as retenu|avez retenu)(?:[- ](?:tu|vous))?\s+(?:de|sur|à propos de)\s+moi\b", Options);

    // « Quel est mon nom », « Comment s'appelle ma fille », « C'est quand mon anniversaire », « Où est ma… ».
    private static readonly Regex Possessive = new(
        @"^\s*(?:est[- ]ce que\s+|dis[- ]moi\s+)?(?:quel(?:le)?s?|qui|où|quand|combien|c'est\s+(?:quand|quoi|qui|où)|comment\s+(?:s'appelle|s'appellent))\b[^?.!]{0,30}\b(?:mon|ma|mes)\b",
        Options);

    // « Quel genre de projet est-ce que j'aime », « qu'est-ce que j'aime », « quel âge j'ai », « où j'habite ».
    private static readonly Regex FirstPerson = new(
        @"(?:\bquel(?:le)?s?\b[^?.!]{0,40}|\bqu'est[- ]ce que\s+|\bque\s+|\bo[uù]\s+(?:est[- ]ce que\s+)?)(?:j'|je\s+)(?:aime|adore|préfère|prefere|fais|suis|veux|ai|avais|habite|travaille|vis|possède|connais|m'appelle|déteste|mange|joue|étudie)\b",
        Options);

    // Who am I, what is my name.
    private static readonly Regex Identity = new(
        @"\bqui\s+suis[- ]je\b|\bcomment\s+(?:je\s+m'appelle|m'appelles[- ]tu|tu\s+m'appelles)\b|\b(?:sais|savez)[- ]?(?:tu|vous)?\s+(?:qui\s+je\s+suis|comment\s+je\s+m'appelle)\b",
        Options);

    /// <summary>True when <paramref name="question"/> is about the user or about what the assistant remembers of them.</summary>
    public static bool IsAboutUser(string? question)
    {
        if (string.IsNullOrWhiteSpace(question)) return false;
        var text = question.Trim().Replace('’', '\'').Replace('‘', '\'');
        return Memory.IsMatch(text) || KnowAboutMe.IsMatch(text) || Possessive.IsMatch(text) || FirstPerson.IsMatch(text) || Identity.IsMatch(text);
    }
}
