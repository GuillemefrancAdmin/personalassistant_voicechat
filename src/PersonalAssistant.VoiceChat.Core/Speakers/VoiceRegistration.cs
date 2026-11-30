using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Search;

namespace PersonalAssistant.VoiceChat.Core.Speakers;

public enum RegistrationStep { Idle, Offered, AskingName, ConfirmingName, Reading, Enrolling, Ended }

/// <summary>How the person answered a yes/no step of the registration.</summary>
public enum RegistrationReply { Yes, No, Never, Cancel, Other }

/// <summary>How a registration ended. <see cref="Question"/>: the reply to the offer was an ordinary question, which goes
/// back to the answer path.</summary>
public enum RegistrationOutcome { Created, Declined, Never, Cancelled, Timeout, Question }

/// <summary>What to do after a step: the line to say (null: nothing), whether the registration ended, and whether the
/// three recordings are in and the voice is to be enrolled now.</summary>
public sealed record RegistrationTurn(string? Say = null, RegistrationOutcome? Ended = null, bool Enroll = false);

/// <summary>The spoken lines of the registration, in French, as the assistant says them.</summary>
public static class RegistrationLines
{
    public const string Offer = "Je ne reconnais pas ta voix. Veux-tu créer un profil ?";
    public const string AskName = "Comment t'appelles-tu ?";
    public const string NameRetry = "Je n'ai pas compris. Comment t'appelles-tu ?";
    public const string NameAgain = "D'accord. Comment t'appelles-tu ?";
    public const string GiveUp = "Je n'ai pas compris ton prénom. On réessaiera une autre fois.";
    public const string Declined = "D'accord, pas de souci.";
    public const string Never = "C'est noté, je ne te le proposerai plus.";
    public const string Cancelled = "D'accord, j'arrête.";
    public const string Timeout = "On reprendra plus tard.";
    public const string Saving = "Merci, je retiens ta voix.";

    public static string Confirm(string name) => $"Je t'appelle {name}, c'est bien ça ?";
    public static string ConfirmRetry(string name) => $"Réponds par oui ou non : je t'appelle {name}, c'est bien ça ?";
    public static string NameProblem(string problem) => $"{problem} Quel autre prénom veux-tu utiliser ?";
    public static string FirstSentence(string name, string sentence) => $"Parfait, {name}. Je vais retenir ta voix. Lis cette phrase : {sentence}";
    public static string NextSentence(string sentence) => $"Merci. Phrase suivante : {sentence}";
    public static string TooShort(string sentence) => $"C'était trop court. Relis la phrase : {sentence}";
    public static string Done(string name) => $"C'est noté, {name}.";
}

/// <summary>The spoken registration of a new voice, as a state machine with no audio and no window: the offer, the first
/// name asked and confirmed (three tries at most), then the three sentences read one by one. Each input returns what to
/// say and whether to go on. An input that does not belong to the current step does nothing.</summary>
public sealed class VoiceRegistration(IReadOnlyList<string> sentences, Func<string, string?> nameProblem)
{
    public const int MaxNameAttempts = 3;

    private int _nameAttempts;

    public RegistrationStep Step { get; private set; } = RegistrationStep.Idle;
    public string? Name { get; private set; }
    /// <summary>The sentence being read (0-based).</summary>
    public int SentenceIndex { get; private set; }
    public string? CurrentSentence => Step == RegistrationStep.Reading ? sentences[SentenceIndex] : null;
    public bool IsOpen => Step is not (RegistrationStep.Idle or RegistrationStep.Ended);

    /// <summary>Starts: the offer is made.</summary>
    public RegistrationTurn Offer()
    {
        Step = RegistrationStep.Offered;
        Name = null;
        SentenceIndex = 0;
        _nameAttempts = 0;
        return new(Say: RegistrationLines.Offer);
    }

