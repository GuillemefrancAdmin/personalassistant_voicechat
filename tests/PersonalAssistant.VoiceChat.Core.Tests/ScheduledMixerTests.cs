using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ScheduledMixerTests
{
    private const int Rate = 1000; // 1 sample = 1 ms keeps the arithmetic readable

    private static float[] Chunk(int ms, float value = 0.5f) => Enumerable.Repeat(value, ms).ToArray();

    private static float[] Render(ScheduledMixer m, int ms)
    {
        var buffer = new float[ms];
        m.Read(buffer);
        return buffer;
    }

    [Fact]
    public void First_chunk_starts_after_50ms_headroom()
    {
        var m = new ScheduledMixer(Rate);
        var r = m.Schedule(Chunk(100), 0.4, "a");
        Assert.Equal(0.05, r.StartInS, 6);
        Assert.Equal(0, r.StallS);
        var output = Render(m, 200);
        Assert.Equal(0f, output[49]);
        Assert.Equal(0.5f, output[50]);
        Assert.Equal(0.5f, output[149]);
        Assert.Equal(0f, output[150]);
    }

    [Fact]
    public void Next_chunk_follows_after_the_pause()
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Chunk(100), 0.4, "a"); // 50..150, then a 400 ms pause
        var r = m.Schedule(Chunk(100, 0.25f), 0.2, "a");
        Assert.Equal(0.55, r.StartInS, 6); // 150 + 400
        var r3 = m.Schedule(Chunk(10), 0.4, "a");
        Assert.Equal(0.55 + 0.1 + 0.2, r3.StartInS, 6); // after the 0.2 s clause pause
        var output = Render(m, 1000);
        Assert.Equal(0f, output[549]);
        Assert.Equal(0.25f, output[550]);
    }

    [Fact]
    public void Late_chunk_starts_now_and_reports_stall()
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Chunk(100), 0.4, "a"); // ends at 150, next allowed at 550
        Render(m, 800); // the player runs dry at 550
        var r = m.Schedule(Chunk(100), 0.4, "a");
        Assert.Equal(0.05, r.StartInS, 6);
        Assert.Equal(0.3, r.StallS, 6); // earliest 850 - previous end 550
    }

    [Fact]
    public void Stall_only_counts_within_one_message()
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Chunk(100), 0.4, "a");
        Render(m, 800);
        Assert.Equal(0, m.Schedule(Chunk(100), 0.4, "b").StallS);
    }

    [Fact]
    public void Stop_silences_and_resets_the_timeline()
    {
        var m = new ScheduledMixer(Rate);
        var idle = 0;
        m.Idle += () => idle++;
        m.Schedule(Chunk(500), 0.4, "a");
        Render(m, 100);
        Assert.True(m.IsPlaying);
        m.Stop();
        Assert.False(m.IsPlaying);
        Assert.Equal(1, idle);
        Assert.All(Render(m, 600), v => Assert.Equal(0f, v));
        Assert.Equal(0.05, m.Schedule(Chunk(10), 0.4, "b").StartInS, 6);
    }

    [Fact]
    public void Idle_raised_when_last_chunk_finishes()
    {
        var m = new ScheduledMixer(Rate);
        var idle = 0;
        m.Idle += () => idle++;
        m.Schedule(Chunk(100), 0.4, "a");
        Render(m, 100);
        Assert.Equal(0, idle);
        Render(m, 100);
        Assert.Equal(1, idle);
        Assert.False(m.IsPlaying);
    }

    [Fact]
    public void Output_latency_is_added_to_reported_start()
    {
        var m = new ScheduledMixer(Rate) { OutputLatencyS = 0.05 };
        Assert.Equal(0.1, m.Schedule(Chunk(10), 0.4, null).StartInS, 6);
    }

    [Fact]
    public void Paused_renders_silence_and_holds_the_clock()
    {
        var m = new ScheduledMixer(Rate);
        var ramp = Enumerable.Range(0, 100).Select(i => i / 100f).ToArray();
        m.Schedule(ramp, 0, "a"); // 50..150
        Render(m, 80); // up to sample 80: 30 samples of the chunk heard
        m.Paused = true;
        Assert.All(Render(m, 500), v => Assert.Equal(0f, v));
        Assert.Equal(80, m.Clock);
        Assert.True(m.IsPlaying); // the answer is still there
        m.Paused = false;
        var resumed = Render(m, 10);
        Assert.Equal(ramp[30], resumed[0]); // continues at the exact sample
        Assert.Equal(ramp[39], resumed[9]);
    }

    [Fact]
    public void Chunks_scheduled_while_paused_keep_their_order()
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Chunk(20, 0.5f), 0, "a"); // 50..70
        m.Paused = true;
        m.Schedule(Chunk(20, 0.25f), 0, "a"); // right after: 70..90
        Render(m, 200);
        m.Paused = false;
        var output = Render(m, 100);
        Assert.Equal(0.5f, output[50]);
        Assert.Equal(0.25f, output[70]);
        Assert.Equal(0f, output[90]);
    }

    [Fact]
    public void Paused_raises_no_idle_and_stop_unpauses()
    {
        var m = new ScheduledMixer(Rate);
        var idle = 0;
        m.Idle += () => idle++;
        m.Schedule(Chunk(10), 0, "a");
        m.Paused = true;
        Render(m, 200);
        Assert.Equal(0, idle);
        m.Stop();
        Assert.Equal(1, idle);
        Assert.False(m.Paused);
        m.Schedule(Chunk(10), 0, "b");
        Assert.Equal(0.5f, Render(m, 100)[50]); // the next answer plays
    }

    [Fact]
    public void Paused_hides_blocks_from_the_face()
    {
        var m = new ScheduledMixer(Rate);
        var tap = new CountingTap();
        m.Tap = tap;
        m.Schedule(Chunk(100), 0, "a");
        m.Paused = true;
        Render(m, 50);
        Assert.Equal(0, tap.Blocks);
        m.Paused = false;
        Render(m, 50);
        Assert.Equal(1, tap.Blocks);
    }

    private sealed class CountingTap : IMixerTap
    {
        public int Blocks { get; private set; }
        public void OnBlock(long startClock, ReadOnlySpan<float> samples, int sampleRate, string? messageId, bool hasEntry) => Blocks++;
    }
}
