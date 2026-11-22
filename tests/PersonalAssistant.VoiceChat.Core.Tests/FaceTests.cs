using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.Core.Tests;

internal static class Signals
{
    public static float[] Tone(double hz, int rate, int ms, double amp = 0.5)
    {
        var n = rate * ms / 1000;
        var x = new float[n];
        for (var i = 0; i < n; i++) x[i] = (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate));
        return x;
    }

    /// <summary>White noise shifted to the top of the spectrum (every other sample inverted): a hiss.</summary>
    public static float[] Hiss(int rate, int ms, double amp = 0.3)
    {
        var rng = new Random(7);
        var n = rate * ms / 1000;
        var x = new float[n];
        for (var i = 0; i < n; i++) x[i] = (float)(amp * (rng.NextDouble() * 2 - 1) * (i % 2 == 0 ? 1 : -1));
        return x;
    }

    public static float[] Silence(int rate, int ms) => new float[rate * ms / 1000];

    public static float[] Concat(params float[][] parts) => parts.SelectMany(p => p).ToArray();

    public static List<VisemeFrame> Analyze(float[] signal, int rate, VisemeAnalyzer? analyzer = null)
    {
        analyzer ??= new VisemeAnalyzer(rate);
        var frames = new List<VisemeFrame>();
        var buffer = new VisemeFrame[signal.Length / analyzer.FrameSamples + 2];
        var n = analyzer.Process(signal, buffer, out var consumed);
        Assert.Equal(signal.Length, consumed);
        frames.AddRange(buffer.Take(n));
        return frames;
    }
}

public class VisemeAnalyzerTests
{
    private const int Rate = 48000;

    private static Viseme Last(float[] signal, int rate = Rate) => Signals.Analyze(signal, rate)[^1].Shape;

    [Fact]
    public void One_frame_per_ten_ms_and_silence_is_closed()
    {
        var frames = Signals.Analyze(Signals.Silence(Rate, 100), Rate);
        Assert.Equal(10, frames.Count);
        Assert.All(frames, f => Assert.Equal((Viseme.Closed, 0f), (f.Shape, f.Openness)));
        Assert.Equal(480, frames[0].EndOffset);
    }

    [Fact]
    public void A_dip_30_db_under_the_speech_closes_the_mouth()
    {
        var speech = Signals.Tone(1500, Rate, 300, 0.5);
        var dip = Signals.Tone(1500, Rate, 100, 0.005); // -40 dB
        var frames = Signals.Analyze(Signals.Concat(speech, dip), Rate);
        Assert.Equal(Viseme.A, frames[29 - 10].Shape);
        Assert.Equal(Viseme.Closed, frames[^1].Shape);
    }

    [Fact]
    public void A_high_hiss_is_fv() => Assert.Equal(Viseme.FV, Last(Signals.Hiss(Rate, 200)));

    [Fact]
    public void A_dark_loud_tone_is_o_and_quiet_after_loud_is_u()
    {
        Assert.Equal(Viseme.O, Last(Signals.Tone(300, Rate, 200, 0.5)));
        Assert.Equal(Viseme.U, Last(Signals.Concat(Signals.Tone(300, Rate, 100, 0.5), Signals.Tone(300, Rate, 100, 0.1))));
    }

    [Fact]
    public void A_loud_mid_heavy_tone_is_a() => Assert.Equal(Viseme.A, Last(Signals.Tone(1500, Rate, 200, 0.5)));

    [Fact]
    public void A_bright_tone_is_e_and_quiet_after_loud_is_i()
    {
        Assert.Equal(Viseme.E, Last(Signals.Tone(3000, Rate, 200, 0.5)));
        Assert.Equal(Viseme.I, Last(Signals.Concat(Signals.Tone(3000, Rate, 100, 0.5), Signals.Tone(3000, Rate, 100, 0.1))));
    }

    [Fact]
    public void A_one_frame_change_does_not_flip_the_shape()
    {
        var tone = Signals.Tone(300, Rate, 100, 0.5);
        var frames = Signals.Analyze(Signals.Concat(tone, Signals.Silence(Rate, 10), tone), Rate);
        Assert.Equal(21, frames.Count);
        Assert.All(frames.Skip(VisemeAnalyzer.MinHoldFrames - 1), f => Assert.Equal(Viseme.O, f.Shape));
    }

