using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.Core.Tts;

/// <summary>The emotion a conversation is spoken with (« Émotion de la voix »), chosen by the model at the start of its first answer.</summary>
/// <param name="Current">The conversation's emotion so far (a <see cref="ConversationEmotion"/> id).</param>
/// <param name="Chosen">The model already chose one in this conversation (false for a new conversation: it picks from the first question).</param>
public sealed record EmotionContext(string Current, bool Chosen);

/// <summary>The six emotions, their French labels, the speaking speed of each, and how a model's word for one is read.</summary>
public static class ConversationEmotion
{
    public const string Neutre = "neutre";
    public const string Calme = "calme";
    public const string Joyeux = "joyeux";
    public const string Enthousiaste = "enthousiaste";
    public const string Compatissant = "compatissant";
    public const string Serieux = "serieux";

    /// <summary>Every emotion id, in the order the prompt lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Neutre, Calme, Joyeux, Enthousiaste, Compatissant, Serieux];

    /// <summary>The speaking speed of an emotion (Voice Studio's <c>speed</c>): a little slower when calm, compassionate or serious,
    /// a little faster when joyful or enthusiastic.</summary>
    public static double Speed(string emotion) => emotion switch
    {
        Calme => 0.95,
        Compatissant => 0.92,
        Serieux => 0.97,
        Joyeux => 1.04,
        Enthousiaste => 1.08,
        _ => 1.0,
    };

    /// <summary>The emotion in French, as shown (« sérieux »).</summary>
    public static string Label(string emotion) => emotion == Serieux ? "sérieux" : emotion;

    /// <summary>The id of a word a model wrote for an emotion (« Joyeuse », « sérieux », « triste »), or null when it is none.</summary>
    public static string? Parse(string? word)
    {
        var w = Plain(word);
        if (w.Length == 0) return null;
        foreach (var id in All)
            if (w == id) return id;
        return w switch
        {
            "neutral" or "normal" => Neutre,
            "calm" or "calmes" or "apaise" or "apaisee" or "doux" or "douce" => Calme,
            "joyeuse" or "joyeux" or "joie" or "heureux" or "heureuse" or "gai" or "gaie" or "happy" or "joyful" => Joyeux,
            "enthousiaste" or "enthousiasme" or "excite" or "excitee" or "excited" or "enthusiastic" => Enthousiaste,
            "compatissante" or "compassion" or "triste" or "tristesse" or "empathique" or "empathie" or "sad" or "sympathique" or "tendre" => Compatissant,
            "serieuse" or "grave" or "serious" => Serieux,
            _ => null,
        };
    }

    /// <summary>Lower case without accents or surrounding spaces.</summary>
    internal static string Plain(string? text)
    {
        var builder = new StringBuilder();
        foreach (var c in (text ?? "").Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString().Trim();
    }

    /// <summary>The emotion instruction for the prompts: the markers to choose from and the conversation's current emotion.</summary>
    public static string Instruction(string template, EmotionContext context)
    {
        var current = context.Chosen
            ? Label(context.Current)
            : "aucun encore, c'est le début de la conversation : choisis-le d'après ce que la personne dit";
        return template.Replace("{ton}", current, StringComparison.Ordinal);
    }

    /// <summary>The instruction for the continuation (written after the opener, which carries the marker): the tone only, no marker.</summary>
    public static string ContinuationInstruction(string template, EmotionContext context) =>
        template.Replace("{ton}", Label(context.Current), StringComparison.Ordinal);
}

/// <summary>The marker a model writes at the start of its answer (<c>[ton:joyeux]</c>), taken off before the text is shown or spoken.</summary>
public static partial class EmotionMarker
{
    public const int MaxHeldChars = 40;

