using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Tts;

/// <summary>Cuts a streamed answer into chunks to synthesize (port of the web UI's
/// <c>speakNewSentences</c>). One instance per answer.
/// <list type="bullet">
/// <item>"block": the whole answer once it is complete.</item>
/// <item>"first": the first sentence as soon as it is written, then the rest in one chunk once complete.</item>
/// <item>"sentences": the first chunk stops at the first clause (5+ words) so the first sound
/// comes early, then one chunk per sentence.</item>
/// </list></summary>
public sealed partial class SpeechChunker(Func<string> strategy)
{
    public const int OneShotMaxChars = 4000; // Voice Studio's /v1/audio/speech limit is 4096
    public const int FirstChunkMinWords = 5; // first chunk ends at the first clause of 5+ words
    public const int FirstChunkMaxWords = 12; // ...or after 12 words if there is no punctuation

    private int _spokenUpTo;

    public SpeechChunker(string strategy) : this(() => strategy) { }

    [GeneratedRegex(@"[.!?…](?=\s)")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"[,;:.!?…](?=\s)")]
    private static partial Regex ClauseEnd();

    [GeneratedRegex(@"\S+")]
    private static partial Regex Word();

    /// <summary>Feeds the full answer so far; returns the new chunks to synthesize, in order.</summary>
    public IReadOnlyList<string> Feed(string full, bool final)
    {
        var chunks = new List<string>();
        var pending = _spokenUpTo <= full.Length ? full[_spokenUpTo..] : "";

        void Emit(int length)
        {
            var text = pending[..length].Trim();
            _spokenUpTo += length;
            pending = pending[length..];
            if (text.Length > 0) chunks.Add(text);
        }

        var chunking = strategy();
        if (chunking == TtsChunking.First && _spokenUpTo == 0)
        {
            var m = SentenceEnd().Match(pending);
            if (m.Success) Emit(m.Index + 1);
        }

        // Rest in one request once the answer is complete; a text longer than Voice
        // Studio accepts is cut at the last sentence end that fits.
        if (chunking is TtsChunking.Block or TtsChunking.First)
        {
            if (!final) return chunks;
            while (pending.Length > OneShotMaxChars)
            {
                var head = pending[..OneShotMaxChars];
                var cut = SentenceEnd().Matches(head).Select(m => m.Index + 1).DefaultIfEmpty(0).Max();
                Emit(cut > 0 ? cut : OneShotMaxChars);
            }
            Emit(pending.Length);
            return chunks;
        }

        if (_spokenUpTo == 0)
        {
            var emitted = false;
            foreach (Match m in ClauseEnd().Matches(pending))
            {
                if (WordCount(pending[..(m.Index + 1)]) >= FirstChunkMinWords)
                {
                    Emit(m.Index + 1);
                    emitted = true;
                    break;
                }
            }
            // No punctuation yet in a long opening: cut after a few words anyway.
            if (!emitted && !final)
            {
                var words = Word().Matches(pending);
                if (words.Count > FirstChunkMaxWords)
                {
                    var last = words[FirstChunkMaxWords - 1];
                    Emit(last.Index + last.Length);
                }
            }
        }
        Match s;
        while ((s = SentenceEnd().Match(pending)).Success) Emit(s.Index + 1);
        if (final) Emit(pending.Length);
        return chunks;
    }

    private static int WordCount(string s) => Word().Count(s);
}
