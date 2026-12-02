using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class TurnEndingTests
{
    [Theory]
    [InlineData("Quelle est la capitale du Japon ?", TurnEnd.Finished)]
    [InlineData("Quelle est la capitale du Japon?", TurnEnd.Finished)]
    [InlineData("Dis-moi quelque chose.", TurnEnd.Finished)]
    [InlineData("Il fait beau aujourd'hui…", TurnEnd.Finished)]
    [InlineData("Et alors ?", TurnEnd.Finished)] // a question mark finishes even after a connector
    [InlineData("« Pourquoi ? »", TurnEnd.Finished)]
    [InlineData("Je voudrais savoir si", TurnEnd.Continues)]
    [InlineData("Je voudrais savoir si…", TurnEnd.Continues)]
    [InlineData("Je voudrais savoir si... euh", TurnEnd.Continues)]
    [InlineData("Je voudrais savoir si… euh…", TurnEnd.Continues)]
    [InlineData("Je cherche le prix de la", TurnEnd.Continues)]
    [InlineData("C'est comme.", TurnEnd.Continues)]
    [InlineData("Je veux savoir parce qu'", TurnEnd.Continues)]
    [InlineData("Je pars avec mon", TurnEnd.Continues)]
    [InlineData("Je voudrais des", TurnEnd.Continues)]
    [InlineData("Bonjour", TurnEnd.Unknown)]
    [InlineData("Quelle est la capitale du Japon", TurnEnd.Unknown)] // no final punctuation: nothing tells
    [InlineData("", TurnEnd.Unknown)]
    [InlineData("   ", TurnEnd.Unknown)]
    public void The_ending_tells_a_finished_question_from_a_pause_mid_sentence(string transcript, TurnEnd expected) =>
        Assert.Equal(expected, TurnEnding.Classify(transcript));

    [Fact]
    public void Null_is_unknown() => Assert.Equal(TurnEnd.Unknown, TurnEnding.Classify(null));
}

public class PauseSignalTests
{
    private const int Rate = 48000;
    private const int Frame = 1024; // 21.33 ms
    private static double FrameMs => Frame * 1000.0 / Rate;

    private static float[] Loud() =>
        Enumerable.Range(0, Frame).Select(i => (float)(0.1 * Math.Sin(2 * Math.PI * 300 * i / Rate))).ToArray();