    /// <summary>The reply to the offer or to « je t'appelle … ? ».</summary>
    public RegistrationTurn Reply(RegistrationReply reply)
    {
        if (Step == RegistrationStep.Offered)
            return reply switch
            {
                RegistrationReply.Yes => Ask(RegistrationLines.AskName),
                RegistrationReply.No => End(RegistrationOutcome.Declined, RegistrationLines.Declined),
                RegistrationReply.Never => End(RegistrationOutcome.Never, RegistrationLines.Never),
                RegistrationReply.Cancel => End(RegistrationOutcome.Cancelled, RegistrationLines.Cancelled),
                _ => End(RegistrationOutcome.Question, null),
            };
        if (Step != RegistrationStep.ConfirmingName) return new();
        switch (reply)
        {
            case RegistrationReply.Yes:
                Step = RegistrationStep.Reading;
                SentenceIndex = 0;
                return new(Say: RegistrationLines.FirstSentence(Name!, sentences[0]));
            case RegistrationReply.No:
                return NameFailed(RegistrationLines.NameAgain);
            case RegistrationReply.Never or RegistrationReply.Cancel:
                return End(RegistrationOutcome.Cancelled, RegistrationLines.Cancelled);
            default:
                return ++_nameAttempts >= MaxNameAttempts
                    ? End(RegistrationOutcome.Cancelled, RegistrationLines.GiveUp)
                    : new(Say: RegistrationLines.ConfirmRetry(Name!));
        }
    }

    /// <summary>The first name heard (null: none could be made out).</summary>
    public RegistrationTurn HearName(string? name)
    {
        if (Step != RegistrationStep.AskingName) return new();
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return NameFailed(RegistrationLines.NameRetry);
        if (nameProblem(name) is { } problem) return NameFailed(RegistrationLines.NameProblem(problem));
        Name = name;
        Step = RegistrationStep.ConfirmingName;
        return new(Say: RegistrationLines.Confirm(name));
    }

    /// <summary>A recording of the sentence being read: whether it holds enough speech. After the third valid one the
    /// voice is to be enrolled.</summary>
    public RegistrationTurn RecordingChecked(bool longEnough)
    {
        if (Step != RegistrationStep.Reading) return new();
        if (!longEnough) return new(Say: RegistrationLines.TooShort(sentences[SentenceIndex]));
        if (++SentenceIndex < sentences.Count) return new(Say: RegistrationLines.NextSentence(sentences[SentenceIndex]));
        Step = RegistrationStep.Enrolling;
        return new(Say: RegistrationLines.Saving, Enroll: true);
    }

    /// <summary>The voice was saved.</summary>
    public RegistrationTurn Enrolled() =>
        Step == RegistrationStep.Enrolling ? End(RegistrationOutcome.Created, RegistrationLines.Done(Name!)) : new();

    /// <summary>Saving failed (the name was taken at the last moment, say): the name is asked for again, and the sentences
    /// are read again.</summary>
    public RegistrationTurn EnrollFailed(string problem)
    {
        if (Step != RegistrationStep.Enrolling) return new();
        SentenceIndex = 0;
        Name = null;
        return NameFailed(RegistrationLines.NameProblem(problem));
    }

    public RegistrationTurn Cancel() =>
        IsOpen ? End(RegistrationOutcome.Cancelled, RegistrationLines.Cancelled) : new();

    /// <summary>No reply came in time: the offer closes in silence, a later step with a short line.</summary>
    public RegistrationTurn TimedOut() =>
        !IsOpen ? new() : End(RegistrationOutcome.Timeout, Step == RegistrationStep.Offered ? null : RegistrationLines.Timeout);

    private RegistrationTurn Ask(string line)
    {
        Step = RegistrationStep.AskingName;
        return new(Say: line);
    }

    /// <summary>The name was not heard, was refused, or was not confirmed: ask again, up to three times.</summary>
    private RegistrationTurn NameFailed(string line)
    {
        if (++_nameAttempts >= MaxNameAttempts) return End(RegistrationOutcome.Cancelled, RegistrationLines.GiveUp);
        Name = null;
        return Ask(line);
    }

    private RegistrationTurn End(RegistrationOutcome outcome, string? line)
    {
        Step = RegistrationStep.Ended;
        return new(Say: line, Ended: outcome);
    }
}

/// <summary>The obvious spoken replies of the registration, recognised without a model.</summary>
public static partial class RegistrationReplies
{
    [GeneratedRegex(@"(ne\s+(me\s+)?(le\s+)?(demande|propose|proposez|demandez)\s+plus|plus\s+jamais|ne\s+plus\s+(me\s+)?(le\s+)?(demander|proposer)|arr[êe]te\s+de\s+(me\s+)?(le\s+)?(demander|proposer)|jamais)\b")]
    private static partial Regex NeverRe();

