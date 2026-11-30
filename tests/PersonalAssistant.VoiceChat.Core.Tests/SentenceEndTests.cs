using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>The window's voice enrolment stops each sentence by itself: enough speech, then a short silence.</summary>
public class SentenceEndTests
{
    private const int Rate = 48000;
    private const double VoiceDb = -50;

    /// <summary>Frames of 10 ms: a tone for speech, near silence otherwise.</summary>
    private static List<float[]> Audio(params (bool Speech, int Ms)[] parts)
    {
        var frames = new List<float[]>();
        var t = 0;
        foreach (var (speech, ms) in parts)
        {
            for (var f = 0; f < ms / 10; f++)
            {
                var frame = new float[Rate / 100];
                for (var i = 0; i < frame.Length; i++, t++)
                    frame[i] = speech ? 0.3f * MathF.Sin(2 * MathF.PI * 220 * t / Rate) : 0.00005f;
                frames.Add(frame);
            }
        }
        return frames;
    }

    [Fact]
    public void A_sentence_long_enough_followed_by_a_silence_is_finished()
    {
        Assert.True(SentenceEnd.Finished(Audio((false, 400), (true, 3000), (false, 1300)), Rate, VoiceDb));
    }

    [Fact]
    public void Still_speaking_or_a_short_pause_is_not_the_end()
    {
        Assert.False(SentenceEnd.Finished(Audio((true, 3000)), Rate, VoiceDb)); // still talking
        Assert.False(SentenceEnd.Finished(Audio((true, 3000), (false, 600)), Rate, VoiceDb)); // a breath between words
        Assert.False(SentenceEnd.Finished(Audio((true, 1500), (false, 300), (true, 300), (false, 900)), Rate, VoiceDb));
    }

    [Fact]
    public void Too_little_speech_never_ends_the_sentence_however_long_the_silence()
    {
        Assert.False(SentenceEnd.Finished(Audio((true, 1200), (false, 5000)), Rate, VoiceDb));
        Assert.False(SentenceEnd.Finished(Audio((false, 8000)), Rate, VoiceDb)); // nobody spoke yet
        Assert.False(SentenceEnd.Finished([], Rate, VoiceDb));
    }

    [Fact]
    public void Speech_split_by_pauses_adds_up()
    {
        var (speech, trailing) = SentenceEnd.Measure(Audio((true, 1200), (false, 500), (true, 1200), (false, 1300)), Rate, VoiceDb);
        Assert.InRange(speech, 2300, 2500);
        Assert.InRange(trailing, 1200, 1400);
        Assert.True(SentenceEnd.Finished(Audio((true, 1200), (false, 500), (true, 1200), (false, 1300)), Rate, VoiceDb));
    }
}
