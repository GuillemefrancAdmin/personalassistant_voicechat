using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class DuckingTests
{
    private const int Rate = 16000;

    private static ScheduledMixer Playing(double seconds = 3)
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Enumerable.Repeat(0.5f, (int)(seconds * Rate)).ToArray(), 0, "a");
        return m;
    }

    private static float[] Render(ScheduledMixer m, double ms)
    {
        var buf = new float[(int)(ms * Rate / 1000)];
        m.Read(buf);
        return buf;
    }

    [Fact]
    public void Ducked_voice_fades_to_silence_in_80ms_and_returns_in_250ms()
    {
        var m = Playing();
        Render(m, 100); // past the start delay: full level
        Assert.Equal(0.5f, Render(m, 10)[^1], 3);

        m.Ducked = true;
        var down = Render(m, 100);
        Assert.True(down[0] > 0.45f); // a ramp, not a cut
        Assert.Equal(0f, down[^1]); // silent once the 80 ms are over
        Assert.Equal(0f, m.DuckGain);
        Assert.All(Render(m, 50), v => Assert.Equal(0f, v));

        m.Ducked = false;
        var up = Render(m, 300);
        Assert.Equal(0.5f, up[^1], 3); // full level again after 250 ms
        Assert.Equal(1, m.DuckGain);
        Assert.True(up[(int)(0.05 * Rate)] < 0.25f); // still rising at 50 ms
    }

    [Fact]
    public void The_answer_keeps_its_place_while_ducked()
    {
        var m = Playing();
        Render(m, 100);
        var before = m.Clock;
        m.Ducked = true;
        Render(m, 500);
        Assert.Equal(before + 500 * Rate / 1000, m.Clock); // the clock never stopped
    }

    [Fact]
    public void Paused_wins_over_ducking_and_stands_still()
    {
        var m = Playing();
        Render(m, 100);
        m.Ducked = true;
        m.Paused = true;
        var clock = m.Clock;
        Assert.All(Render(m, 200), v => Assert.Equal(0f, v));
        Assert.Equal(clock, m.Clock);

        m.Paused = false; // resumes still ducked: silent until un-ducked
        m.Ducked = false;
        Assert.Equal(0.5f, Render(m, 400)[^1], 3);
    }

    [Fact]
    public void Stop_clears_the_duck()
    {
        var m = Playing();
        Render(m, 100);
        m.Ducked = true;
        Render(m, 100);
        m.Stop();
        Assert.False(m.Ducked);
        Assert.Equal(1, m.DuckGain);
    }
}
