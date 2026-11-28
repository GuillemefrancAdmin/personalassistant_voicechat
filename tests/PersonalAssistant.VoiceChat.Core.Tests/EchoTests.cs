using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class OutputLevelsTests
{
    private const int Rate = 16000;

    private static float[] Render(ScheduledMixer m, double ms)
    {
        var buf = new float[(int)(ms * Rate / 1000)];
        m.Read(buf);
        return buf;
    }

    [Fact]
    public void Levels_follow_what_the_mixer_renders()
    {
        var m = new ScheduledMixer(Rate);
        Assert.Equal(OutputLevels.SilenceDb, m.Levels.RecentMaxDb(300));

        m.Schedule(Enumerable.Repeat(0.5f, Rate / 2).ToArray(), 0, "a"); // 0.5 s of a constant 0.5: -6 dBFS
        Render(m, 300);
        Assert.InRange(m.Levels.RecentMaxDb(100), -6.2, -5.8);

        Render(m, 600); // the tone ended at 550 ms (50 ms start delay + 0.5 s); silence follows
        Assert.Equal(OutputLevels.SilenceDb, m.Levels.RecentMaxDb(300), 0);
        Assert.InRange(m.Levels.RecentMaxDb(1000), -6.2, -5.8); // still in the last second
    }

    [Fact]
    public void A_paused_or_ducked_mixer_lowers_the_levels()
    {
        var m = new ScheduledMixer(Rate);
        m.Schedule(Enumerable.Repeat(0.5f, 3 * Rate).ToArray(), 0, "a");
        Render(m, 200);
        Assert.InRange(m.Levels.RecentMaxDb(100), -6.2, -5.8);

        m.Ducked = true; // the echo of a ducked voice is quieter, and the levels say so
        Render(m, 200);
        Assert.True(m.Levels.RecentMaxDb(50) < -60);

        m.Ducked = false;
        Render(m, 400);
        Assert.InRange(m.Levels.RecentMaxDb(50), -6.5, -5.5);
        m.Paused = true;
        Render(m, 300);
        Assert.Equal(OutputLevels.SilenceDb, m.Levels.RecentMaxDb(200), 0);
    }

    [Fact]
    public void History_keeps_one_second_and_clears()
    {
        var l = new OutputLevels(Rate);
        l.Add(Enumerable.Repeat(0.5f, Rate / 10).ToArray());
        l.Add(new float[Rate * 11 / 10]);
        Assert.Equal(OutputLevels.SilenceDb, l.RecentMaxDb(1000), 0);
        l.Add(Enumerable.Repeat(0.5f, Rate / 10).ToArray());
        Assert.InRange(l.RecentMaxDb(1000), -6.2, -5.8);
        l.Clear();
        Assert.Equal(OutputLevels.SilenceDb, l.RecentMaxDb(1000));
    }
}

public class EchoEstimatorTests
{
    private const double FrameMs = 20;

    /// <summary>Feeds frames of the assistant at <paramref name="outputDb"/> heard at output + gain (± 1 dB).</summary>
    private static void Play(EchoEstimator e, double ms, double outputDb, double gainDb, bool inSpeech = false)
    {
        var rnd = new Random(7);
        for (var t = 0.0; t < ms; t += FrameMs)
            e.Observe(outputDb + gainDb + (rnd.NextDouble() * 2 - 1), outputDb, FrameMs, inSpeech);
    }

    [Fact]
    public void Loud_speakers_give_a_gain_close_to_the_coupling()
    {
        var e = new EchoEstimator();
        Play(e, 1900, -20, -15);
        Assert.Null(e.GainDb); // under 2 s of playback: unknown
        Play(e, 200, -20, -15);
        Assert.InRange(e.GainDb!.Value, -16, -13);
        Assert.InRange(e.ExpectedEchoDb(-20)!.Value, -36, -33);
        Assert.InRange(e.ThresholdDb(-20, 10)!.Value, -26, -23);
        Assert.Null(e.ThresholdDb(-20, 0)); // margin 0 = off
        Assert.Null(e.ExpectedEchoDb(-80)); // nothing audible plays
    }

    [Fact]
    public void A_headset_hears_none_of_it()
    {
        var e = new EchoEstimator();
        Play(e, 3000, -20, -70);
        Assert.True(e.GainDb < -60);
        Assert.True(e.ThresholdDb(-20, 10) < -70); // far below any usual threshold: no effect
    }

    [Fact]
    public void User_speech_and_silence_are_not_learned()
    {
        var e = new EchoEstimator();
        Play(e, 3000, -20, -15);
        var before = e.GainDb;
        Play(e, 3000, -20, +5, inSpeech: true); // the user talks over the voice: loud frames, ignored
        Assert.Equal(before, e.GainDb);
        Play(e, 3000, -90, -15); // nothing plays: ignored
        Assert.Equal(before, e.GainDb); // and it stays between answers
    }

    [Fact]
    public void A_few_loud_frames_do_not_move_the_estimate_and_a_reset_forgets()
    {
        var e = new EchoEstimator();
        Play(e, 4000, -20, -15);
        for (var i = 0; i < 5; i++) e.Observe(-5, -20, FrameMs, false); // 5 outliers of 200
        Assert.InRange(e.GainDb!.Value, -16, -13);
        e.Reset();
        Assert.Null(e.GainDb);
    }
}

