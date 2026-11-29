using System.Buffers.Binary;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ResamplerAndWavTests
{
    private static float[] Sine(double freq, int rate, double seconds, float amp = 0.5f) =>
        Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * freq * i / rate))).ToArray();

    private static double RmsDb(ReadOnlySpan<float> s) => VoiceActivityDetector.LevelDb(s);

    [Fact]
    public void One_second_48k_stereo_gives_16000_samples_in_valid_wav()
    {
        var mono = Sine(440, 48000, 1);
        var stereo = new float[mono.Length * 2];
        for (var i = 0; i < mono.Length; i++) stereo[2 * i] = stereo[2 * i + 1] = mono[i];

        var down = Resampler.Downmix(stereo, 2);
        Assert.Equal(48000, down.Length);
        var at16k = Resampler.To16kMono([down[..20000], down[20000..]], 48000);
        Assert.Equal(16000, at16k.Length);

        var wav = WavEncoder.Encode16BitMono(at16k, 16000);
        Assert.Equal(44 + 32000, wav.Length);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal("WAVEfmt "u8.ToArray(), wav[8..16]);
        Assert.Equal("data"u8.ToArray(), wav[36..40]);
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20))); // PCM
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22))); // mono
        Assert.Equal(16000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)));
        Assert.Equal(32000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));
        Assert.Equal(1000, WavEncoder.DurationMs(wav));
    }

    [Fact]
    public void Tone_below_nyquist_is_preserved()
    {
        var output = Resampler.Resample(Sine(1000, 48000, 1), 48000, 16000);
        Assert.InRange(RmsDb(output.AsSpan(2000, 12000)), RmsDb(Sine(1000, 16000, 1)) - 1, RmsDb(Sine(1000, 16000, 1)) + 1);
    }

    [Fact]
    public void Tone_above_new_nyquist_is_attenuated_by_40_dB()
    {
        var input = Sine(10000, 48000, 1);
        var output = Resampler.Resample(input, 48000, 16000);
        Assert.True(RmsDb(input) - RmsDb(output.AsSpan(2000, 12000)) > 40);
    }

    [Fact]
    public void Wav_samples_are_clamped()
    {
        var wav = WavEncoder.Encode16BitMono([2f, -2f, 0f], 16000);
        Assert.Equal(short.MaxValue, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44)));
        Assert.Equal(short.MinValue, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(46)));
    }
}

public class AudioDspTests
{
    private const int Rate = 24000;

    [Fact]
    public void Trim_keeps_30ms_before_and_150ms_after()
    {
        var data = new float[Rate + Rate / 2 + Rate];
        for (var i = Rate; i < Rate + Rate / 2; i++) data[i] = 0.5f;
        var trimmed = AudioDsp.TrimSilence(data, Rate);
        Assert.Equal(720 + 12000 + 3600, trimmed.Length);
        Assert.Equal(0.5f, trimmed[720]);
        Assert.Equal(0f, trimmed[719]);
    }

    [Fact]
    public void Trim_returns_input_when_nothing_to_trim()
    {
        var loud = Enumerable.Repeat(0.5f, 1000).ToArray();
        Assert.Same(loud, AudioDsp.TrimSilence(loud, Rate));
    }

    [Fact]
    public void Gain_clamped_to_plus_6_dB()
    {
        var g = AudioDsp.LoudnessGain(Enumerable.Repeat(0.05f, 1000).ToArray());
        Assert.Equal(Math.Pow(10, 6 / 20.0), g, 3);
    }

    [Fact]
    public void Gain_clamped_to_minus_6_dB()
    {
        var g = AudioDsp.LoudnessGain(Enumerable.Repeat(0.9f, 1000).ToArray());
        Assert.Equal(Math.Pow(10, -6 / 20.0), g, 3);
    }