    [GeneratedRegex(@"\[\s*ton\s*:\s*(?<w>[^\]\n]{1,24}?)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();

    /// <summary>The text without any marker (and the space before each), as it came: nothing else is trimmed.</summary>
    public static string Remove(string text) => RemoveRegex().Replace(text, "");

    [GeneratedRegex(@"\s*\[\s*ton\s*:\s*[^\]\n]{1,24}?\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex RemoveRegex();

    /// <summary>The emotion a text's first marker names, or null.</summary>
    public static string? Find(string text) =>
        Marker().Match(text) is { Success: true } m ? ConversationEmotion.Parse(m.Groups["w"].Value) : null;

    internal static (string? Emotion, int Length)? ReadAtStart(string trimmed)
    {
        var m = Marker().Match(trimmed);
        return m.Success && m.Index == 0 ? (ConversationEmotion.Parse(m.Groups["w"].Value), m.Length) : null;
    }
}

/// <summary>Reads one answer's text for its emotion marker. The marker comes first, so only a text that starts with « [ » is held back (until
/// the bracket closes, or <see cref="EmotionMarker.MaxHeldChars"/> characters): any other text goes on at once, with the conversation's
/// emotion kept. A marker written later in the answer is dropped.</summary>
public sealed class EmotionStream(string current)
{
    private readonly StringBuilder _held = new();
    private bool _decided;
    private bool _trimNext; // the marker came alone: the first text after it loses its leading space

    /// <summary>The emotion of this answer: the conversation's until the marker says another.</summary>
    public string Emotion { get; private set; } = current;

    /// <summary>The emotion is known: the text may be shown and spoken.</summary>
    public bool Decided => _decided;

    /// <summary>The text to pass on for <paramref name="delta"/> (empty while the start of the answer is held).</summary>
    public string Feed(string delta)
    {
        if (_decided)
        {
            var text = EmotionMarker.Remove(delta);
            if (_trimNext && text.Length > 0) { _trimNext = false; text = text.TrimStart(); }
            return text;
        }
        _held.Append(delta);
        var all = _held.ToString();
        var trimmed = all.TrimStart();
        if (trimmed.Length == 0) return "";
        if (trimmed[0] != '[') return Release(all);
        if (!trimmed.Contains(']') && trimmed.Length < EmotionMarker.MaxHeldChars) return "";
        if (EmotionMarker.ReadAtStart(trimmed) is { } found)
        {
            if (found.Emotion is { } emotion) Emotion = emotion;
            _decided = true;
            _held.Clear();
            var after = trimmed[found.Length..].TrimStart();
            _trimNext = after.Length == 0;
            return after;
        }
        return Release(all);
    }

    /// <summary>What is still held when the text ends (nothing was a marker).</summary>
    public string Flush() => _decided ? "" : Release(_held.ToString());

    private string Release(string text)
    {
        _decided = true;
        _held.Clear();
        return EmotionMarker.Remove(text);
    }
}

/// <summary>The emotion variants of a voice in Voice Studio: a voice named « &lt;voix&gt; - &lt;émotion&gt; » is the recording of « &lt;voix&gt; »
/// in that emotion. OmniVoice copies the delivery of its reference clip, so speaking with the variant gives the emotion.</summary>
public static class EmotionVoices
{
    private const string Separator = " - ";

    /// <summary>The voices without the variants, and the variants' ids by (plain voice name, emotion id).</summary>
    public static (IReadOnlyList<VoiceInfo> Voices, IReadOnlyDictionary<(string Voice, string Emotion), string> Variants) Split(IReadOnlyList<VoiceInfo> items)
    {
        var plain = new List<VoiceInfo>();
        var variants = new Dictionary<(string, string), string>();
        foreach (var v in items)
        {
            if (Variant(v.Name) is { } found && !variants.ContainsKey(found)) variants[found] = v.Id;
            else if (Variant(v.Name) is null) plain.Add(v);
        }
        return (plain, variants);
    }

    /// <summary>« Male-standard - joyeux » is (« male-standard », joyeux); a name that is not a variant gives null.</summary>
    internal static (string Voice, string Emotion)? Variant(string name)
    {
        var cut = name.LastIndexOf(Separator, StringComparison.Ordinal);
        if (cut <= 0) return null;
        var emotion = ConversationEmotion.Parse(name[(cut + Separator.Length)..]);
        return emotion is null || emotion == ConversationEmotion.Neutre ? null : (ConversationEmotion.Plain(name[..cut]), emotion);
    }

    /// <summary>The voice id to speak <paramref name="voiceName"/> with in <paramref name="emotion"/>: its variant when it has one, else null.</summary>
    public static string? VariantId(IReadOnlyDictionary<(string Voice, string Emotion), string>? variants, string? voiceName, string emotion) =>
        variants is not null && voiceName is { Length: > 0 } && variants.TryGetValue((ConversationEmotion.Plain(voiceName), emotion), out var id) ? id : null;
}
