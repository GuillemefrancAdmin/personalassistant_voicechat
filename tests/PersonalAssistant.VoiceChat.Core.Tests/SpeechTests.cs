using System.Collections.Concurrent;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class SpeechChunkerTests
{
    [Fact]
    public void Sentences_first_clause_then_sentences()
    {
        var c = new SpeechChunker(TtsChunking.Sentences);
        Assert.Equal(["Les araignées ont huit pattes,"], c.Feed("Les araignées ont huit pattes, et elles", false));
        Assert.Equal(["et elles tissent des toiles."], c.Feed("Les araignées ont huit pattes, et elles tissent des toiles. Fin", false));
        Assert.Equal(["Fin"], c.Feed("Les araignées ont huit pattes, et elles tissent des toiles. Fin", true));
    }

    [Fact]
    public void A_short_opener_is_spoken_once_a_space_follows_it()
    {
        // The relay opener is one short sentence; the pipeline adds a space when it is final, so it does not wait
        // for the relay model's first word (it used to leave 4.5-6.5 s late, merged with it).
        var c = new SpeechChunker(TtsChunking.Sentences);
        Assert.Empty(c.Feed("Le Louvre, je vois !", false));
        Assert.Equal(["Le Louvre, je vois !"], c.Feed("Le Louvre, je vois ! ", false));
        Assert.Equal(["C'est un musée."], c.Feed("Le Louvre, je vois ! C'est un musée. ", false));
    }

    [Fact]
    public void Sentences_first_clause_needs_five_words()
    {
        var c = new SpeechChunker(TtsChunking.Sentences);
        var text = "Oui, bien sûr. Les araignées ont huit pattes. Voilà ";
        // "Oui," and "Oui, bien sûr." have fewer than 5 words; the first 5+ word clause ends at "pattes."
        Assert.Equal(["Oui, bien sûr. Les araignées ont huit pattes."], c.Feed(text, false));
    }

    [Fact]
    public void Sentences_cut_after_twelve_words_without_punctuation()
    {
        var c = new SpeechChunker(TtsChunking.Sentences);
        var words = string.Join(' ', Enumerable.Range(1, 13).Select(i => "m" + i));
        Assert.Equal([string.Join(' ', Enumerable.Range(1, 12).Select(i => "m" + i))], c.Feed(words, false));
        Assert.Equal(["m13"], c.Feed(words, true));
    }

    [Fact]
    public void Short_unpunctuated_answer_waits_for_the_end()
    {
        var c = new SpeechChunker(TtsChunking.Sentences);
        Assert.Empty(c.Feed("Bonjour à toi", false));
        Assert.Equal(["Bonjour à toi"], c.Feed("Bonjour à toi", true));
    }

    [Fact]
    public void First_sentence_then_rest()
    {
        var c = new SpeechChunker(TtsChunking.First);
        Assert.Equal(["Première phrase."], c.Feed("Première phrase. Deuxième", false));
        Assert.Empty(c.Feed("Première phrase. Deuxième phrase. Troisième", false));
        Assert.Equal(["Deuxième phrase. Troisième."], c.Feed("Première phrase. Deuxième phrase. Troisième.", true));
    }

    [Fact]
    public void Block_waits_for_complete_answer()
    {
        var c = new SpeechChunker(TtsChunking.Block);
        Assert.Empty(c.Feed("Une phrase. Deux phrases. ", false));
        Assert.Equal(["Une phrase. Deux phrases. Trois."], c.Feed("Une phrase. Deux phrases. Trois.", true));
    }

    [Fact]
    public void Long_block_is_split_at_sentence_ends_within_4000_chars()
    {
        var sentence = "Il était une fois un petit chat très curieux qui aimait explorer. ";
        var story = string.Concat(Enumerable.Repeat(sentence, 6000 / sentence.Length + 1)).TrimEnd();
        Assert.True(story.Length > 6000);
        var chunks = new SpeechChunker(TtsChunking.Block).Feed(story, true);
        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, ch => Assert.True(ch.Length <= SpeechChunker.OneShotMaxChars));
        Assert.All(chunks, ch => Assert.EndsWith(".", ch));
        Assert.Equal(story.Replace(" ", ""), string.Concat(chunks).Replace(" ", ""));
    }

    [Fact]
    public void Long_block_without_sentence_end_is_cut_at_4000()
    {
        var text = new string('a', 4500);
        var chunks = new SpeechChunker(TtsChunking.Block).Feed(text, true);
        Assert.Equal([4000, 500], chunks.Select(c => c.Length));
    }

    [Fact]
    public void Strategy_is_read_at_each_feed()
    {
        var strategy = TtsChunking.Block;
        var c = new SpeechChunker(() => strategy);
        Assert.Empty(c.Feed("Les araignées ont huit pattes, et", false));
        strategy = TtsChunking.Sentences;
        Assert.Equal(["Les araignées ont huit pattes,"], c.Feed("Les araignées ont huit pattes, et", false));
    }
}

