using System.Collections.Concurrent;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class AcknowledgementTests
{
    private sealed class FakeSynth : ISpeechSynthesizer
    {
        public readonly ConcurrentQueue<(string Text, string? Voice)> Calls = new();
        public HashSet<string> Failing { get; init; } = [];
        public TaskCompletionSource? Gate { get; set; }

        public async Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct)
        {
            Calls.Enqueue((text, voice));
            if (Gate is not null) await Gate.Task.WaitAsync(ct);
            if (Failing.Contains(text)) throw new VoiceStudioException("down");
            return Enumerable.Repeat(0.5f, 2400 + text.Length).ToArray();
        }
    }

    [Fact]
    public async Task Phrases_are_synthesized_with_the_voice_once_and_a_failed_one_is_left_out()
    {
        var failing = Acknowledgements.Phrases[1];
        var synth = new FakeSynth { Failing = [failing] };
        var ack = new Acknowledgements(synth);
        Assert.False(ack.IsReady("v1"));

        await ack.PrepareAsync("v1");

        Assert.Equal(Acknowledgements.Phrases, synth.Calls.Select(c => c.Text)); // one request per phrase, in order
        Assert.All(synth.Calls, c => Assert.Equal("v1", c.Voice));
        Assert.True(ack.IsReady("v1"));
        Assert.False(ack.IsReady("v2")); // clips are per voice
        var seen = Enumerable.Range(0, 60).Select(_ => ack.Next("v1")!.Value.Phrase).ToHashSet();
        Assert.DoesNotContain(failing, seen);
        Assert.Equal(Acknowledgements.Phrases.Count - 1, seen.Count);
    }

    [Fact]
    public async Task A_voice_already_prepared_is_not_made_again_and_a_changed_voice_is()
    {
        var synth = new FakeSynth();
        var ack = new Acknowledgements(synth);
        await ack.PrepareAsync("v1");
        await ack.PrepareAsync("v1");
        Assert.Equal(Acknowledgements.Phrases.Count, synth.Calls.Count);

        await ack.PrepareAsync("v2");
        Assert.Equal(2 * Acknowledgements.Phrases.Count, synth.Calls.Count);
        Assert.Equal("v2", synth.Calls.Last().Voice);
        Assert.True(ack.IsReady("v1") && ack.IsReady("v2")); // both kept: switching back needs nothing
    }

    [Fact]
    public async Task A_newer_voice_stops_the_preparation_in_progress()
    {
        var synth = new FakeSynth { Gate = new TaskCompletionSource() };
        var ack = new Acknowledgements(synth);
        var first = ack.PrepareAsync("v1"); // blocked on its first phrase
        await Task.Delay(50);
        var second = ack.PrepareAsync("v2");
        synth.Gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.False(ack.IsReady("v1")); // cancelled before it produced anything
        Assert.True(ack.IsReady("v2"));
    }

    [Fact]
    public async Task Synthesis_that_is_down_leaves_nothing_to_play()
    {
        var ack = new Acknowledgements(new FakeSynth { Failing = [.. Acknowledgements.Phrases] });
        await ack.PrepareAsync("v1");
        Assert.False(ack.IsReady("v1"));
        Assert.Null(ack.Next("v1"));
    }

    [Fact]
    public async Task The_same_phrase_never_plays_twice_in_a_row_and_every_phrase_comes_up()
    {
        var ack = new Acknowledgements(new FakeSynth(), new Random(3).Next);
        await ack.PrepareAsync("v");
        string? last = null;
        var seen = new HashSet<string>();
        for (var i = 0; i < 200; i++)
        {
            var (phrase, samples) = ack.Next("v")!.Value;
            Assert.NotEqual(last, phrase);
            Assert.NotEmpty(samples);
            last = phrase;
            seen.Add(phrase);
        }
        Assert.Equal(Acknowledgements.Phrases.Count, seen.Count);
    }

    [Fact]
    public async Task A_single_clip_is_not_repeated_back_to_back()
    {
        var ack = new Acknowledgements(new FakeSynth { Failing = [.. Acknowledgements.Phrases.Skip(1)] });
        await ack.PrepareAsync("v");
        Assert.NotNull(ack.Next("v")); // the one clip
        Assert.Null(ack.Next("v")); // not twice in a row
    }

    [Fact]
    public async Task Clear_forgets_everything()
    {
        var ack = new Acknowledgements(new FakeSynth());
        await ack.PrepareAsync("v");
        ack.Clear();
        Assert.False(ack.IsReady("v"));
    }

    [Fact]
    public void The_phrases_are_short_and_say_nothing()
    {
        Assert.InRange(Acknowledgements.Phrases.Count, 3, 12);
        Assert.All(Acknowledgements.Phrases, p => Assert.True(p.Length <= 12, p));
        // None of them says anything about the question.
        Assert.All(Acknowledgements.Phrases, p => Assert.False(p.Contains('?') || p.Contains('!'), p));
        Assert.Equal(Acknowledgements.Phrases.Count, Acknowledgements.Phrases.Distinct().Count());
    }
}

public class SpeechClipTests
{
    private sealed class RecordingScheduler : IAudioScheduler
    {
        public readonly ConcurrentQueue<(int Length, double Pause, string? Msg)> Scheduled = new();
        public int Stops;
        public int SampleRate => 24000;
        public bool IsPlaying => !Scheduled.IsEmpty;
        public event Action? Idle;

        public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
        {
            Scheduled.Enqueue((samples.Length, pauseAfterS, messageId));
            return new ScheduleResult(0.05, 0);
        }

        public void Stop() { Stops++; Idle?.Invoke(); }
    }

    private sealed class ToneSynth : ISpeechSynthesizer
    {
        public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct) =>
            Task.FromResult(Enumerable.Repeat(0.5f, 24000).ToArray());
    }

    [Fact]
    public async Task A_clip_is_scheduled_at_once_and_the_answer_follows_it()
    {
        var sched = new RecordingScheduler();
        var q = new SpeechQueue(new ToneSynth(), sched, () => "v");

        q.PlayClip(Enumerable.Repeat(0.5f, 12000).ToArray()); // « Mm. » from the question's submission

        var clip = Assert.Single(sched.Scheduled);
        Assert.Null(clip.Msg); // it belongs to no answer
        Assert.Equal(SpeechQueue.ClipPauseS, clip.Pause);
        Assert.True(q.IsSpeaking);

        q.Enqueue("Voilà la réponse.", new SpeechMessage("a", TimeProvider.System.GetTimestamp()));
        var deadline = Environment.TickCount64 + 3000;
        while (sched.Scheduled.Count < 2 && Environment.TickCount64 < deadline) await Task.Delay(5);

        var order = sched.Scheduled.ToArray();
        Assert.Equal(2, order.Length);
        Assert.Null(order[0].Msg); // the clip first,
        Assert.Equal("a", order[1].Msg); // the answer after it (the mixer places it after the clip and its pause)
    }

    [Fact]
    public void An_empty_clip_plays_nothing_and_stop_silences_a_clip()
    {
        var sched = new RecordingScheduler();
        var q = new SpeechQueue(new ToneSynth(), sched, () => "v");
        q.PlayClip([]);
        Assert.Empty(sched.Scheduled);

        q.PlayClip(Enumerable.Repeat(0.5f, 12000).ToArray());
        q.Stop(); // Arrêter, a newer question or a barge-in
        Assert.Equal(1, sched.Stops);
    }
}
