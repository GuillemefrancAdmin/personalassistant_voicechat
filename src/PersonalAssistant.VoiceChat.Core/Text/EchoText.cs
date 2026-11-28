using System.Globalization;
using System.Text;
using PersonalAssistant.VoiceChat.Core.Stt;

namespace PersonalAssistant.VoiceChat.Core.Text;

/// <summary>Tells whether what the microphone heard while the assistant was speaking is the assistant's own voice
/// coming back: the transcript is empty (Whisper's stock silence sentences count as empty), or most of its words
/// are, in order, words the assistant was saying.</summary>
public static class EchoText
{
    /// <summary>Share of the transcript's words that must be found in the spoken text.</summary>
    public const double MinShare = 0.7;
    /// <summary>Fewest matching words: a short repeat of a word or two is a user answering, not an echo.</summary>
    public const int MinWords = 3;

    /// <summary>True when <paramref name="transcript"/> is empty, or at least <see cref="MinShare"/> of its words (and
    /// <see cref="MinWords"/>) appear in order, close together, in <paramref name="spoken"/>. Compared without case,
    /// accents or punctuation.</summary>
    public static bool Matches(string? transcript, string? spoken)
    {
        if (WhisperText.Clean(transcript ?? "").Length == 0) return true;
        var heard = Words(transcript!);
        if (heard.Length == 0) return true;
        var said = Words(spoken ?? "");
        var matched = BestRun(heard, said);
        return matched >= MinWords && matched >= Math.Ceiling(heard.Length * MinShare);
    }

    /// <summary>The most heard words found in order inside one stretch of the spoken words (at most twice as long as
    /// what was heard), so scattered common words of a long answer do not add up to a match.</summary>
    private static int BestRun(string[] heard, string[] said)
    {
        var span = heard.Length * 2;
        var best = 0;
        for (var start = 0; start < said.Length; start++)
        {
            var at = start;
            var matched = 0;
            var end = Math.Min(said.Length, start + span);
            foreach (var word in heard)
            {
                var found = Array.IndexOf(said, word, at, end - at);
                if (found < 0) continue;
                matched++;
                at = found + 1;
                if (at >= end) break;
            }
            best = Math.Max(best, matched);
            if (best == heard.Length) break;
        }
        return best;
    }

    /// <summary>Lower case words without accents or punctuation.</summary>
    internal static string[] Words(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