public class SpeechQueueTests
{
    private sealed class FakeSynth : ISpeechSynthesizer
    {
        public readonly ConcurrentQueue<Call> Calls = new();
        public bool AutoComplete { get; init; }
        public Func<string, float[]>? Audio { get; init; }

        public sealed record Call(string Text, string? Voice, CancellationToken Ct, TaskCompletionSource<float[]> Result);

        public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct)
        {
            var call = new Call(text, voice, ct, new TaskCompletionSource<float[]>(TaskCreationOptions.RunContinuationsAsynchronously));
            Calls.Enqueue(call);
            if (AutoComplete) call.Result.SetResult(Audio?.Invoke(text) ?? Tone(2400));
            ct.Register(() => call.Result.TrySetCanceled(ct));
            return call.Result.Task;
        }

        public Call Get(int i) => Calls.ElementAt(i);
    }

    private sealed class FakeScheduler : IAudioScheduler
    {
        public readonly ConcurrentQueue<(int Length, double Pause, string? Msg)> Scheduled = new();
        public int Stops;
        public int SampleRate => 24000;
        public bool IsPlaying => false;
        public event Action? Idle;

        public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
        {
            Scheduled.Enqueue((samples.Length, pauseAfterS, messageId));
            Idle?.Invoke();
            return new ScheduleResult(0.05, 0);
        }

        public void Stop() => Stops++;
    }

    private static float[] Tone(int length) => Enumerable.Repeat(0.5f, length).ToArray();

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("condition not met");
            await Task.Delay(5);
        }
    }

    private static SpeechMessage Msg(string id) => new(id, TimeProvider.System.GetTimestamp());

    // Requests are made from a Task.Run: their order in Calls is not guaranteed under load.
    private static FakeSynth.Call ByText(FakeSynth synth, string text) => synth.Calls.First(c => c.Text == text);

    [Fact]
    public async Task At_most_two_in_flight_and_waiting_sentences_are_merged()
    {
        var synth = new FakeSynth();
        var q = new SpeechQueue(synth, new FakeScheduler(), () => "v");
        var m = Msg("a");
        q.Enqueue("Un.", m);
        q.Enqueue("Deux.", m);
        q.Enqueue("Trois.", m);
        q.Enqueue("Quatre.", m);
        q.Enqueue("Cinq.", m);
        await WaitUntil(() => synth.Calls.Count == 2);
        await Task.Delay(30);
        Assert.Equal(2, synth.Calls.Count);
        ByText(synth, "Un.").Result.SetResult(Tone(100));
        await WaitUntil(() => synth.Calls.Count == 3);
        Assert.Equal("Trois. Quatre. Cinq.", ByText(synth, "Trois. Quatre. Cinq.").Text);
        Assert.Equal("v", ByText(synth, "Trois. Quatre. Cinq.").Voice);
    }

    [Fact]
    public async Task First_chunk_plays_while_the_second_request_is_still_in_flight()
    {
        var synth = new FakeSynth();
        var sched = new FakeScheduler();
        var q = new SpeechQueue(synth, sched, () => "v");
        var m = Msg("a");
        q.Enqueue("Un.", m);
        q.Enqueue("Deux.", m);
        await WaitUntil(() => synth.Calls.Count == 2);

        // Only the first sentence's audio has arrived; the second request is still running.
        ByText(synth, "Un.").Result.SetResult(Tone(2400));
        await WaitUntil(() => !sched.Scheduled.IsEmpty);
        Assert.False(ByText(synth, "Deux.").Result.Task.IsCompleted);
        Assert.Single(sched.Scheduled); // scheduled, audible: no wait for request two

        // The second plays after it when its audio arrives.
        ByText(synth, "Deux.").Result.SetResult(Tone(2400));
        await WaitUntil(() => sched.Scheduled.Count == 2);
    }

    [Fact]
    public async Task Merge_respects_400_chars_and_message_boundaries()
    {
        var synth = new FakeSynth();
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var a = Msg("a");
        var b = Msg("b");
        q.Enqueue("x", a);
        q.Enqueue("y", a);
        var long1 = new string('l', 250) + ".";
        q.Enqueue(long1, a);
        q.Enqueue(new string('m', 200) + ".", a);
        q.Enqueue("Autre message.", b);
        await WaitUntil(() => synth.Calls.Count == 2);
        synth.Get(0).Result.SetResult(Tone(10));
        synth.Get(1).Result.SetResult(Tone(10));
        await WaitUntil(() => synth.Calls.Count == 4);
        Assert.Equal(long1, synth.Get(2).Text);
        Assert.StartsWith("mmm", synth.Get(3).Text);
        synth.Get(2).Result.SetResult(Tone(10));
        await WaitUntil(() => synth.Calls.Count == 5);
        Assert.Equal("Autre message.", synth.Get(4).Text);
    }

    [Fact]
    public async Task Chunks_play_in_written_order()
    {
        var synth = new FakeSynth();
        var sched = new FakeScheduler();
        var q = new SpeechQueue(synth, sched, () => null);
        var m = Msg("a");
        q.Enqueue("Premier,", m);
        q.Enqueue("Second.", m);
        await WaitUntil(() => synth.Calls.Count == 2);
        ByText(synth, "Second.").Result.SetResult(Tone(4800));
        await Task.Delay(50);
        Assert.Empty(sched.Scheduled);
        ByText(synth, "Premier,").Result.SetResult(Tone(2400));
        await WaitUntil(() => sched.Scheduled.Count == 2);
        var s = sched.Scheduled.ToArray();
        Assert.Equal(2400, s[0].Length);
        Assert.Equal(SpeechQueue.ClausePauseS, s[0].Pause);
        Assert.Equal(4800, s[1].Length);
        Assert.Equal(SpeechQueue.SentencePauseS, s[1].Pause);
        Assert.Equal("a", s[0].Msg);
    }

    [Fact]
    public async Task Stop_cancels_requests_and_drops_late_chunks()
    {
        var synth = new FakeSynth();
        var sched = new FakeScheduler();
        var q = new SpeechQueue(synth, sched, () => null);
        var m = Msg("a");
        q.Enqueue("Un.", m);
        q.Enqueue("Deux.", m);
        q.Enqueue("Trois.", m);
        await WaitUntil(() => synth.Calls.Count == 2);
        q.StopVoice("a");
        Assert.True(synth.Get(0).Ct.IsCancellationRequested);
        Assert.True(synth.Get(1).Ct.IsCancellationRequested);
        Assert.Equal(1, sched.Stops);
        // Later chunks of the muted message are ignored.
        q.Enqueue("Quatre.", m);
        await Task.Delay(50);
        Assert.Equal(2, synth.Calls.Count);
        Assert.Empty(sched.Scheduled);
        await WaitUntil(() => !q.IsSpeaking);
        // A new message speaks again.
        q.Enqueue("Nouveau.", Msg("b"));
        await WaitUntil(() => synth.Calls.Count == 3);
        synth.Get(2).Result.SetResult(Tone(100));
        await WaitUntil(() => sched.Scheduled.Count == 1);
    }

    [Fact]
    public async Task Errors_reported_once_with_tts_prefix()
    {
        var synth = new FakeSynth();
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var errors = new ConcurrentQueue<string>();
        q.Error += errors.Enqueue;
        var m = Msg("a");
        q.Enqueue("Un.", m);
        q.Enqueue("Deux.", m);
        await WaitUntil(() => synth.Calls.Count == 2);
        synth.Get(0).Result.SetException(new VoiceStudioException("Voice Studio 500: model not loaded"));
        synth.Get(1).Result.SetException(new VoiceStudioException("Voice Studio 500: model not loaded"));
        await WaitUntil(() => !q.IsSpeaking);
        Assert.Equal(["TTS: Voice Studio 500: model not loaded"], errors);
    }

    [Fact]
    public async Task Stats_and_speaking_state()
    {
        var synth = new FakeSynth { AutoComplete = true };
        var q = new SpeechQueue(synth, new FakeScheduler(), () => "Narrateur");
        var stats = new ConcurrentDictionary<string, TtsStats>();
        var speaking = new ConcurrentQueue<bool>();
        q.StatsChanged += (id, s) => stats[id] = s;
        q.SpeakingChanged += speaking.Enqueue;
        var m = Msg("a");
        q.BeginMessage(m);
        q.Enqueue("Bonjour.", m);
        await WaitUntil(() => stats.TryGetValue("a", out var s) && s.FirstAudioMs is not null);
        await WaitUntil(() => !q.IsSpeaking);
        var st = stats["a"];
        Assert.Equal("Narrateur", st.Voice);
        Assert.Equal(1, st.Count);
        Assert.Single(st.SynthMs);
        Assert.Equal(100, st.AudioMs, 1); // 2400 samples at 24 kHz
        Assert.True(st.FirstAudioMs >= 50);
        Assert.Equal([true, false], speaking);
    }

    private static int Prepared(int length) => AudioDsp.PrepareChunk(Tone(length), AnswerRecorder.SampleRate).Length;

    private static int WavSamples(byte[] wav)
    {
        var (mono, rate) = WavDecoder.Decode(wav, maxSeconds: 3600);
        Assert.Equal(AnswerRecorder.SampleRate, rate);
        return mono.Length;
    }

    [Fact]
    public async Task Recorder_keeps_chunks_and_pauses_in_order()
    {
        var synth = new FakeSynth();
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var recorder = new AnswerRecorder();
        q.ChunkScheduled += recorder.Add;
        var m = Msg("a");
        q.Enqueue("Premier,", m);
        q.Enqueue("Second.", m);
        await WaitUntil(() => synth.Calls.Count == 2);
        ByText(synth, "Premier,").Result.SetResult(Tone(2400));
        ByText(synth, "Second.").Result.SetResult(Tone(4800));
        await WaitUntil(() => !q.IsSpeaking);
        var wav = recorder.Finish("a");
        Assert.NotNull(wav);
        // First chunk, its clause pause, second chunk (the pause after the last one is dropped).
        var expected = Prepared(2400) + (int)Math.Round(SpeechQueue.ClausePauseS * AnswerRecorder.SampleRate) + Prepared(4800);
        Assert.Equal(expected, WavSamples(wav));
        Assert.Null(recorder.Finish("a")); // forgotten once produced
    }

    [Fact]
    public async Task Recorder_keeps_only_what_was_scheduled_before_a_stop()
    {
        var synth = new FakeSynth();
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var recorder = new AnswerRecorder();
        q.ChunkScheduled += recorder.Add;
        var m = Msg("a");
        q.Enqueue("Un.", m);
        q.Enqueue("Deux.", m);
        await WaitUntil(() => synth.Calls.Count == 2);
        ByText(synth, "Un.").Result.SetResult(Tone(2400));
        await WaitUntil(() => recorder.Has("a"));
        q.StopVoice("a");
        ByText(synth, "Deux.").Result.TrySetResult(Tone(4800)); // too late: dropped
        await WaitUntil(() => !q.IsSpeaking);
        Assert.Equal(Prepared(2400), WavSamples(recorder.Finish("a")!));
    }

    [Fact]
    public async Task Recorder_does_not_mix_messages()
    {
        var synth = new FakeSynth { AutoComplete = true, Audio = t => Tone(t.StartsWith('A') ? 2400 : 7200) };
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var recorder = new AnswerRecorder();
        q.ChunkScheduled += recorder.Add;
        q.Enqueue("A un.", Msg("a"));
        q.Enqueue("B un.", Msg("b"));
        await WaitUntil(() => recorder.Has("a") && recorder.Has("b"));
        await WaitUntil(() => !q.IsSpeaking);
        Assert.Equal(Prepared(2400), WavSamples(recorder.Finish("a")!));
        Assert.Equal(Prepared(7200), WavSamples(recorder.Finish("b")!));
        Assert.Null(recorder.Finish("c"));
    }

    [Fact]
    public async Task Chunks_without_a_message_are_not_recorded()
    {
        var synth = new FakeSynth { AutoComplete = true };
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var count = 0;
        q.ChunkScheduled += (_, _, _) => count++;
        q.Enqueue("Sans message.", null);
        await WaitUntil(() => !q.IsSpeaking);
        await Task.Delay(20);
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task A_voice_change_between_messages_never_changes_a_message_already_started()
    {
        var synth = new FakeSynth();
        var voice = "male";
        var q = new SpeechQueue(synth, new FakeScheduler(), () => voice);
        var first = Msg("a");
        q.Enqueue("Premier.", first);
        await WaitUntil(() => synth.Calls.Count == 1);
        voice = "female"; // another person is recognised: the next answer is theirs
        q.Enqueue("Suite du premier.", first);
        var second = Msg("b");
        q.Enqueue("Pour Marie.", second);
        await WaitUntil(() => synth.Calls.Count == 2);
        synth.Get(0).Result.SetResult(Tone(100));
        await WaitUntil(() => synth.Calls.Count == 3);
        Assert.Equal("male", ByText(synth, "Premier.").Voice);
        Assert.Equal("male", ByText(synth, "Suite du premier.").Voice);
        Assert.Equal("female", ByText(synth, "Pour Marie.").Voice);
    }

    [Fact]
    public async Task Warm_up_ignores_errors_and_counts_nothing()
    {
        var synth = new FakeSynth();
        var q = new SpeechQueue(synth, new FakeScheduler(), () => null);
        var warm = q.WarmUpAsync("v2");
        await WaitUntil(() => synth.Calls.Count == 1);
        Assert.Equal("Bonjour.", synth.Get(0).Text);
        Assert.Equal("v2", synth.Get(0).Voice);
        synth.Get(0).Result.SetException(new VoiceStudioException("down"));
        await warm;
        Assert.False(q.IsSpeaking);
    }

    /// <summary>A scheduler whose chunks start at scripted offsets (seconds from now), in order.</summary>
    private sealed class ScriptedScheduler(params double[] starts) : IAudioScheduler
    {
        private int _next;
        public int SampleRate => 24000;
        public bool IsPlaying => false;
        public event Action? Idle;
        public int Scheduled => _next;

        public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
        {
            var start = starts[Math.Min(_next++, starts.Length - 1)];
            Idle?.Invoke();
            return new ScheduleResult(start, 0);
        }

        public void Stop() { }
    }

    private static async Task Say(SpeechQueue q, ScriptedScheduler sched, string text, SpeechMessage msg)
    {
        var before = sched.Scheduled;
        q.Enqueue(text, msg);
        await WaitUntil(() => sched.Scheduled > before);
    }

    [Fact]
    public async Task Played_text_is_what_had_started_by_a_moment()
    {
        // Three one-second chunks of the same answer start 0.05 s, 2 s and 4 s from now.
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var t0 = time.GetTimestamp();
        var sched = new ScriptedScheduler(0.05, 2, 4);
        var synth = new FakeSynth { AutoComplete = true, Audio = _ => Tone(24000) };
        var q = new SpeechQueue(synth, sched, () => "v", time);
        var m = new SpeechMessage("a", t0);
        await Say(q, sched, "Un.", m);
        await Say(q, sched, "Deux.", m);
        await Say(q, sched, "Trois.", m);

        long At(double s) => t0 + (long)(s * time.TimestampFrequency);
        Assert.Equal("", q.PlayedText("a", At(0)));
        Assert.Equal("Un.", q.PlayedText("a", At(0.5)));
        Assert.Equal("Un. Deux.", q.PlayedText("a", At(2.5))); // a chunk counts from its first sound
        Assert.Equal("Un. Deux. Trois.", q.PlayedText("a", At(30)));
        Assert.Equal("", q.PlayedText("other", At(30)));
    }

    [Fact]
    public async Task Spoken_text_is_what_overlaps_a_span_of_any_message()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var t0 = time.GetTimestamp();
        var sched = new ScriptedScheduler(0.05, 2, 4);
        var synth = new FakeSynth { AutoComplete = true, Audio = _ => Tone(24000) };
        var q = new SpeechQueue(synth, sched, () => "v", time);
        await Say(q, sched, "Un.", new SpeechMessage("a", t0));
        await Say(q, sched, "Deux.", new SpeechMessage("a", t0));
        await Say(q, sched, "Trois.", new SpeechMessage("b", t0));

        long At(double s) => t0 + (long)(s * time.TimestampFrequency);
        Assert.Equal("Deux.", q.SpokenText(At(2.2), At(2.4)));
        Assert.Equal("Un. Deux. Trois.", q.SpokenText(At(0.5), At(4.5)));
        Assert.Equal("", q.SpokenText(At(20), At(21)));
    }
}