    private static float[] Quiet(int seed)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, Frame).Select(_ => (float)((r.NextDouble() * 2 - 1) * 0.001)).ToArray();
    }

    /// <summary>A detector that has learned the room, listening with an early transcript after 250 ms of pause.</summary>
    private static VoiceActivityDetector Settled(double early = 250)
    {
        var vad = new VoiceActivityDetector { EarlyTranscriptAfterMs = early };
        for (var i = 0; i * FrameMs < 1000; i++) vad.Process(Quiet(i), Rate, false);
        return vad;
    }

    private static void Speak(VoiceActivityDetector vad, double ms)
    {
        for (var i = 0; i * FrameMs < ms; i++) vad.Process(Loud(), Rate, false);
    }

    /// <summary>Feeds silence up to <paramref name="maxMs"/>, calling <paramref name="onEvent"/> for each event;
    /// returns the events with the pause length at which each came.</summary>
    private static List<(VadResult Result, double AtMs)> Pause(VoiceActivityDetector vad, double maxMs,
        Action<VadResult>? onEvent = null)
    {
        var events = new List<(VadResult, double)>();
        for (var i = 0; i * FrameMs < maxMs; i++)
        {
            var r = vad.Process(Quiet(100 + i), Rate, false);
            if (r.Event == VadEvent.None) continue;
            events.Add((r, vad.SilenceMs));
            onEvent?.Invoke(r);
            if (r.Event is VadEvent.SpeechEnded or VadEvent.SpeechDropped) break;
        }
        return events;
    }

    [Fact]
    public void A_pause_raises_the_signal_once_with_the_recording_so_far()
    {
        var vad = Settled();
        Speak(vad, 1000);
        var events = Pause(vad, 3000);

        Assert.Equal([VadEvent.PauseStarted, VadEvent.SpeechEnded], events.Select(e => e.Result.Event));
        var started = events[0].Result;
        Assert.InRange(started.SilenceMs, 250, 250 + FrameMs);
        Assert.Equal(1, started.PauseSerial);
        Assert.True(started.Frames!.Count > 40); // the speech, with a little silence: about 1.4 s of 21 ms frames
        Assert.Equal(1, events[1].Result.PauseSerial); // the recording that ended was transcribed for this pause
    }

    [Fact]
    public void Speech_that_resumes_gives_a_new_numbered_pause_and_only_the_last_one_ends_the_recording()
    {
        var vad = Settled();
        Speak(vad, 1000);
        var first = Pause(vad, 400); // 400 ms of pause: signalled at 250, not over (900 needed)
        Assert.Equal([VadEvent.PauseStarted], first.Select(e => e.Result.Event));
        Speak(vad, 500); // the speaker goes on
        var second = Pause(vad, 3000);

        Assert.Equal([VadEvent.PauseStarted, VadEvent.SpeechEnded], second.Select(e => e.Result.Event));
        Assert.Equal(2, second[0].Result.PauseSerial);
        Assert.Equal(2, second[1].Result.PauseSerial);
    }

    [Fact]
    public void Without_a_delay_there_is_no_signal_and_a_burst_too_short_to_send_has_none()
    {
        var off = Settled(early: 0);
        Speak(off, 1000);
        Assert.Equal([VadEvent.SpeechEnded], Pause(off, 3000).Select(e => e.Result.Event));
        Assert.Equal(0, off.EarlyTranscriptAfterMs);

        var burst = Settled();
        Speak(burst, 300); // under the 500 ms of speech that are worth sending
        Assert.DoesNotContain(Pause(burst, 3000), e => e.Result.Event == VadEvent.PauseStarted);
    }

    [Fact]
    public void A_finished_ending_shortens_the_pause_and_a_continuing_one_extends_it()
    {
        var shortened = Settled();
        shortened.ShortPauseMs = 650;
        shortened.LongPauseMs = 900;
        Speak(shortened, 1000);
        var ended = Pause(shortened, 3000, r => { if (r.Event == VadEvent.PauseStarted) Assert.True(shortened.TrySetPauseOverride(r.PauseSerial, 500)); });
        Assert.Equal(VadEvent.SpeechEnded, ended[^1].Result.Event);
        Assert.InRange(ended[^1].Result.SilenceMs, 500, 500 + FrameMs);

        var extended = Settled();
        Speak(extended, 1000);
        var longer = Pause(extended, 4000, r => { if (r.Event == VadEvent.PauseStarted) Assert.True(extended.TrySetPauseOverride(r.PauseSerial, 1500)); });
        Assert.Equal(VadEvent.SpeechEnded, longer[^1].Result.Event);
        Assert.InRange(longer[^1].Result.SilenceMs, 1500, 1500 + FrameMs); // not the usual 900
    }

    [Fact]
    public void An_override_for_an_old_pause_is_refused_and_goes_away_when_speech_resumes()
    {
        var vad = Settled();
        Speak(vad, 1000);
        var first = Pause(vad, 400)[0].Result;
        Assert.True(vad.TrySetPauseOverride(first.PauseSerial, 1500));
        Speak(vad, 500); // speech resumes: the override is gone
        Assert.False(vad.TrySetPauseOverride(first.PauseSerial, 1500)); // and it is not in that pause any more
        var second = Pause(vad, 4000);
        Assert.False(vad.TrySetPauseOverride(99, 100)); // not a pause that was announced
        Assert.Equal(VadEvent.SpeechEnded, second[^1].Result.Event);
        Assert.InRange(second[^1].Result.SilenceMs, 900, 900 + FrameMs); // the usual pause again
    }

    [Fact]
    public void A_held_pause_waits_for_the_transcript_then_ends_when_it_is_released()
    {
        var vad = Settled();
        vad.ShortPauseMs = vad.LongPauseMs = 650;
        Speak(vad, 1000);
        var events = Pause(vad, 3000, r =>
        {
            if (r.Event == VadEvent.PauseStarted) Assert.True(vad.HoldPause(r.PauseSerial));
        });
        // Held: nothing ends at 650 ms; the cap (650 + 500) ends it.
        Assert.Equal(VadEvent.SpeechEnded, events[^1].Result.Event);
        Assert.InRange(events[^1].Result.SilenceMs, 650 + VoiceActivityDetector.MaxHoldMs, 650 + VoiceActivityDetector.MaxHoldMs + FrameMs);

        var released = Settled();
        released.ShortPauseMs = released.LongPauseMs = 650;
        Speak(released, 1000);
        var serial = 0;
        var early = Pause(released, 700, r => { if (r.Event == VadEvent.PauseStarted) { serial = r.PauseSerial; released.HoldPause(serial); } });
        Assert.DoesNotContain(early, e => e.Result.Event == VadEvent.SpeechEnded); // 700 ms of pause, 650 required: held
        released.ReleasePause(serial);
        var after = Pause(released, 200);
        Assert.Equal(VadEvent.SpeechEnded, after[0].Result.Event); // released: ends at once
    }

    [Fact]
    public void A_held_pause_can_be_extended_before_it_would_have_ended()
    {
        // The transcript arrives after the 650 ms pause has run: held, so it can still extend the pause.
        var vad = Settled();
        vad.ShortPauseMs = vad.LongPauseMs = 650;
        Speak(vad, 1000);
        var serial = 0;
        var events = Pause(vad, 700, r => { if (r.Event == VadEvent.PauseStarted) { serial = r.PauseSerial; vad.HoldPause(serial); } });
        Assert.DoesNotContain(events, e => e.Result.Event == VadEvent.SpeechEnded);
        Assert.True(vad.TrySetPauseOverride(serial, 1500)); // « …si, euh »: more is coming
        vad.ReleasePause(serial);
        Assert.Empty(Pause(vad, 700)); // 1,400 ms of pause so far: still going
        var ended = Pause(vad, 400);
        Assert.Equal(VadEvent.SpeechEnded, ended[^1].Result.Event);
        Assert.InRange(ended[^1].Result.SilenceMs, 1500, 1500 + FrameMs);
    }

    [Fact]
    public void A_hold_ends_with_the_pause_and_only_holds_the_pause_it_was_asked_for()
    {
        var vad = Settled();
        Assert.False(vad.HoldPause(1)); // not in speech
        Speak(vad, 1000);
        Assert.False(vad.HoldPause(1)); // no pause yet
        var pause = Pause(vad, 400)[0].Result;
        Assert.False(vad.HoldPause(pause.PauseSerial + 1)); // not that pause
        Assert.True(vad.HoldPause(pause.PauseSerial));
        Speak(vad, 500); // speech resumes: the hold is gone
        var ended = Pause(vad, 4000);
        Assert.InRange(ended[^1].Result.SilenceMs, 900, 900 + FrameMs); // the usual pause, no hold carried over
    }

    [Fact]
    public void An_override_outside_a_pause_is_refused()
    {
        var vad = Settled();
        Assert.False(vad.TrySetPauseOverride(1, 500)); // not in speech
        Speak(vad, 1000);
        Assert.False(vad.TrySetPauseOverride(1, 500)); // in speech, but no pause yet
    }
}