    [Fact]
    public void A_shape_is_kept_at_least_40_ms()
    {
        // 20 ms segments of a dark and a mid-heavy tone: the candidate changes every 2 frames.
        var parts = Enumerable.Range(0, 20).Select(i => Signals.Tone(i % 2 == 0 ? 300 : 1500, Rate, 20, 0.5)).ToArray();
        var frames = Signals.Analyze(Signals.Concat(parts), Rate);
        var runs = new List<int>();
        var run = 1;
        for (var i = 1; i < frames.Count; i++)
        {
            if (frames[i].Shape == frames[i - 1].Shape) run++;
            else { runs.Add(run); run = 1; }
        }
        Assert.True(runs.Count >= 3);
        // The first run is the closed mouth before any sound; every shape after it is shown for 40 ms or more.
        Assert.All(runs.Skip(1), r => Assert.True(r >= VisemeAnalyzer.MinHoldFrames, $"run of {r} frames"));
    }

    [Theory]
    [InlineData(300)]
    [InlineData(1500)]
    [InlineData(3000)]
    public void Same_shape_at_44100_and_48000(double hz) =>
        Assert.Equal(Last(Signals.Tone(hz, 48000, 300)), Last(Signals.Tone(hz, 44100, 300), 44100));

    [Fact]
    public void Openness_follows_the_level_and_is_zero_when_closed()
    {
        var frames = Signals.Analyze(Signals.Concat(Signals.Tone(1500, Rate, 200, 0.5), Signals.Silence(Rate, 200)), Rate);
        Assert.InRange(frames[15].Openness, 0.5f, 1f);
        Assert.Equal(0f, frames[^1].Openness);
    }

    [Fact]
    public void Blocks_of_any_size_give_the_same_frames()
    {
        var signal = Signals.Concat(Signals.Tone(300, Rate, 150), Signals.Tone(1500, Rate, 150), Signals.Silence(Rate, 100));
        var whole = Signals.Analyze(signal, Rate);
        var a = new VisemeAnalyzer(Rate);
        var pieces = new List<VisemeFrame>();
        var buffer = new VisemeFrame[8];
        for (var pos = 0; pos < signal.Length; pos += 333)
        {
            var n = a.Process(signal.AsSpan(pos, Math.Min(333, signal.Length - pos)), buffer);
            pieces.AddRange(buffer.Take(n));
        }
        Assert.Equal(whole.Select(f => f.Shape), pieces.Select(f => f.Shape));
    }
}

public class MouthTrackTests
{
    private const int Rate = 48000;
    private const int Block = 480;

    private sealed class RecordingTap : IMixerTap
    {
        public readonly List<(long Start, string? Id, bool Has)> Blocks = [];
        public void OnBlock(long startClock, ReadOnlySpan<float> samples, int sampleRate, string? messageId, bool hasEntry) =>
            Blocks.Add((startClock, messageId, hasEntry));
    }

    private static void Render(ScheduledMixer m, int ms)
    {
        var buffer = new float[Block];
        for (var done = 0; done < Rate * ms / 1000; done += Block) m.Read(buffer);
    }

    private static MouthSnapshot HeardNow(MouthTrack track, ScheduledMixer m, double latencyS = 0) =>
        track.Read(m.Clock - (long)(latencyS * Rate), Rate);

    [Fact]
    public void Tap_sees_every_block_with_its_clock_and_entry()
    {
        var m = new ScheduledMixer(Rate);
        var tap = new RecordingTap();
        m.Tap = tap;
        m.Schedule(Signals.Tone(300, Rate, 100), 0, "a"); // starts at 50 ms
        Render(m, 200);
        Assert.Equal(20, tap.Blocks.Count);
        Assert.Equal(Enumerable.Range(0, 20).Select(i => (long)i * Block), tap.Blocks.Select(b => b.Start));
        Assert.False(tap.Blocks[0].Has);
        Assert.True(tap.Blocks[8].Has);
        Assert.Equal("a", tap.Blocks[8].Id);
        Assert.False(tap.Blocks[19].Has);
    }