    [GeneratedRegex(@"^(annule|annuler|annulez|laisse\s+tomber|laissez\s+tomber|abandonne|arr[êe]te|arr[êe]tons)\b")]
    private static partial Regex CancelRe();

    /// <summary>The reply for the common short words, or null when a model has to decide.</summary>
    public static RegistrationReply? Quick(string text)
    {
        var t = text.ToLowerInvariant().Replace('’', '\'').Trim().TrimStart('«', '"', '\'', ' ');
        if (t.Length == 0) return null;
        if (t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 8)
        {
            if (NeverRe().IsMatch(t)) return RegistrationReply.Never;
            if (CancelRe().IsMatch(t)) return RegistrationReply.Cancel;
        }
        return SearchReplies.Quick(text) switch
        {
            ConfirmReply.Yes => RegistrationReply.Yes,
            ConfirmReply.No => RegistrationReply.No,
            _ => null,
        };
    }

    /// <summary>The model's one-word classification (OUI, NON, JAMAIS, ANNULER, anything else).</summary>
    public static RegistrationReply Parse(string word)
    {
        var first = word.ToUpperInvariant().Trim(' ', '.', '!', '«', '»', '"')
            .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return first switch
        {
            "OUI" => RegistrationReply.Yes,
            "NON" => RegistrationReply.No,
            "JAMAIS" => RegistrationReply.Never,
            "ANNULER" or "ANNULE" => RegistrationReply.Cancel,
            _ => RegistrationReply.Other,
        };
    }
}

/// <summary>The first name in what the person said (« je m'appelle Marie »).</summary>
public static partial class NameExtraction
{
    [GeneratedRegex(@"^(?:(?:euh|alors|bonjour|salut|plut[ôo]t|disons|ben|bon)\s*,?\s+)*(?:je\s+m'appelle|je\s+me\s+nomme|je\s+m'?\s*appelle|mon\s+pr[ée]nom\s+(?:c'est|est)|mon\s+nom\s+(?:c'est|est)|moi\s*,?\s+c'est|appelle[- ]moi|appelle[- ]toi|appelez[- ]vous|je\s+(?:veux|voudrais)\s+que\s+tu\s+(?:t'appelles|t'appelle)|tu\s+t'appelles|ton\s+pr[ée]nom\s+(?:c'est|est|sera)|ton\s+nom\s+(?:c'est|est|sera)|je\s+t'appelle(?:rai)?|c'est)(?:\s+|$)", RegexOptions.IgnoreCase)]
    private static partial Regex LeadRe();

    [GeneratedRegex(@"^[\p{L}][\p{L}'’-]*$")]
    private static partial Regex WordRe();

    /// <summary>« plutôt », « alors », « euh » before a bare name (« Plutôt Jules »).</summary>
    [GeneratedRegex(@"^(?:(?:euh|alors|plut[ôo]t|disons|ben|bon)\s*,?\s+)+", RegexOptions.IgnoreCase)]
    private static partial Regex SoftenerRe();

    /// <summary>The name when it is plain (one or two words after the usual lead-in), capitalised; null when a model has
    /// to find it.</summary>
    public static string? Quick(string transcript)
    {
        var text = transcript.Replace('’', '\'').Trim().Trim('.', '!', ',', '«', '»', '"', ' ');
        text = LeadRe().Replace(text, "").Trim().Trim('.', '!', ',', ' ');
        text = SoftenerRe().Replace(text, "").Trim();
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 2 || !words.All(w => WordRe().IsMatch(w))) return null;
        return string.Join(' ', words.Select(Capitalize));
    }

    /// <summary>« marie » and « MARIE » become « Marie », « jean-pierre » « Jean-Pierre »; a name already written with
    /// capitals inside (« McAdam ») is kept.</summary>
    public static string Capitalize(string word)
    {
        if (word.Skip(1).Any(char.IsUpper) && word.Any(char.IsLower)) return word;
        return string.Join('-', word.Split('-').Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..].ToLowerInvariant()));
    }

    /// <summary>The model's answer as a name: its first line without quotes, null for « AUCUN » or an empty answer.</summary>
    public static string? Parse(string modelAnswer)
    {
        var line = (modelAnswer.Split('\n').FirstOrDefault() ?? "").Trim().Trim('"', '«', '»', '.', ' ');
        if (line.Length == 0 || line.Equals("AUCUN", StringComparison.OrdinalIgnoreCase)) return null;
        return Quick(line);
    }
}