public class EarlyTranscriptsTests
{
    private sealed class FakeStt
    {
        public int Calls;
        public readonly List<TaskCompletionSource<CompletionResult>> Pending = [];
        public readonly List<CancellationToken> Tokens = [];

        public Task<CompletionResult> Start(CancellationToken ct)
        {
            Calls++;
            Tokens.Add(ct);
            var tcs = new TaskCompletionSource<CompletionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending.Add(tcs);
            return tcs.Task;
        }
    }

    private static CompletionResult Said(string text) => new(text, new TokenUsage(null, null), 0);

    private static Task<CompletionResult> NotCalled() => throw new InvalidOperationException("the fallback must not run");

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("condition not met");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_pause_that_ends_the_recording_hands_over_its_transcript_with_one_request()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        early.Start(1, stt.Start);
        stt.Pending[0].SetResult(Said("Quelle heure est-il ?"));

        var taken = early.Take(1, NotCalled);

        Assert.NotNull(taken);
        Assert.Equal("Quelle heure est-il ?", (await taken).Text);
        Assert.Equal(1, stt.Calls);
        Assert.Null(early.Take(1, NotCalled)); // handed over once
    }

    [Fact]
    public async Task A_transcript_still_running_is_waited_for()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        early.Start(1, stt.Start);
        var taken = early.Take(1, NotCalled)!;
        Assert.False(taken.IsCompleted);
        stt.Pending[0].SetResult(Said("Bonjour."));
        Assert.Equal("Bonjour.", (await taken).Text);
    }

    [Fact]
    public void Speech_that_resumes_cancels_the_early_transcript_and_only_the_last_pause_counts()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        early.Start(1, stt.Start);
        early.Start(2, stt.Start); // the speaker went on, then paused again

        Assert.Equal(2, stt.Calls);
        Assert.True(stt.Tokens[0].IsCancellationRequested);
        Assert.False(stt.Tokens[1].IsCancellationRequested);
        Assert.Null(early.Take(1, NotCalled)); // not the pause that ended the recording
    }

    [Fact]
    public void One_transcription_per_pause()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        early.Start(1, stt.Start);
        early.Start(1, stt.Start);
        Assert.Equal(1, stt.Calls);
    }

    [Fact]
    public async Task A_failed_early_transcript_is_made_again_from_the_whole_recording()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        early.Start(1, stt.Start);
        stt.Pending[0].SetException(new ModelException("Whisper: down"));
        var fallbackCalls = 0;

        var taken = early.Take(1, () => { fallbackCalls++; return Task.FromResult(Said("Refait.")); });

        Assert.Equal("Refait.", (await taken!).Text);
        Assert.Equal(1, fallbackCalls);
    }

    [Fact]
    public async Task The_completion_callback_runs_for_a_finished_transcript_but_not_a_cancelled_or_failed_one()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        var done = new List<(int, string)>();
        var ended = new List<int>();
        void Add(int serial, CompletionResult r) { lock (done) done.Add((serial, r.Text)); }
        void End(int serial) { lock (ended) ended.Add(serial); }
        early.Start(1, stt.Start, Add);
        early.Start(2, stt.Start, Add, settled: End); // cancels 1
        stt.Pending[0].SetResult(Said("trop tard")); // pending 1 completes after its cancellation
        stt.Pending[1].SetResult(Said("Voilà."));
        await WaitUntil(() => { lock (done) return done.Count == 1; }); // the callback runs on the thread pool
        Assert.Equal([(2, "Voilà.")], done);

        early.Start(3, stt.Start, Add, settled: End);
        stt.Pending[2].SetException(new ModelException("boom"));
        await WaitUntil(() => { lock (ended) return ended.Count == 2; }); // #2 and #3 have both ended
        lock (done) Assert.Single(done); // the failed transcript added nothing
    }

    [Fact]
    public async Task Settled_is_called_however_the_transcription_ended()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        var settled = new List<int>();
        void Add(int serial) { lock (settled) settled.Add(serial); }
        early.Start(1, stt.Start, settled: Add);
        stt.Pending[0].SetResult(Said("Bonjour."));
        early.Start(2, stt.Start, settled: Add);
        stt.Pending[1].SetException(new ModelException("down"));
        early.Start(3, stt.Start, settled: Add);
        early.Cancel();
        stt.Pending[2].SetCanceled();
        var deadline = Environment.TickCount64 + 3000;
        while (Volatile.Read(ref deadline) > Environment.TickCount64)
        {
            lock (settled) if (settled.Count == 3) break;
            await Task.Delay(10);
        }
        lock (settled) Assert.Equal([1, 2, 3], settled.Order());
    }

    [Fact]
    public void Cancel_drops_the_transcription_in_progress()
    {
        var stt = new FakeStt();
        var early = new EarlyTranscripts();
        early.Start(1, stt.Start);
        early.Cancel();
        Assert.True(stt.Tokens[0].IsCancellationRequested);
        Assert.Null(early.Take(1, NotCalled));
    }
}

public class TurnTakingSettingsTests
{
    [Fact]
    public void Defaults_and_overrides()
    {
        var d = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal(150, d.EarlyTranscriptAfterMs);
        Assert.Equal(1500, d.TurnContinuesPauseMs);
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["EARLY_TRANSCRIPT_AFTER_MS"] = "0", ["TURN_CONTINUES_PAUSE_MS"] = "2000" });
        Assert.Equal(0, s.EarlyTranscriptAfterMs);
        Assert.Equal(2000, s.TurnContinuesPauseMs);
    }

    [Theory]
    [InlineData("EARLY_TRANSCRIPT_AFTER_MS", "-1")]
    [InlineData("EARLY_TRANSCRIPT_AFTER_MS", "vite")]
    [InlineData("TURN_CONTINUES_PAUSE_MS", "0")]
    [InlineData("TURN_CONTINUES_PAUSE_MS", "long")]
    public void Bad_values_are_reported_by_name(string key, string value)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { [key] = value });
        Assert.Contains(s.Validate(), e => e.Contains(key));
    }
}
