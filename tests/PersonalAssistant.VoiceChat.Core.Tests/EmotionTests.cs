using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using PersonalAssistant.VoiceChat.Core.Tts;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ConversationEmotionTests
{
    [Theory]
    [InlineData("joyeux", ConversationEmotion.Joyeux)]
    [InlineData(" Joyeuse ", ConversationEmotion.Joyeux)]
    [InlineData("sérieux", ConversationEmotion.Serieux)]
    [InlineData("SERIEUX", ConversationEmotion.Serieux)]
    [InlineData("triste", ConversationEmotion.Compatissant)]
    [InlineData("enthousiasme", ConversationEmotion.Enthousiaste)]
    [InlineData("calm", ConversationEmotion.Calme)]
    [InlineData("neutre", ConversationEmotion.Neutre)]
    public void A_models_word_is_read_as_an_emotion(string word, string expected) =>
        Assert.Equal(expected, ConversationEmotion.Parse(word));

    [Theory]
    [InlineData("")]
    [InlineData("furieux")]
    [InlineData(null)]
    public void An_unknown_word_is_no_emotion(string? word) => Assert.Null(ConversationEmotion.Parse(word));

    [Fact]
    public void Joyful_voices_speak_faster_and_gentle_ones_slower()
    {
        Assert.Equal(1.0, ConversationEmotion.Speed(ConversationEmotion.Neutre));
        Assert.True(ConversationEmotion.Speed(ConversationEmotion.Enthousiaste) > ConversationEmotion.Speed(ConversationEmotion.Joyeux));
        Assert.True(ConversationEmotion.Speed(ConversationEmotion.Joyeux) > 1.0);
        Assert.True(ConversationEmotion.Speed(ConversationEmotion.Compatissant) < ConversationEmotion.Speed(ConversationEmotion.Calme));
        Assert.True(ConversationEmotion.Speed(ConversationEmotion.Calme) < 1.0);
        Assert.Equal("sérieux", ConversationEmotion.Label(ConversationEmotion.Serieux));
    }

    [Fact]
    public void The_instruction_says_the_current_tone_or_that_the_conversation_starts()
    {
        var started = ConversationEmotion.Instruction("Ton : {ton}.", new EmotionContext(ConversationEmotion.Calme, true));
        Assert.Equal("Ton : calme.", started);
        var fresh = ConversationEmotion.Instruction("Ton : {ton}.", new EmotionContext(ConversationEmotion.Neutre, false));
        Assert.Contains("début de la conversation", fresh);
        Assert.DoesNotContain("{ton}", fresh);
    }

    [Fact]
    public void The_default_prompts_name_every_emotion_and_the_current_tone()
    {
        foreach (var id in ConversationEmotion.All) Assert.Contains($"[ton:{id}]", DefaultPrompts.Emotion);
        Assert.Contains("{ton}", DefaultPrompts.Emotion);
        Assert.Contains("{ton}", DefaultPrompts.EmotionContinue);
        Assert.Contains("Do not write any tone marker", DefaultPrompts.EmotionContinue);
    }

    [Fact]
    public void The_emotion_prompt_is_a_setting()
    {
        Assert.Equal(DefaultPrompts.Emotion, AppSettings.FromValues(new Dictionary<string, string>()).EmotionPrompt);
        Assert.Equal("Mon ton : {ton}", AppSettings.FromValues(new Dictionary<string, string> { ["EMOTION_PROMPT"] = "Mon ton : {ton}" }).EmotionPrompt);
    }

    [Fact]
    public void The_option_is_on_by_default_and_belongs_to_each_person()
    {
        Assert.True(new UserPreferences().VoiceEmotion);
        var prefs = new UserPreferences { VoiceEmotion = false };
        var personal = PersonalSettings.From(prefs);
        Assert.False(personal.VoiceEmotion);
        Assert.False(personal.ApplyTo(new UserPreferences()).VoiceEmotion);
        Assert.False(personal.ForNewPerson().VoiceEmotion);
    }
}