public class EchoThresholdTests
{
    private const int Rate = 48000;
    private const int Frame = 1024;
    private static double FrameMs => Frame * 1000.0 / Rate;

    private static float[] Noise(double dbfs, int seed)
    {
        var amp = Math.Pow(10, dbfs / 20) * Math.Sqrt(3);
        var r = new Random(seed);
        return Enumerable.Range(0, Frame).Select(_ => (float)((r.NextDouble() * 2 - 1) * amp)).ToArray();
    }

    private static List<VadEvent> Feed(VoiceActivityDetector vad, double dbfs, double ms, double? echoThreshold, bool speaking = true)
    {
        var events = new List<VadEvent>();
        for (var i = 0; i * FrameMs < ms; i++)
        {
            var r = vad.Process(Noise(dbfs, i), Rate, speaking, echoThreshold);
            if (r.Event != VadEvent.None) events.Add(r.Event);
        }
        return events;
    }

    [Fact]
    public void Loud_speakers_do_not_trigger_themselves_but_a_voice_above_the_echo_does()
    {
        // The room is at -60 dBFS; the assistant's voice comes back at -35 (25 dB above), over the fixed 22 dB margin.
        var estimator = new EchoEstimator();
        for (var t = 0.0; t < 3000; t += FrameMs) estimator.Observe(-35, -20, FrameMs, false);
        var threshold = estimator.ThresholdDb(-20, 10); // -25

        var withoutEstimate = new VoiceActivityDetector();
        Feed(withoutEstimate, -60, 2000, null, speaking: false);
        Assert.Contains(VadEvent.SpeechStarted, Feed(withoutEstimate, -35, 600, null)); // today: it interrupts itself

        var gated = new VoiceActivityDetector();
        Feed(gated, -60, 2000, null, speaking: false);
        Assert.Empty(Feed(gated, -35, 1000, threshold)); // the echo alone: nothing
        Assert.Contains(VadEvent.SpeechStarted, Feed(gated, -23, 600, threshold)); // 12 dB over the echo: speech
    }

    [Fact]
    public void The_echo_threshold_only_applies_while_the_assistant_speaks()
    {
        var vad = new VoiceActivityDetector();
        Feed(vad, -60, 2000, null, speaking: false);
        Assert.Contains(VadEvent.SpeechStarted, Feed(vad, -35, 600, -25, speaking: false));
    }
}

public class EchoTextTests
{
    private const string Spoken = "Le mont Logan est le plus haut sommet du Canada. Il se trouve au Yukon et fait cinq mille neuf cent cinquante-neuf mètres.";

    [Theory]
    [InlineData("le plus haut sommet du Canada")]
    [InlineData("Le plus haut sommet du Canada.")]
    [InlineData("mont Logan est le plus haut")]
    [InlineData("Il se trouve au Yukon")]
    [InlineData("plus haut sommet du canada il se trouve au")]
    public void The_assistants_own_words_are_echo(string heard) => Assert.True(EchoText.Matches(heard, Spoken));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Sous-titres réalisés par la communauté d'Amara.org")]
    [InlineData("Merci d'avoir regardé cette vidéo")]
    public void An_empty_transcript_is_echo(string heard) => Assert.True(EchoText.Matches(heard, Spoken));

    [Theory]
    [InlineData("Non, je voulais dire le Canada anglais")]
    [InlineData("Arrête, parle-moi plutôt du Québec")]
    [InlineData("Combien de lunes a Mars ?")]
    [InlineData("le Yukon")] // short: under three words
    [InlineData("Et le mont Blanc alors ?")]
    public void A_real_interruption_is_not_echo(string heard) => Assert.False(EchoText.Matches(heard, Spoken));

    [Fact]
    public void Accents_case_and_punctuation_are_ignored()
    {
        Assert.True(EchoText.Matches("CINQ MILLE, neuf cent cinquante neuf METRES!", Spoken));
        Assert.True(EchoText.Matches("il se trouve au yukon", "Il se trouve au Yukon…"));
    }

    [Fact]
    public void Scattered_common_words_of_a_long_answer_are_not_a_match()
    {
        var longAnswer = string.Join(' ', Enumerable.Repeat("le mont est un sommet du pays et il se trouve au nord", 6));
        Assert.False(EchoText.Matches("Est-ce que le pays est un sommet bleu rouge vert", longAnswer));
    }

    [Fact]
    public void Nothing_spoken_means_only_an_empty_transcript_is_echo()
    {
        Assert.False(EchoText.Matches("Bonjour tout le monde", ""));
        Assert.True(EchoText.Matches("", null));
    }
}

public class EchoSettingsTests
{
    [Fact]
    public void Echo_margin_defaults_to_10_and_can_be_turned_off()
    {
        Assert.Equal(10, AppSettings.FromValues(new Dictionary<string, string>()).EchoMarginDb);
        Assert.Equal(0, AppSettings.FromValues(new Dictionary<string, string> { ["ECHO_MARGIN_DB"] = "0" }).EchoMarginDb);
        Assert.Equal(14, AppSettings.FromValues(new Dictionary<string, string> { ["ECHO_MARGIN_DB"] = "14" }).EchoMarginDb);
    }
}
