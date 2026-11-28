namespace PersonalAssistant.VoiceChat.Core.Text;

/// <summary>How a turn looks like it ends, judged from the transcript of what was said so far.</summary>
public enum TurnEnd
{
    /// <summary>Nothing tells: keep the pause the level-based rules chose.</summary>
    Unknown,
    /// <summary>A finished sentence: the question can be sent at the short pause.</summary>
    Finished,
    /// <summary>The speaker is probably still thinking (« …si », « …euh »): wait longer.</summary>
    Continues,
}

/// <summary>Reads a transcript's ending to tell a finished question from a pause in the middle of one.</summary>
public static class TurnEnding
{
    /// <summary>French words that cannot end a sentence: after one, more is coming (conjunctions, prepositions,
    /// articles, possessives, hesitations).</summary>
    private static readonly HashSet<string> Connectors = new(StringComparer.Ordinal)
    {
        "et", "mais", "ou", "donc", "or", "ni", "car", "parce", "que", "qu", "qui", "si", "quand", "comme", "puis", "alors",
        "de", "du", "des", "d", "le", "la", "les", "l", "un", "une", "à", "au", "aux", "en", "dans", "sur", "sous", "par",
        "pour", "avec", "sans", "chez", "vers", "entre", "mon", "ma", "mes", "ton", "ta", "tes", "son", "sa", "ses", "ce",
        "cette", "ces", "notre", "votre", "leur", "leurs", "euh", "heu", "hum", "hmm", "ben", "bah", "genre",
    };

    /// <summary>Classifies the ending of <paramref name="transcript"/>. « ? » and « ! » finish a turn; « . » and « … »
    /// finish it unless the last word is one that cannot end a sentence (« …parce que. », « …euh… »); without any final
    /// punctuation only such a word is telling (<see cref="TurnEnd.Continues"/>).</summary>
    public static TurnEnd Classify(string? transcript)
    {
        var text = (transcript ?? "").Trim().TrimEnd('"', '»', '”', ')', ' ');
        if (text.Length == 0) return TurnEnd.Unknown;
        var last = text[^1];
        if (last is '?' or '!') return TurnEnd.Finished;
        var connector = Connectors.Contains(LastWord(text));
        if (connector) return TurnEnd.Continues;
        return last is '.' or '…' ? TurnEnd.Finished : TurnEnd.Unknown;
    }

    /// <summary>The last word, lower case, without trailing punctuation (« l'… » gives « l »).</summary>
    private static string LastWord(string text)
    {
        var end = text.Length;
        while (end > 0 && !char.IsLetterOrDigit(text[end - 1])) end--;
        var start = end;
        while (start > 0 && char.IsLetterOrDigit(text[start - 1])) start--;
        return text[start..end].ToLowerInvariant();
    }
}