public class EmotionStreamTests
{
    private static (string Text, string Emotion) Read(string current, params string[] deltas)
    {
        var stream = new EmotionStream(current);
        var text = string.Concat(deltas.Select(stream.Feed)) + stream.Flush();
        return (text, stream.Emotion);
    }

    [Fact]
    public void The_marker_is_taken_off_and_chooses_the_emotion()
    {
        var (text, emotion) = Read("neutre", "[ton:joyeux] Super nouvelle !");
        Assert.Equal("Super nouvelle !", text);
        Assert.Equal("joyeux", emotion);
    }

    [Fact]
    public void A_marker_split_across_deltas_is_held_until_it_is_whole()
    {
        var stream = new EmotionStream("neutre");
        Assert.Equal("", stream.Feed("[to"));
        Assert.False(stream.Decided);
        Assert.Equal("", stream.Feed("n:comp"));
        Assert.False(stream.Decided);
        Assert.Equal("Je suis", stream.Feed("assionné] Je suis"));
        Assert.True(stream.Decided);
        Assert.Equal("neutre", stream.Emotion); // « compassionné » is not one of the words
    }

    [Fact]
    public void A_split_marker_with_a_known_word_chooses_it()
    {
        var stream = new EmotionStream("neutre");
        Assert.Equal("", stream.Feed("[ton:"));
        Assert.Equal("", stream.Feed("compatissant]"));
        Assert.Equal("Oh non.", stream.Feed(" Oh non."));
        Assert.Equal("compatissant", stream.Emotion);
    }

    [Fact]
    public void Text_that_does_not_start_with_a_bracket_goes_on_at_once_with_the_conversations_emotion()
    {
        var stream = new EmotionStream("calme");
        Assert.Equal("Bonjour", stream.Feed("Bonjour"));
        Assert.True(stream.Decided);
        Assert.Equal("calme", stream.Emotion);
    }

    [Fact]
    public void Whitespace_alone_does_not_decide()
    {
        var stream = new EmotionStream("neutre");
        Assert.Equal("", stream.Feed(" "));
        Assert.False(stream.Decided);
        Assert.Equal("Salut", stream.Feed("Salut").TrimStart());
    }

    [Fact]
    public void A_sound_tag_at_the_start_is_not_a_marker()
    {
        var (text, emotion) = Read("neutre", "[sigh] Je suis désolé.");
        Assert.Equal("[sigh] Je suis désolé.", text);
        Assert.Equal("neutre", emotion);
    }

    [Fact]
    public void A_bracket_that_never_closes_is_released_after_forty_characters()
    {
        var stream = new EmotionStream("calme");
        var released = stream.Feed("[ton:" + new string('x', 40));
        Assert.True(stream.Decided);
        Assert.Contains("xxxx", released);
        Assert.Equal("calme", stream.Emotion);
    }

    [Fact]
    public void A_held_start_that_ends_the_answer_is_text_after_all()
    {
        var stream = new EmotionStream("neutre");
        Assert.Equal("", stream.Feed("[ok"));
        Assert.Equal("[ok", stream.Flush());
    }

    [Fact]
    public void A_marker_later_in_the_answer_is_dropped_without_changing_the_emotion()
    {
        var (text, emotion) = Read("joyeux", "Bien sûr. ", "Voici la suite [ton:serieux] du texte.");
        Assert.Equal("Bien sûr. Voici la suite du texte.", text);
        Assert.Equal("joyeux", emotion);
    }

    [Fact]
    public void An_unknown_word_in_the_marker_keeps_the_emotion_but_still_hides_the_marker()
    {
        var (text, emotion) = Read("calme", "[ton:furieux] Attention !");
        Assert.Equal("Attention !", text);
        Assert.Equal("calme", emotion);
    }

    [Fact]
    public void Remove_takes_the_marker_and_the_space_before_it_only()
    {
        Assert.Equal("a b", EmotionMarker.Remove("a [ton:calme] b"));
        Assert.Equal("a", EmotionMarker.Remove("a [TON : Joyeux]"));
        Assert.Equal("[sigh] a", EmotionMarker.Remove("[sigh] a"));
        Assert.Equal("calme", EmotionMarker.Find("[ton:calme] x"));
    }
}