    [Fact]
    public void Gain_never_pushes_peak_above_099()
    {
        var data = Enumerable.Repeat(0.03f, 1000).ToArray();
        data[500] = 0.9f;
        var g = AudioDsp.LoudnessGain(data);
        Assert.True(g * 0.9f <= 0.99f + 1e-6);
        Assert.Equal(0.99 / 0.9, g, 3);
    }

    [Fact]
    public void Gain_is_one_for_noise_only()
    {
        Assert.Equal(1f, AudioDsp.LoudnessGain(Enumerable.Repeat(0.01f, 1000).ToArray()));
        Assert.Equal(1f, AudioDsp.LoudnessGain(new float[10]));
    }

    [Fact]
    public void Envelope_fades_both_edges_to_zero()
    {
        var data = Enumerable.Repeat(1f, Rate).ToArray(); // 1 s
        AudioDsp.ApplyEnvelope(data, Rate, 0.8f);
        Assert.Equal(0f, data[0]);
        Assert.Equal(0f, data[^1]);
        Assert.Equal(0.4f, data[120], 3); // half way through the 10 ms fade-in
        Assert.Equal(0.8f, data[Rate / 2], 5);
        Assert.Equal(0.4f, data[Rate - 1 - 600], 2); // half way through the 50 ms fade-out
    }

    [Fact]
    public void Prepare_does_not_modify_input()
    {
        var data = Enumerable.Repeat(0.5f, 2400).ToArray();
        var output = AudioDsp.PrepareChunk(data, Rate);
        Assert.Equal(0.5f, data[0]);
        Assert.Equal(0f, output[0]);
    }
}

public class VoiceActivityDetectorTests
{
    private const int Rate = 48000;
    private const int Frame = 1024; // 21.33 ms
    private static double FrameMs => Frame * 1000.0 / Rate;