    [Fact]
    public void Lips_follow_the_voice_and_close_after_it()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 400), 0, "answer"); // 50..450 ms
        Render(m, 200);
        var speaking = HeardNow(track, m);
        Assert.Equal(Viseme.O, speaking.Shape);
        Assert.True(speaking.Openness > 0.3f);
        Assert.True(speaking.AssistantRecent);
        Assert.False(speaking.UserAudio);

        Render(m, 400); // to 600 ms: the voice ended at 450
        var after = HeardNow(track, m);
        Assert.Equal(Viseme.Closed, after.Shape);
        Assert.True(after.AssistantRecent, "a pause between sentences still counts as speaking");
        Render(m, 600);
        Assert.False(HeardNow(track, m).AssistantRecent);
    }

    [Fact]
    public void Before_the_voice_starts_the_mouth_is_closed_and_not_speaking()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 400), 0, "answer");
        Render(m, 30);
        Assert.Equal(new MouthSnapshot(Viseme.Closed, 0, false, false), HeardNow(track, m));
    }

    [Fact]
    public void The_mouth_follows_what_is_heard_not_what_was_rendered()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 400), 0, "answer");
        Render(m, 140);
        // 140 ms rendered, 100 ms of output latency: only the first 40 ms (silence) is being heard.
        Assert.False(HeardNow(track, m, 0.1).AssistantRecent);
        Assert.True(HeardNow(track, m, 0).AssistantRecent);
    }

    [Fact]
    public void Stop_closes_the_mouth_within_a_tenth_of_a_second()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 2000), 0, "answer");
        Render(m, 300);
        Assert.Equal(Viseme.O, HeardNow(track, m).Shape);
        m.Stop();
        Render(m, 100);
        Assert.Equal(Viseme.Closed, HeardNow(track, m).Shape);
    }

    [Fact]
    public void No_new_frames_means_a_closed_mouth()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 2000), 0, "answer");
        Render(m, 300);
        Assert.Equal(Viseme.O, HeardNow(track, m).Shape);
        // The output stops being read (device closed): the last frames are old by the time we ask.
        Assert.Equal(MouthSnapshot.Silent, track.Read(m.Clock + Rate / 5, Rate));
    }

    [Fact]
    public void A_replayed_question_listens_with_still_lips_and_the_answer_speaks()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 300), 0.1, "replay:q:1");
        m.Schedule(Signals.Tone(300, Rate, 300), 0, "replay:a:1");
        Render(m, 250);
        var question = HeardNow(track, m);
        Assert.True(question.UserAudio);
        Assert.Equal(Viseme.Closed, question.Shape);
        Assert.Equal(0f, question.Openness);
        Assert.False(question.AssistantRecent);

        Render(m, 400); // question ends at 350 ms, 100 ms pause, answer 450..750
        var answer = HeardNow(track, m);
        Assert.False(answer.UserAudio);
        Assert.True(answer.AssistantRecent);
        Assert.Equal(Viseme.O, answer.Shape);
    }

    [Fact]
    public void The_ring_wraps_without_losing_the_latest_frames()
    {
        var m = new ScheduledMixer(Rate);
        var track = new MouthTrack();
        m.Tap = track;
        m.Schedule(Signals.Tone(300, Rate, 9000), 0, "long");
        Render(m, 8000); // 800 frames: more than the ring holds
        Assert.Equal(Viseme.O, HeardNow(track, m).Shape);
    }

    [Fact]
    public void Without_a_tap_the_mixer_renders_as_before()
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Signals.Tone(300, Rate, 100, 0.5), 0, "a");
        var buffer = new float[Rate / 10];
        m.Read(buffer);
        Assert.Equal(0f, buffer[0]);
        Assert.NotEqual(0f, buffer[Rate / 20 + 100]);
    }
}

public class FaceStateTests
{
    private static readonly MouthSnapshot Quiet = MouthSnapshot.Silent;
    private static readonly MouthSnapshot Voice = new(Viseme.A, 0.8f, true, false);
    private static readonly MouthSnapshot UserVoice = new(Viseme.Closed, 0, false, true);

    [Fact]
    public void Each_state()
    {
        Assert.Equal(FaceState.Idle, FaceStates.Choose(Quiet, false, false, false));
        Assert.Equal(FaceState.Listening, FaceStates.Choose(Quiet, true, false, false));
        Assert.Equal(FaceState.Listening, FaceStates.Choose(Quiet, false, true, false));
        Assert.Equal(FaceState.Listening, FaceStates.Choose(UserVoice, false, false, false));
        Assert.Equal(FaceState.Thinking, FaceStates.Choose(Quiet, false, false, true));
        Assert.Equal(FaceState.Speaking, FaceStates.Choose(Voice, false, false, false));
    }

    [Fact]
    public void Precedence_speaking_then_listening_then_thinking_then_idle()
    {
        Assert.Equal(FaceState.Speaking, FaceStates.Choose(Voice, true, true, true));
        Assert.Equal(FaceState.Speaking, FaceStates.Choose(Voice, false, false, true));
        Assert.Equal(FaceState.Listening, FaceStates.Choose(Quiet, true, false, true));
        Assert.Equal(FaceState.Listening, FaceStates.Choose(UserVoice, false, false, true));
        Assert.Equal(FaceState.Thinking, FaceStates.Choose(Quiet, false, false, true));
    }
}