public class EmotionVoicesTests
{
    private static VoiceInfo V(string id, string name) => new(id, name, "profile", "fr");

    [Fact]
    public void Variants_are_hidden_from_the_voices_and_found_by_voice_and_emotion()
    {
        var (voices, variants) = EmotionVoices.Split(
        [
            V("a", "Male-standard"), V("b", "Male-standard - joyeux"), V("c", "Male-standard - Compatissant"),
            V("d", "female-standard"), V("e", "Ma voix - neutre"), V("f", "Duo - Solo - calme"),
        ]);
        Assert.Equal(["a", "d", "e"], voices.Select(v => v.Id)); // « - neutre » is not a variant; « Duo - Solo » has no base but is one of Duo - Solo
        Assert.Equal("b", EmotionVoices.VariantId(variants, "Male-standard", ConversationEmotion.Joyeux));
        Assert.Equal("c", EmotionVoices.VariantId(variants, "male-standard", ConversationEmotion.Compatissant));
        Assert.Equal("f", EmotionVoices.VariantId(variants, "Duo - Solo", ConversationEmotion.Calme));
        Assert.Null(EmotionVoices.VariantId(variants, "female-standard", ConversationEmotion.Joyeux));
        Assert.Null(EmotionVoices.VariantId(variants, null, ConversationEmotion.Joyeux));
    }

