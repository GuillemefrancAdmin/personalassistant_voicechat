using System.Globalization;
using System.Text;

namespace PersonalAssistant.VoiceChat.Core.Commands;

/// <summary>A spoken command: its control name, what the notice says when it runs, the phrases the command model
/// recognizes, and phrases only recognized in Gemma's transcript (natural forms missing from the small model's
/// vocabulary, such as « arrête »; kept out of the grammar so they are never misheard as another command).</summary>
public sealed record VoiceCommand(string Name, string Label, IReadOnlyList<string> Phrases, IReadOnlyList<string>? TranscriptOnly = null)
{
    public IEnumerable<string> AllPhrases => Phrases.Concat(TranscriptOnly ?? []);
}

/// <summary>A word the command recognizer heard, with its confidence (0..1). Out-of-grammar speech is "[unk]".</summary>
public readonly record struct RecognizedWord(string Word, double Confidence);

/// <summary>The commands, and the rule that turns what was heard into one of them: the whole recording must be exactly
/// one phrase, with no unknown word, every word at or above the command's threshold.</summary>
public static class VoiceCommands
{
    public const string Unknown = "[unk]";
    /// <summary>Default confidence each word of a command must reach; training sets a command's own.</summary>
    public const double DefaultThreshold = 0.85;
    /// <summary>Recordings with more speech than this are never commands (and are not decoded for one).</summary>
    public const double MaxSpeechMs = 3000;

    // Phrases checked against vosk-model-small-fr-0.22 with two synthetic voices (all at confidence 1.00); the
    // transcript-only forms come back as another word or « [unk] » from that model.
    public static readonly VoiceCommand Pause = new("pause", "pause", ["pause", "attends"]);
    public static readonly VoiceCommand Continue = new("continue", "reprise", ["continue", "reprends"]);
    public static readonly VoiceCommand Stop = new("stop", "arrêt", ["stop", "silence", "assez", "tais-toi"], ["arrête", "arrêtez", "ça suffit"]);
    public static readonly VoiceCommand Repeat = new("repeat", "répéter", ["redis", "encore une fois", "rejoue"], ["répète", "répète-moi ça"]);
    public static readonly VoiceCommand NewConversation = new("new_conversation", "nouvelle conversation", ["nouvelle conversation"]);
    public static readonly VoiceCommand NextVoice = new("next_voice", "voix suivante", ["change de voix", "voix suivante"]);
    public static readonly VoiceCommand PreviousVoice = new("previous_voice", "voix précédente", ["ancienne voix"], ["voix précédente"]);
    public static readonly VoiceCommand ChangeAvatar = new("change_avatar", "changer de visage", ["change de visage"]);
    public static readonly VoiceCommand MaleHead = new("male_head", "visage homme", ["visage homme"]);
    public static readonly VoiceCommand FemaleHead = new("female_head", "visage femme", ["visage femme"]);
    public static readonly VoiceCommand Sleep = new("sleep", "veille", ["mets-toi en veille"]);
    public static readonly VoiceCommand Wake = new("wake", "réveil", ["reviens"], ["réveille-toi"]);
    public static readonly VoiceCommand ExpandWebView = new("expand_web_view", "agrandir la page", ["agrandis la page"]);
    public static readonly VoiceCommand ShrinkWebView = new("shrink_web_view", "réduire la page", ["petite page", "remets la page"], ["réduis la page"]);
    public static readonly VoiceCommand CloseWebView = new("close_web_view", "fermer la page", ["ferme la page"]);
    public static readonly VoiceCommand Help = new("help", "aide", ["quelles sont les commandes"]);

    public static readonly IReadOnlyList<VoiceCommand> All =
    [
        Pause, Continue, Stop, Repeat, NewConversation, NextVoice, PreviousVoice, ChangeAvatar, MaleHead, FemaleHead,
        Sleep, Wake, ExpandWebView, ShrinkWebView, CloseWebView, Help,
    ];

    private static readonly Dictionary<string, VoiceCommand> ByPhrase =
        All.SelectMany(c => c.Phrases.Select(p => (Key: Normalize(p), Command: c))).ToDictionary(x => x.Key, x => x.Command);

    private static readonly Dictionary<string, VoiceCommand> ByText =
        All.SelectMany(c => c.AllPhrases.Select(p => (Key: Normalize(p), Command: c))).ToDictionary(x => x.Key, x => x.Command);

    public static VoiceCommand? ByName(string name) =>
        All.FirstOrDefault(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The phrases the command model recognizes, as its grammar is written ("[unk]" is added for anything else).</summary>
    public static IEnumerable<string> GrammarPhrases => All.SelectMany(c => c.Phrases);

    /// <summary>Lower case, no accents, apostrophes and hyphens as spaces, no punctuation, single spaces.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else sb.Append(' '); // apostrophes, hyphens, punctuation
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The command the recognizer heard, or null: the words must form exactly one phrase, contain no
    /// "[unk]", and each reach the command's threshold (<paramref name="thresholds"/> by name, else
    /// <see cref="DefaultThreshold"/>).</summary>
    public static VoiceCommand? Match(IReadOnlyList<RecognizedWord> words, IReadOnlyDictionary<string, double>? thresholds = null)
    {
        if (words.Count == 0 || words.Any(w => w.Word == Unknown)) return null;
        if (!ByPhrase.TryGetValue(Normalize(string.Join(' ', words.Select(w => w.Word))), out var command)) return null;
        var threshold = thresholds is not null && thresholds.TryGetValue(command.Name, out var t) ? t : DefaultThreshold;
        return words.All(w => w.Confidence >= threshold) ? command : null;
    }

    /// <summary>The command a transcript is exactly (case, accents and punctuation ignored), or null.</summary>
    public static VoiceCommand? MatchText(string transcript) =>
        ByText.TryGetValue(Normalize(transcript), out var command) ? command : null;

    /// <summary>Training: the threshold kept for a command recognized on every sample: the lowest word confidence
    /// minus 0.1, between 0.6 and 0.9.</summary>
    public static double TrainedThreshold(IEnumerable<double> lowestConfidences) =>
        Math.Round(Math.Clamp(lowestConfidences.Min() - 0.1, 0.6, 0.9), 2);
}

/// <summary>Recognizes the command phrases in a short recording, on the PC.</summary>
public interface ICommandRecognizer
{
    /// <summary>Null when it can be used, otherwise why not (shown in the option's tooltip).</summary>
    string? Unavailable { get; }

    /// <summary>The words heard in <paramref name="samples16k"/> (mono, 16 kHz, -1..1), limited to the command phrases
    /// and "[unk]"; empty when nothing was heard or the recognizer is unavailable.</summary>
    IReadOnlyList<RecognizedWord> Recognize(ReadOnlySpan<float> samples16k);
}
