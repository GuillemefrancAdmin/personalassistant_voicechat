namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Tells when a sentence read aloud is finished, from the recording so far: enough speech, then a short silence. The
/// window's voice enrolment uses it to stop each sentence by itself instead of waiting for « Arrêter ».</summary>
public static class SentenceEnd
{
    /// <summary>The level is measured over blocks this long.</summary>
    public const int BlockMs = 20;
    /// <summary>Speech needed before a silence can end the sentence (a little over the 2 s an enrolment recording needs).</summary>
    public const int MinSpeechMs = 2300;
    /// <summary>The silence after the speech that ends it.</summary>
    public const int SilenceMs = 1200;

    /// <summary>Whether the recording holds at least <see cref="MinSpeechMs"/> of speech (blocks at or above
    /// <paramref name="voiceDb"/>) and ends with <see cref="SilenceMs"/> of silence.</summary>
    public static bool Finished(IReadOnlyList<float[]> frames, int sampleRate, double voiceDb)
    {
        var (speechMs, trailingMs) = Measure(frames, sampleRate, voiceDb);
        return speechMs >= MinSpeechMs && trailingMs >= SilenceMs;
    }

    /// <summary>The speech in the recording and the silence at its end, in ms.</summary>
    public static (double SpeechMs, double TrailingSilenceMs) Measure(IReadOnlyList<float[]> frames, int sampleRate, double voiceDb)
    {
        if (sampleRate <= 0) return (0, 0);
        var block = Math.Max(1, sampleRate * BlockMs / 1000);
        var buffer = new float[block];
        var filled = 0;
        double speech = 0, trailing = 0;
        foreach (var frame in frames)
        {
            foreach (var sample in frame)
            {
                buffer[filled++] = sample;
                if (filled < block) continue;
                filled = 0;
                if (VoiceActivityDetector.LevelDb(buffer) >= voiceDb)
                {
                    speech += BlockMs;
                    trailing = 0;
                }
                else trailing += BlockMs;
            }
        }
        return (speech, trailing);
    }
}