    [Fact]
    public async Task The_voice_list_keeps_variants_out_of_the_picker_and_resolves_them()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"voices":[
              {"id":"b55cfbdd","name":"female-standard","type":"profile"},
              {"id":"3e46a72a","name":"Male-standard","type":"profile"},
              {"id":"3e46a72b","name":"Male-standard - joyeux","type":"profile"}
            ]}
            """)));
        var settings = AppSettings.FromValues(new Dictionary<string, string>());
        var list = await new VoiceStudioClient(new HttpClient(h), settings).ListVoicesAsync(default);
        Assert.Equal(["b55cfbdd", "3e46a72a"], list.Voices.Select(v => v.Id));
        Assert.Equal("3e46a72b", list.VariantOf("3e46a72a", ConversationEmotion.Joyeux));
        Assert.Null(list.VariantOf("3e46a72a", ConversationEmotion.Calme));
        Assert.Null(list.VariantOf("b55cfbdd", ConversationEmotion.Joyeux));
    }

    [Fact]
    public void The_payload_carries_the_speed_only_when_it_is_not_normal()
    {
        var client = new VoiceStudioClient(new HttpClient(new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, "{}")))),
            AppSettings.FromValues(new Dictionary<string, string>()));
        Assert.False(client.BuildPayload("Salut.", "v").ContainsKey("speed"));
        Assert.False(client.BuildPayload("Salut.", "v", 1.0).ContainsKey("speed"));
        Assert.Equal(1.08, client.BuildPayload("Salut.", "v", 1.08)["speed"]!.GetValue<double>());
        Assert.Equal(4.0, client.BuildPayload("Salut.", "v", 9)["speed"]!.GetValue<double>());
    }
}

public class EmotionSpeechQueueTests
{
    private sealed class FakeSynth : ISpeechSynthesizer
    {
        public readonly ConcurrentQueue<(string Text, string? Voice, double Speed)> Calls = new();

        public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct) => SynthesizeAsync(text, voice, 1.0, ct);

        public Task<float[]> SynthesizeAsync(string text, string? voice, double speed, CancellationToken ct)
        {
            Calls.Enqueue((text, voice, speed));
            return Task.FromResult(Enumerable.Repeat(0.5f, 2400).ToArray());
        }
    }

    private sealed class FakeScheduler : IAudioScheduler
    {
        public int SampleRate => 24000;
        public bool IsPlaying => false;
        public event Action? Idle;
        public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId) { Idle?.Invoke(); return new ScheduleResult(0.05, 0); }
        public void Stop() { }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 3000;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("condition not met");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task A_messages_style_gives_every_chunk_its_voice_and_speed()
    {
        var synth = new FakeSynth();
        var queue = new SpeechQueue(synth, new FakeScheduler(), () => "base");
        var msg = new SpeechMessage("m1", TimeProvider.System.GetTimestamp());
        queue.SetStyle(msg, "variant", 1.08);
        queue.Enqueue("Un.", msg);
        await WaitUntil(() => synth.Calls.Count >= 1);
        queue.Enqueue("Deux.", msg);
        await WaitUntil(() => synth.Calls.Count >= 2);
        Assert.All(synth.Calls, c => Assert.Equal(("variant", 1.08), (c.Voice, c.Speed)));
    }

    [Fact]
    public async Task A_message_without_style_speaks_with_the_active_voice_at_normal_speed()
    {
        var synth = new FakeSynth();
        var queue = new SpeechQueue(synth, new FakeScheduler(), () => "base");
        queue.Enqueue("Un.", new SpeechMessage("m2", TimeProvider.System.GetTimestamp()));
        await WaitUntil(() => synth.Calls.Count >= 1);
        var call = synth.Calls.Single();
        Assert.Equal(("base", 1.0), (call.Voice, call.Speed));
    }

    [Fact]
    public async Task The_style_counts_only_before_the_message_has_started()
    {
        var synth = new FakeSynth();
        var queue = new SpeechQueue(synth, new FakeScheduler(), () => "base");
        var msg = new SpeechMessage("m3", TimeProvider.System.GetTimestamp());
        queue.Enqueue("Un.", msg);
        await WaitUntil(() => synth.Calls.Count >= 1);
        queue.SetStyle(msg, "late", 1.5);
        queue.Enqueue("Deux.", msg);
        await WaitUntil(() => synth.Calls.Count >= 2);
        Assert.All(synth.Calls, c => Assert.Equal(("base", 1.0), (c.Voice, c.Speed)));
    }

    [Fact]
    public async Task A_synthesizer_without_speed_support_still_speaks()
    {
        var calls = new ConcurrentQueue<string?>();
        ISpeechSynthesizer plain = new PlainSynth(calls);
        await plain.SynthesizeAsync("Salut.", "v", 1.08, default);
        Assert.Equal(["v"], calls);
    }

    private sealed class PlainSynth(ConcurrentQueue<string?> calls) : ISpeechSynthesizer
    {
        public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct)
        {
            calls.Enqueue(voice);
            return Task.FromResult<float[]>([]);
        }
    }
}

public class EmotionLibraryTests
{
    private static ConversationLibrary New() => new(null, new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero)));

    private static SavedEntry Exchange(string question) => new() { Kind = SavedEntry.ExchangeKind, Question = question, Answer = "ok" };

    [Fact]
    public void The_emotion_of_a_new_conversation_is_kept_until_its_first_entry_and_after()
    {
        var lib = New();
        var id = lib.Current.Id;
        Assert.Null(lib.EmotionOf(id));
        var ask = lib.BeginQuestion(true);
        Assert.True(lib.SetEmotion(id, ConversationEmotion.Joyeux));
        Assert.Equal(ConversationEmotion.Joyeux, lib.EmotionOf(id));
        lib.AddEntry(ask, Exchange("Bonne nouvelle !"), null, false);
        lib.EndQuestion(ask);
        Assert.Equal(ConversationEmotion.Joyeux, lib.Find(id)!.Emotion);
        Assert.Equal(ConversationEmotion.Joyeux, lib.EmotionOf(id));
    }

    [Fact]
    public void Setting_the_same_emotion_again_changes_nothing()
    {
        var lib = New();
        var id = lib.Current.Id;
        Assert.True(lib.SetEmotion(id, ConversationEmotion.Calme));
        Assert.False(lib.SetEmotion(id, ConversationEmotion.Calme));
        Assert.True(lib.SetEmotion(id, ConversationEmotion.Compatissant));
        Assert.Equal(ConversationEmotion.Compatissant, lib.EmotionOf(id));
    }

    [Fact]
    public void The_emotion_changes_in_a_saved_conversation_and_survives_reopening_it()
    {
        var lib = New();
        var first = lib.Current.Id;
        var ask = lib.BeginQuestion(true);
        lib.SetEmotion(first, ConversationEmotion.Joyeux);
        lib.AddEntry(ask, Exchange("Salut !"), null, false);
        lib.EndQuestion(ask);
        lib.StartNew();
        Assert.Null(lib.EmotionOf(lib.Current.Id)); // a new conversation starts with none
        Assert.True(lib.SetEmotion(first, ConversationEmotion.Compatissant)); // tone changed in the saved one
        Assert.True(lib.Open(first));
        Assert.Equal(ConversationEmotion.Compatissant, lib.EmotionOf(lib.Current.Id));
    }

    [Fact]
    public void An_unknown_conversation_takes_no_emotion()
    {
        var lib = New();
        Assert.False(lib.SetEmotion("nope", ConversationEmotion.Joyeux));
        Assert.Null(lib.EmotionOf("nope"));
    }

    [Fact]
    public void A_saved_conversation_without_emotion_loads_without_one()
    {
        var json = System.Text.Json.JsonSerializer.Deserialize<SavedConversation>("""{"id":"x","entries":[],"turns":[]}""", new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Null(json!.Emotion);
    }
}

/// <summary>The marker, the prompts and the events of an answer with « Émotion de la voix ».</summary>
public class EmotionPipelineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private sealed class Router(string[] gemma, string[]? relay = null)
    {
        public List<FakeRequest> Gemma { get; } = [];
        public List<FakeRequest> Relay { get; } = [];

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this) return Task.FromResult(Route(req));
        });

        private HttpResponseMessage Route(FakeRequest req)
        {
            if (!req.IsStream) return Completion("NON");
            if (req.Model == "big")
            {
                Relay.Add(req);
                return Stream(new ScriptedStream(Sse(relay ?? ["La suite."])));
            }
            Gemma.Add(req);
            return Stream(new ScriptedStream(Sse(gemma)));
        }
    }

    private static AppSettings Settings() => AppSettings.FromValues(new Dictionary<string, string>
    {
        ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search",
    });

    private static async Task<List<PipelineEvent>> Run(Router r, AnswerRequest req)
    {
        var s = Settings();
        var http = new HttpClient(r.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(Now),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return events;
    }

    private static AnswerRequest Ask(EmotionContext? emotion, bool relay = false) =>
        new([], PipelineMode.Answer, Relay: relay, QuestionText: "J'ai eu ma promotion aujourd'hui !", Emotion: emotion);

    private static string Text(IEnumerable<PipelineEvent> events) => string.Concat(events.OfType<TextDelta>().Select(d => d.Text));

    [Fact]
    public async Task The_marker_chooses_the_emotion_before_any_text_and_is_never_shown()
    {
        var r = new Router(["[ton:joy", "eux] Super ", "nouvelle !"]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Neutre, false)));
        var chosen = events.OfType<EmotionChosen>().Single();
        Assert.Equal(ConversationEmotion.Joyeux, chosen.Emotion);
        Assert.True(events.IndexOf(chosen) < events.FindIndex(e => e is TextDelta));
        Assert.Equal("Super nouvelle !", Text(events).Trim());
        Assert.DoesNotContain("ton:", Text(events));
        Assert.Equal(ConversationEmotion.Joyeux, events.OfType<Completed>().Single().Stats.Emotion);
    }

    [Fact]
    public async Task The_answer_prompt_lists_the_tones_and_says_the_conversation_starts()
    {
        var r = new Router(["Bonjour."]);
        await Run(r, Ask(new EmotionContext(ConversationEmotion.Neutre, false)));
        var system = Assert.Single(r.Gemma).System!;
        Assert.Contains("[ton:joyeux]", system);
        Assert.Contains("début de la conversation", system);
    }

    [Fact]
    public async Task The_prompt_tunes_the_tone_to_the_persons_mood_and_to_the_answer()
    {
        var r = new Router(["[ton:compatissant] Je suis désolé."]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Joyeux, true)));
        var system = Assert.Single(r.Gemma).System!;
        Assert.Contains("how the person seems to feel", system);
        Assert.Contains("what your answer says", system);
        Assert.Contains("so far: joyeux", system);
        Assert.Equal(ConversationEmotion.Compatissant, events.OfType<EmotionChosen>().Single().Emotion); // each answer may change it
    }

    [Fact]
    public async Task A_conversation_that_has_an_emotion_tells_the_model_to_keep_it_when_nothing_calls_for_a_change()
    {
        var r = new Router(["[ton:calme] Voilà."]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Calme, true)));
        var system = Assert.Single(r.Gemma).System!;
        Assert.Contains("so far: calme", system);
        Assert.DoesNotContain("début de la conversation", system);
        Assert.Equal(ConversationEmotion.Calme, events.OfType<EmotionChosen>().Single().Emotion);
    }

    [Fact]
    public async Task Without_a_marker_the_conversations_emotion_is_kept_and_text_is_not_delayed()
    {
        var r = new Router(["Une réponse ", "sans marqueur."]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Compatissant, true)));
        Assert.Equal(ConversationEmotion.Compatissant, events.OfType<EmotionChosen>().Single().Emotion);
        Assert.Equal("Une réponse sans marqueur.", Text(events));
    }

    [Fact]
    public async Task A_new_conversation_without_a_marker_is_neutre()
    {
        var r = new Router(["Bonjour !"]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Neutre, false)));
        Assert.Equal(ConversationEmotion.Neutre, events.OfType<EmotionChosen>().Single().Emotion);
    }

    [Fact]
    public async Task Without_the_option_nothing_is_asked_and_no_emotion_is_sent()
    {
        var r = new Router(["Salut."]);
        var events = await Run(r, Ask(null));
        Assert.Empty(events.OfType<EmotionChosen>());
        Assert.DoesNotContain("[ton:", Assert.Single(r.Gemma).System!);
        Assert.Null(events.OfType<Completed>().Single().Stats.Emotion);
    }

    [Fact]
    public async Task In_relay_mode_the_opener_chooses_and_the_continuation_only_gets_the_tone()
    {
        var r = new Router(["[ton:enthousiaste] Quelle bonne nouvelle !"], ["Raconte-moi tout."]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Calme, true), relay: true));
        Assert.Contains("[ton:enthousiaste]", Assert.Single(r.Gemma).System!);
        var continuation = Assert.Single(r.Relay).System!;
        Assert.Contains("The conversation's tone is calme", continuation);
        Assert.DoesNotContain("[ton:", continuation);
        Assert.Equal(ConversationEmotion.Enthousiaste, events.OfType<EmotionChosen>().Single().Emotion);
        Assert.DoesNotContain("ton:", Text(events));
        Assert.Contains("Raconte-moi tout.", Text(events));
    }

    [Fact]
    public async Task A_marker_the_continuation_writes_anyway_never_reaches_the_screen()
    {
        var r = new Router(["Alors."], ["[ton:serieux] Voici la suite."]);
        var events = await Run(r, Ask(new EmotionContext(ConversationEmotion.Calme, true), relay: true));
        Assert.DoesNotContain("ton:", Text(events));
        Assert.Contains("Voici la suite.", Text(events));
        Assert.Single(events.OfType<EmotionChosen>());
    }

    [Fact]
    public void The_emotion_shows_in_the_stats()
    {
        var stats = new AnswerStats { Mode = PipelineMode.Answer, Emotion = ConversationEmotion.Serieux };
        var chip = StatsPresenter.Build(new MessageStats(Server: stats)).SelectMany(g => g.Chips).Single(c => c.Label == "Émotion");
        Assert.Equal("sérieux", chip.Value);
        var none = StatsPresenter.Build(new MessageStats(Server: new AnswerStats { Mode = PipelineMode.Answer }));
        Assert.DoesNotContain(none.SelectMany(g => g.Chips), c => c.Label == "Émotion");
    }
}