    private static float[] Noise(float amp, int seed)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, Frame).Select(_ => (float)((r.NextDouble() * 2 - 1) * amp)).ToArray();
    }

    private static float[] Loud(float amp = 0.1f) =>
        Enumerable.Range(0, Frame).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 300 * i / Rate))).ToArray();

    private static float[] Quiet(int seed) => Noise(0.001f, seed); // about -65 dBFS

    /// <summary>Feeds frames for <paramref name="ms"/> and returns the non-None results.</summary>
    private static List<VadResult> Feed(VoiceActivityDetector vad, Func<int, float[]> frame, double ms, bool speaking = false)
    {
        var results = new List<VadResult>();
        for (var i = 0; i * FrameMs < ms; i++)
        {
            var r = vad.Process(frame(i), Rate, speaking);
            if (r.Event != VadEvent.None) results.Add(r);
        }
        return results;
    }

    private static VoiceActivityDetector Settled()
    {
        var vad = new VoiceActivityDetector();
        Assert.Empty(Feed(vad, Quiet, 1000));
        return vad;
    }

    private static VoiceActivityDetector Rapide()
    {
        var vad = Settled();
        vad.ShortPauseMs = 500;
        vad.LongPauseMs = 700;
        return vad;
    }

    /// <summary>1 s of steady voice, then (when <paramref name="falling"/>) a short fade like the end of a
    /// sentence, then silence: the first result.</summary>
    private static VadResult SpeakThenStop(VoiceActivityDetector vad, bool falling)
    {
        Feed(vad, _ => Loud(), 1000);
        if (falling) Feed(vad, i => Loud(new[] { 0.05f, 0.025f, 0.015f, 0.012f }[Math.Min(i, 3)]), 4 * FrameMs);
        return Assert.Single(Feed(vad, Quiet, 1500));
    }

    [Fact]
    public void Falling_ending_submits_after_the_short_pause()
    {
        var r = SpeakThenStop(Rapide(), falling: true);
        Assert.Equal(VadEvent.SpeechEnded, r.Event);
        Assert.InRange(r.SilenceMs, 500, 540);
    }

    [Fact]
    public void Ending_that_holds_its_level_keeps_the_long_pause()
    {
        var r = SpeakThenStop(Rapide(), falling: false);
        Assert.Equal(VadEvent.SpeechEnded, r.Event);
        Assert.InRange(r.SilenceMs, 700, 740);
    }

    [Fact]
    public void Default_detector_keeps_900ms_for_every_ending()
    {
        foreach (var falling in new[] { true, false })
        {
            var vad = Settled();
            var r = SpeakThenStop(vad, falling);
            Assert.InRange(r.SilenceMs, 900, 940);
        }
    }

    [Fact]
    public void Speech_starts_after_200ms_of_loud_signal()
    {
        var vad = Settled();
        Assert.Empty(Feed(vad, _ => Loud(), 190));
        var r = vad.Process(Loud(), Rate, false);
        Assert.Equal(VadEvent.SpeechStarted, r.Event);
        Assert.True(vad.InSpeech);
    }

    [Fact]
    public void Speech_with_short_dips_starts_while_the_assistant_speaks()
    {
        // Barge-in: syllables well above the raised threshold, with a one-frame dip between them.
        // Before, each dip reset the 200 ms count and speech never started.
        var vad = Settled();
        var results = Feed(vad, i => i % 4 == 3 ? Quiet(i) : Loud(), 400, speaking: true);
        Assert.Equal(VadEvent.SpeechStarted, Assert.Single(results).Event);
    }

    [Fact]
    public void Quiet_stretch_of_100ms_restarts_the_start_count()
    {
        // 150 ms loud, 107 ms quiet, repeated: never 200 ms of speech without a real pause.
        var vad = Settled();
        Assert.Empty(Feed(vad, i => i % 12 < 7 ? Loud() : Quiet(i), 1500));
    }

    [Fact]
    public void Speech_ends_after_900ms_of_silence_and_includes_preroll()
    {
        var vad = Settled();
        Feed(vad, _ => Loud(), 2000);
        Assert.Empty(Feed(vad, Quiet, 880));
        var end = Feed(vad, Quiet, 30);
        var r = Assert.Single(end);
        Assert.Equal(VadEvent.SpeechEnded, r.Event);
        Assert.InRange(r.SilenceMs, 900, 900 + FrameMs);
        // The recording starts with quiet preroll frames from before speech was detected.
        Assert.True(VoiceActivityDetector.LevelDb(r.Frames![0]) < -55);
        var totalMs = r.Frames.Sum(f => f.Length) * 1000.0 / Rate;
        Assert.InRange(totalMs, 2000 + 900 + 150, 2000 + 900 + 400);
        Assert.False(vad.InSpeech);
    }

    [Fact]
    public void Requested_end_sends_the_speech_at_the_next_frame()
    {
        // « Envoyer »: the user is done mid-speech; what was said goes out without waiting for the pause.
        var vad = Settled();
        vad.RequestEnd(); // outside speech: nothing to end, and nothing is carried over to the next speech
        Feed(vad, _ => Loud(), 1500);
        Assert.True(vad.InSpeech);
        vad.RequestEnd();
        var r = vad.Process(Loud(), Rate, false);
        Assert.Equal(VadEvent.SpeechEnded, r.Event);
        Assert.Equal(0, r.SilenceMs);
        Assert.InRange(r.Frames!.Sum(f => f.Length) * 1000.0 / Rate, 1500, 1500 + 400 + FrameMs);
        Assert.False(vad.InSpeech);

        // A burst too short to be a question is still dropped.
        Feed(vad, _ => Loud(), 300);
        vad.RequestEnd();
        Assert.Equal(VadEvent.SpeechDropped, vad.Process(Loud(), Rate, false).Event);
    }

    [Fact]
    public void Short_blips_do_not_keep_speech_open()
    {
        // Gated headset mic: digital silence with a 43 ms click every 300 ms after speaking.
        var vad = Settled();
        Feed(vad, _ => Loud(), 1500);
        var frame = 0;
        var results = Feed(vad, _ => frame++ % 14 < 2 ? Loud(0.02f) : new float[Frame], 1500);
        var r = Assert.Single(results);
        Assert.Equal(VadEvent.SpeechEnded, r.Event);
    }

    [Fact]
    public void Resumed_speech_resets_the_pause()
    {
        var vad = Settled();
        Feed(vad, _ => Loud(), 1000);
        Assert.Empty(Feed(vad, Quiet, 600));
        Assert.Empty(Feed(vad, _ => Loud(), 300)); // speaking again
        Assert.Empty(Feed(vad, Quiet, 600)); // 600 ms < 900 ms: still the same question
        Assert.Single(Feed(vad, Quiet, 400));
    }

    [Fact]
    public void Short_burst_is_dropped()
    {
        var vad = Settled();
        var results = Feed(vad, i => i * FrameMs < 300 ? Loud() : Quiet(i), 300 + 1000);
        Assert.Equal([VadEvent.SpeechStarted, VadEvent.SpeechDropped], results.Select(r => r.Event));
        // Its frames come with it: a one-word command (« stop ») can be that short.
        Assert.False(results[1].TooQuiet);
        Assert.NotNull(results[1].Frames);
        Assert.InRange(results[1].SilenceMs, 900, 900 + FrameMs);
    }

    [Fact]
    public void Faint_sound_on_a_gated_headset_is_dropped_as_too_quiet()
    {
        // Gated headset: digital silence, then 1.5 s of a sound at about -46 dB (a breath, a distant noise).
        // It starts detection (above -50 dB) but never reaches a voice's level: Gemma would make up a sentence.
        var vad = new VoiceActivityDetector();
        Feed(vad, _ => new float[Frame], 1000);
        var results = Feed(vad, i => i * FrameMs < 1500 ? Noise(NoiseAmp(-46), i) : new float[Frame], 1500 + 1200);
        Assert.Equal([VadEvent.SpeechStarted, VadEvent.SpeechDropped], results.Select(r => r.Event));
        Assert.True(results[1].TooQuiet);
        Assert.Equal(0, results[1].VoiceMs);
        Assert.NotNull(results[1].Frames); // kept for diagnosis (last-dropped.wav)
    }

    [Fact]
    public void A_click_in_a_faint_sound_is_not_enough_voice()
    {
        // 1.5 s at -46 dB with a 192 ms click at -30 dB: the loudest invented phrase measured (192 ms at -42 dB or more).
        var vad = new VoiceActivityDetector();
        Feed(vad, _ => new float[Frame], 1000);
        var results = Feed(vad, i => i * FrameMs >= 1500 ? new float[Frame] : i is >= 20 and < 29 ? Noise(NoiseAmp(-30), i) : Noise(NoiseAmp(-46), i),
            1500 + 1200);
        var dropped = Assert.Single(results, r => r.Event == VadEvent.SpeechDropped);
        Assert.True(dropped.TooQuiet);
        Assert.InRange(dropped.VoiceMs, 185, 200);
    }

    [Fact]
    public void Short_word_at_a_voice_level_is_sent()
    {
        // « Oui » on the same headset: about 400 ms at a voice's level, in a 1.5 s recording.
        var vad = new VoiceActivityDetector();
        Feed(vad, _ => new float[Frame], 1000);
        var results = Feed(vad, i => i * FrameMs < 400 ? Noise(NoiseAmp(-28), i) : i * FrameMs < 600 ? Noise(NoiseAmp(-45), i) : new float[Frame], 2000);
        var ended = Assert.Single(results, r => r.Event == VadEvent.SpeechEnded);
        Assert.InRange(ended.VoiceMs, 380, 430);
    }

    [Fact]
    public void Minimum_voice_level_can_be_lowered_for_a_faint_microphone()
    {
        // A microphone without gain control where a voice stays near -46 dB: VAD_MIN_VOICE_DB=-49.
        var vad = new VoiceActivityDetector(minVoiceDb: -49);
        Feed(vad, _ => new float[Frame], 1000);
        var results = Feed(vad, i => i * FrameMs < 1500 ? Noise(NoiseAmp(-46), i) : new float[Frame], 1500 + 1200);
        Assert.Equal([VadEvent.SpeechStarted, VadEvent.SpeechEnded], results.Select(r => r.Event));
    }

    [Fact]
    public void Faint_sound_never_confirms_a_barge_in()
    {
        // While the assistant speaks, a long faint sound must not cut the answer.
        var vad = new VoiceActivityDetector();
        Feed(vad, _ => new float[Frame], 1000);
        var confirmed = false;
        Feed(vad, i => { confirmed |= vad.SpeechConfirmed; return Noise(NoiseAmp(-46), i); }, 1500, speaking: true);
        Assert.True(vad.InSpeech);
        Assert.False(confirmed);
    }

    [Fact]
    public void Speech_is_capped_at_30_seconds()
    {
        var vad = Settled();
        var results = new List<VadResult>();
        for (var i = 0; i * FrameMs < 31000 && results.LastOrDefault().Event != VadEvent.SpeechEnded; i++)
        {
            var r = vad.Process(Loud(), Rate, false);
            if (r.Event != VadEvent.None) results.Add(r);
        }
        Assert.Equal([VadEvent.SpeechStarted, VadEvent.SpeechEnded], results.Select(r => r.Event));
        // The recording (preroll included) is cut at 30 s of continuous speech.
        var ms = results[1].Frames!.Sum(f => f.Length) * 1000.0 / Rate;
        Assert.InRange(ms, 30000, 30000 + FrameMs);
    }

    [Fact]
    public void Assistant_voice_needs_10_dB_more()
    {
        // About 15 dB above a -60 dB floor: speech when the assistant is quiet, ignored while it talks.
        float[] Floor(int i) => Noise(0.0017f, i);
        float[] Echo(int i) => Noise(0.0097f, i + 1000);

        var quiet = new VoiceActivityDetector();
        Feed(quiet, Floor, 2000);
        Assert.InRange(VoiceActivityDetector.LevelDb(Echo(1)) - quiet.FloorDb, 13, 17);
        Assert.Contains(Feed(quiet, Echo, 400), r => r.Event == VadEvent.SpeechStarted);

        var talking = new VoiceActivityDetector();
        Feed(talking, Floor, 2000);
        Assert.Empty(Feed(talking, Echo, 1000, speaking: true));
    }

    [Fact]
    public void Soft_voice_interrupts_in_a_quiet_room()
    {
        // Headphones in a silent room (floor near -90 dB): a voice at about -45 dB must start speech
        // while the assistant talks. The extra 10 dB applies above the floor, not to the -50 dB minimum.
        float[] Silent(int i) => Noise(0.00005f, i);
        float[] Voice(int i) => Noise(0.0097f, i + 1000);
        var vad = new VoiceActivityDetector();
        Feed(vad, Silent, 2000);
        Assert.InRange(VoiceActivityDetector.LevelDb(Voice(1)), -47, -43);
        Assert.Contains(Feed(vad, Voice, 400, speaking: true), r => r.Event == VadEvent.SpeechStarted);
    }

    [Fact]
    public void A_knock_is_never_confirmed_but_speech_is_within_150ms()
    {
        // Knock: just long enough to start, then quiet: dropped, and never confirmed on the way.
        var knock = Settled();
        var confirmed = false;
        var results = Feed(knock, i =>
        {
            confirmed |= knock.SpeechConfirmed;
            return i * FrameMs < 210 ? Loud() : Quiet(i);
        }, 1500);
        Assert.Equal([VadEvent.SpeechStarted, VadEvent.SpeechDropped], results.Select(r => r.Event));
        Assert.False(confirmed);

        // Speech: confirmed shortly after it starts.
        var speech = Settled();
        Feed(speech, _ => Loud(), 210);
        Assert.True(speech.InSpeech);
        Assert.False(speech.SpeechConfirmed);
        Feed(speech, _ => Loud(), 150);
        Assert.True(speech.SpeechConfirmed);
    }

    [Fact]
    public void Floor_follows_noise_down_quickly_and_up_slowly()
    {
        var vad = new VoiceActivityDetector();
        Feed(vad, Quiet, 200);
        var low = vad.FloorDb;
        Assert.True(low < -60);
        Feed(vad, i => Noise(0.003f, i), 200); // a bit louder, still below the threshold
        Assert.True(vad.FloorDb > low && vad.FloorDb < low + 5);
    }

    // Uniform noise of amplitude a has an RMS of a/sqrt(3).
    private static float NoiseAmp(double dbfs) => (float)(Math.Pow(10, dbfs / 20) * Math.Sqrt(3));

    [Fact]
    public void Steady_loud_room_never_starts_speech()
    {
        // -42 dBFS of fan noise: above the old -60 dB starting floor + 12 dB.
        var vad = new VoiceActivityDetector();
        Assert.Empty(Feed(vad, i => Noise(NoiseAmp(-42), i), 10000));
        Assert.InRange(vad.FloorDb, -44, -40);
        Assert.False(vad.InSpeech);
    }

    [Fact]
    public void Pause_counts_when_far_below_the_speech_despite_a_misjudged_floor()
    {
        var vad = Settled(); // floor about -65 dBFS
        var speech = (float)(Math.Pow(10, -25 / 20.0) * Math.Sqrt(2)); // -25 dBFS sine
        Assert.Contains(Feed(vad, _ => Loud(speech), 2000), r => r.Event == VadEvent.SpeechStarted);
        // -47 dBFS is well above floor + 6 dB, but more than 20 dB below the speech.
        Assert.True(-47 > vad.FloorDb + VoiceActivityDetector.EndAboveFloorDb);
        float[] Pause(int i) => Noise(NoiseAmp(-47), i + 500);
        Assert.Empty(Feed(vad, Pause, 880));
        var r = Assert.Single(Feed(vad, Pause, 30));
        Assert.Equal(VadEvent.SpeechEnded, r.Event);
        Assert.InRange(r.SilenceMs, 900, 900 + FrameMs);
    }

    [Fact]
    public void Warmup_blocks_an_immediate_start()
    {
        var vad = new VoiceActivityDetector();
        Assert.Empty(Feed(vad, Quiet, 100)); // the floor learns the room
        // Loud from 100 ms: no start during the 500 ms warm-up, then 200 ms of loud signal.
        var startedAt = -1.0;
        for (var i = 0; i * FrameMs < 1000 && startedAt < 0; i++)
            if (vad.Process(Loud(), Rate, false).Event == VadEvent.SpeechStarted)
                startedAt = 100 + (i + 1) * FrameMs;
        Assert.InRange(startedAt, VoiceActivityDetector.WarmupMs + VoiceActivityDetector.StartMs, 800);
    }

    [Fact]
    public void Meter_values_are_exposed()
    {
        var vad = Settled();
        Assert.InRange(vad.CurrentLevelDb, -67, -63);
        Assert.Equal(Math.Max(VoiceActivityDetector.MinStartDb, vad.FloorDb + VoiceActivityDetector.StartAboveFloorDb), vad.ThresholdDb, 6);
        Feed(vad, _ => Loud(), 1000);
        Assert.True(vad.InSpeech);
        Assert.InRange(vad.CurrentLevelDb, -25, -21);
        // During speech the threshold is the pause threshold: 20 dB below the speech's peak here.
        Assert.InRange(vad.ThresholdDb, -45, -41);
    }
}
