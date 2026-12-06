using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Speaker recognition in the answer: when it runs, the events, and the name in each request.</summary>
public class SpeakerPipelineTests
{
    private const string Question = "Quelle est la capitale du Canada ?";
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 15, 0, 0, TimeSpan.Zero);

    /// <summary>Two seconds of speech: long enough to be identified.</summary>
    private static readonly byte[] Speech = SpeakerFixtures.Wav(SpeakerFixtures.Tone(2));
    /// <summary>Too short to read as a voice: decodes to nothing.</summary>
    private static readonly byte[] Short = [1, 2, 3, 4];

    private const string GreetMark = "Address them by their first name";
    private const string ContextMark = "Don't use their name";

    private sealed class Router
    {
        public string Transcript { get; set; } = Question;
        public string Decision { get; set; } = "NON";
        public List<FakeRequest> Lines { get; } = [];
        public List<FakeRequest> Gemma { get; } = [];
        public List<FakeRequest> Relay { get; } = [];

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this) return Task.FromResult(Route(req));
        });

        private HttpResponseMessage Route(FakeRequest req)
        {
            if (req.Uri.AbsolutePath.EndsWith("/search/web-search"))
                return Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"Météo\",\"url\":\"https://a.ex/\",\"snippet\":\"Neige.\"}]}");
            if (!req.IsStream && req.HasAudio) return Completion(Transcript);
            if (!req.IsStream)
            {
                Lines.Add(req);
                return Completion(req.System == DefaultPrompts.SearchReply ? "AUTRE" : Decision);
            }
            if (req.Model == "big")
            {
                Relay.Add(req);
                return Stream(new ScriptedStream(Sse(["Ottawa."])));
            }
            Gemma.Add(req);
            return Stream(new ScriptedStream(Sse(["Bonjour, voici une réponse."])));
        }
    }

    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search" };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    /// <summary>An identifier over a fake model whose voice print is <paramref name="voice"/>, with François
    /// (1,0,0) and Marie (0,1,0) enrolled.</summary>
    private static (SpeakerIdentifier Identifier, FakeEmbedder Fake, TempDir Dir) Identifier(float[]? voice = null)
    {
        var dir = new TempDir();
        var fake = new FakeEmbedder { Vector = _ => voice ?? [0, 1, 0] };
        var store = new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3);
        store.Add("François", [1, 0, 0]);
        store.Add("Marie", [0, 1, 0]);
        return (new SpeakerIdentifier(fake, store, 0.5, 1000), fake, dir);
    }

    /// <summary>Runs one answer. The identification is given room to finish (5 s) instead of the production 50 ms:
    /// the race is against a wall clock, and on a loaded machine a task that costs 1 ms of CPU can still lose it.
    /// The test that studies losing the race passes <see cref="AnswerPipeline.SpeakerGrace"/> as
    /// <paramref name="grace"/>.</summary>
    private static async Task<List<PipelineEvent>> Run(Router r, AnswerRequest req, SpeakerIdentifier? speakers,
        AppSettings? settings = null, TimeSpan? grace = null)
    {
        var s = settings ?? Settings();
        var http = new HttpClient(r.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(Now),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), speakers, reactivity: Reactif.Qualite,
            speakerGrace: grace ?? TimeSpan.FromSeconds(5));
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return events;
    }

    private static AnswerRequest Ask(byte[]? wav = null, bool relay = false, bool webSearch = false, bool recognize = true,
        string? previous = null, PendingSearch? pending = null, PipelineMode mode = PipelineMode.Answer) =>
        new(wav ?? Speech, mode, Relay: relay, WebSearch: webSearch, Pending: pending, RecognizeSpeakers: recognize, PreviousSpeakerId: previous);

    private static AnswerStats StatsOf(List<PipelineEvent> events) => events.OfType<Completed>().Single().Stats;

    // ---- 3.1: when it runs, and the events

    [Fact]
    public async Task Speaker_event_follows_the_question_and_stats_carry_the_result()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var events = await Run(new Router(), Ask(), id);

        var types = events.Select(e => e.GetType()).ToList();
        Assert.True(types.IndexOf(typeof(SpeakerIdentified)) == types.IndexOf(typeof(QuestionReady)) + 1);
        var speaker = events.OfType<SpeakerIdentified>().Single().Result;
        Assert.Equal("Marie", speaker.Name);
        Assert.Equal(1.0, speaker.Score!.Value, 3);
        Assert.Same(speaker, StatsOf(events).Speaker);
    }

    [Fact]
    public async Task Slow_identification_gives_an_unknown_speaker_without_delaying_the_answer()
    {
        var (id, fake, dir) = Identifier();
        using var _d = dir;
        // Far longer than any answer the fake pipeline can take: the point is that the answer does not
        // wait for it. At 600 ms the margin disappeared on a loaded CI runner, where the answer itself
        // took 623 ms and the test failed on its own stopwatch.
        fake.Delay = TimeSpan.FromSeconds(3);
        var router = new Router();
        var clock = Stopwatch.StartNew();
        // This test is about losing the race, so it keeps the production grace rather than the harness's room.
        var events = await Run(router, Ask(), id, grace: AnswerPipeline.SpeakerGrace);
        clock.Stop();

        // Roomy enough for a slow runner, still far below the 3 s the identification needs.
        Assert.True(clock.ElapsedMilliseconds < 1_500, $"the answer waited {clock.ElapsedMilliseconds} ms");
        var speaker = events.OfType<SpeakerIdentified>().Single().Result;
        Assert.False(speaker.Known);
        Assert.Equal("timeout", speaker.Error);
        Assert.DoesNotContain("Marie", router.Gemma.Single().System);
        Assert.Contains("voici une réponse", string.Concat(events.OfType<TextDelta>().Select(t => t.Text)));
        Assert.Single(router.Gemma);
    }

    [Fact]
    public async Task Failing_embedder_gives_an_unknown_speaker_with_the_error_and_the_answer_goes_on()
    {
        var (id, fake, dir) = Identifier();
        using var _d = dir;
        fake.Throw = new InvalidOperationException("onnx exploded");
        var router = new Router();
        var events = await Run(router, Ask(), id);

        var speaker = StatsOf(events).Speaker!;
        Assert.False(speaker.Known);
        Assert.Equal("onnx exploded", speaker.Error);
        Assert.NotEmpty(events.OfType<TextDelta>());
        Assert.DoesNotContain("The person speaking", router.Gemma.Single().System);
    }

    [Fact]
    public async Task Unavailable_model_is_reported_and_the_answer_goes_on()
    {
        var router = new Router();
        var unavailable = new SpeakerIdentifier(null, null, 0.5, 1000, unavailable: "modèle introuvable");
        var events = await Run(router, Ask(), unavailable);
        Assert.Equal("modèle introuvable", StatsOf(events).Speaker!.Error);
        Assert.NotEmpty(events.OfType<TextDelta>());
    }

    [Fact]
    public async Task Short_recording_is_not_identified_and_is_reported_as_short()
    {
        var (id, fake, dir) = Identifier();
        using var _d = dir;
        var events = await Run(new Router(), Ask(Short), id);
        Assert.Equal("short", StatsOf(events).Speaker!.Skipped);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task No_recognition_in_transcribe_mode_with_the_option_off_or_without_profiles()
    {
        var (id, fake, dir) = Identifier();
        using var _d = dir;
        foreach (var req in new[] { Ask(mode: PipelineMode.Transcribe), Ask(recognize: false) })
        {
            var events = await Run(new Router(), req, id);
            Assert.Empty(events.OfType<SpeakerIdentified>());
            Assert.Null(StatsOf(events).Speaker);
        }
        Assert.Equal(0, fake.Calls);

        using var emptyDir = new TempDir();
        var emptyFake = new FakeEmbedder();
        var noProfiles = new SpeakerIdentifier(emptyFake, new SpeakerProfileStore(emptyDir.File("s.json"), "m.onnx", 3), 0.5, 1000);
        var none = await Run(new Router(), Ask(), noProfiles);
        Assert.Empty(none.OfType<SpeakerIdentified>());
        Assert.Equal(0, emptyFake.Calls);
    }

    [Fact]
    public async Task No_identifier_means_no_recognition()
    {
        var events = await Run(new Router(), Ask(), speakers: null);
        Assert.Empty(events.OfType<SpeakerIdentified>());
        Assert.Null(StatsOf(events).Speaker);
    }

    // ---- 3.2: the name in the requests

    [Fact]
    public async Task Direct_answer_greets_a_new_speaker_and_only_gives_context_to_the_same_one()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var first = new Router();
        await Run(first, Ask(previous: null), id);
        var system = first.Gemma.Single().System!;
        Assert.Contains(GreetMark, system);
        Assert.Contains("named Marie", system);
        Assert.DoesNotContain(ContextMark, system);

        var again = new Router();
        await Run(again, Ask(previous: StatsId(id, "Marie")), id);
        system = again.Gemma.Single().System!;
        Assert.Contains(ContextMark, system);
        Assert.Contains("named Marie", system);
        Assert.DoesNotContain(GreetMark, system);

        var changed = new Router();
        await Run(changed, Ask(previous: StatsId(id, "François")), id); // François spoke last, Marie now
        Assert.Contains(GreetMark, changed.Gemma.Single().System);
    }

    private static string StatsId(SpeakerIdentifier id, string name) => id.Store!.Profiles.Single(p => p.Name == name).Id;

    [Fact]
    public async Task Relay_opener_greets_and_the_continuation_only_gets_context()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var router = new Router();
        await Run(router, Ask(relay: true), id);

        var opener = router.Gemma.Single().System!;
        Assert.Contains(GreetMark, opener);
        Assert.Contains("named Marie", opener);
        var continuation = router.Relay.Single().System!;
        Assert.Contains(ContextMark, continuation);
        Assert.Contains("named Marie", continuation);
        Assert.DoesNotContain(GreetMark, continuation);
    }

    [Fact]
    public async Task Name_comes_after_the_expressive_prompt()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var router = new Router();
        await Run(router, Ask() with { Expressive = true }, id);
        var system = router.Gemma.Single().System!;
        Assert.True(system.IndexOf("named Marie", StringComparison.Ordinal) > system.IndexOf("[laughter]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Answer_from_the_audio_gets_the_greeting_in_its_prompt()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var router = new Router();
        // Answering straight from the audio: the transcription runs in parallel and the answer does not wait for it.
        var settings = Settings(v => v["ANSWER_FROM_TEXT"] = "0");
        await Run(router, Ask(), id, settings);

        var audioAnswer = router.Gemma.Single();
        Assert.True(audioAnswer.HasAudio);
        Assert.Contains(GreetMark, audioAnswer.Body);
        Assert.Contains("named Marie", audioAnswer.Body);
    }

    [Fact]
    public async Task Search_decision_and_reply_classification_never_get_the_name()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var router = new Router { Decision = "météo Montréal 19 novembre 2026" };
        var events = await Run(router, Ask(relay: true, webSearch: true), id);
        Assert.Single(events.OfType<SearchProposed>());
        Assert.All(router.Lines, l => Assert.DoesNotContain("Marie", l.Body));

        // The reply goes through the classifier when the common words don't settle it.
        var reply = new Router { Transcript = "euh, bof, peut-être" };
        var pending = events.OfType<SearchProposed>().Single().Pending;
        await Run(reply, Ask(relay: true, webSearch: true, pending: pending), id);
        Assert.NotEmpty(reply.Lines);
        Assert.All(reply.Lines, l => Assert.DoesNotContain("Marie", l.Body));
    }

    [Fact]
    public async Task Without_a_known_speaker_the_requests_are_exactly_as_before()
    {
        var (id, _, dir) = Identifier(voice: [0, 0, 1]); // nobody at the threshold
        using var _d = dir;
        var withIdentifier = new Router();
        await Run(withIdentifier, Ask(relay: true), id);
        var without = new Router();
        await Run(without, Ask(recognize: false, relay: true), speakers: null);

        Assert.Equal(without.Gemma.Single().Body, withIdentifier.Gemma.Single().Body);
        Assert.Equal(without.Relay.Single().Body, withIdentifier.Relay.Single().Body);
    }

    // ---- 3.3: the speaker of a confirmed search

    [Fact]
    public async Task Short_yes_after_a_proposed_search_keeps_the_name_of_who_asked()
    {
        var (id, fake, dir) = Identifier();
        using var _d = dir;
        var proposal = new Router { Decision = "météo Montréal 19 novembre 2026" };
        var proposed = await Run(proposal, Ask(relay: true, webSearch: true), id);
        var pending = proposed.OfType<SearchProposed>().Single().Pending;
        Assert.Equal("Marie", pending.SpeakerName);
        Assert.Equal(StatsId(id, "Marie"), pending.SpeakerId);
        var callsBefore = fake.Calls;

        var yes = new Router { Transcript = "oui" };
        var events = await Run(yes, Ask(Short, relay: true, webSearch: true, pending: pending), id);

        Assert.Equal("short", StatsOf(events).Speaker!.Skipped);
        Assert.Equal(callsBefore, fake.Calls); // the « oui » was not run through the model
        var continuation = yes.Relay.Single();
        Assert.Contains("named Marie", continuation.System);
        Assert.Contains(ContextMark, continuation.System);
        Assert.DoesNotContain(GreetMark, continuation.System);
    }

    [Fact]
    public async Task Search_continuation_uses_the_current_speaker_when_the_yes_is_long_enough_to_identify()
    {
        var (id, fake, dir) = Identifier(voice: [1, 0, 0]); // François answers
        using var _d = dir;
        var pending = new PendingSearch("Quel temps fait-il ?", "météo", Now.AddMinutes(1), StatsId(id, "Marie"), "Marie");
        var yes = new Router { Transcript = "oui" };
        await Run(yes, Ask(relay: true, webSearch: true, pending: pending), id);
        Assert.Equal(1, fake.Calls);
        Assert.Contains("named François", yes.Relay.Single().System);
        Assert.DoesNotContain("named Marie", yes.Relay.Single().System);
    }

    [Fact]
    public async Task A_pending_search_without_a_speaker_adds_no_name()
    {
        var (id, _, dir) = Identifier(voice: [0, 0, 1]);
        using var _d = dir;
        var pending = new PendingSearch("Quel temps fait-il ?", "météo", Now.AddMinutes(1));
        var yes = new Router { Transcript = "oui" };
        await Run(yes, Ask(Short, relay: true, webSearch: true, pending: pending), id);
        Assert.DoesNotContain("The person speaking", yes.Relay.Single().System);
    }

    // ---- Per-person settings of a recognised voice

    private static readonly PersonalSettings NoRelay = new() { Relay = false, WebSearch = false };

    [Fact]
    public async Task A_recognised_voice_answers_with_its_own_relay_choice()
    {
        var (id, _, dir) = Identifier(); // Marie
        using var _d = dir;
        var router = new Router();
        var req = Ask(relay: true) with { SettingsFor = who => who == id.Store!.Profiles.Single(p => p.Name == "Marie").Id ? NoRelay : null };
        var events = await Run(router, req, id);
        Assert.False(StatsOf(events).Relay); // the request asked for relay; Marie turned it off
        Assert.Empty(router.Relay);
    }

    [Fact]
    public async Task A_recognised_voice_can_turn_relay_on_when_the_request_has_it_off()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var router = new Router();
        var req = Ask(relay: false) with { SettingsFor = _ => new PersonalSettings { Relay = true } };
        var events = await Run(router, req, id);
        Assert.True(StatsOf(events).Relay);
        Assert.NotEmpty(router.Relay);
    }

    [Fact]
    public async Task Without_a_callback_or_a_known_voice_the_requests_values_are_kept()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        Assert.True(StatsOf(await Run(new Router(), Ask(relay: true), id)).Relay); // no callback

        var (unknownVoice, _, dir2) = Identifier([0, 0, 1]); // nobody enrolled
        using var _d2 = dir2;
        var asked = new List<string>();
        var req = Ask(relay: true) with { SettingsFor = who => { asked.Add(who); return NoRelay; } };
        Assert.True(StatsOf(await Run(new Router(), req, unknownVoice)).Relay);
        Assert.Empty(asked);

        Assert.True(StatsOf(await Run(new Router(), Ask(relay: true) with { SettingsFor = _ => null }, id)).Relay); // no settings for them
    }

    [Fact]
    public async Task When_the_app_says_its_welcome_gemma_does_not_get_the_name()
    {
        var (id, _, dir) = Identifier(); // Marie
        using var _d = dir;
        var router = new Router();
        await Run(router, Ask() with { SpokenWelcome = true }, id);
        var system = router.Gemma.Single().System;
        Assert.DoesNotContain("Marie", system);
        Assert.DoesNotContain(GreetMark, system);

        var relay = new Router();
        await Run(relay, Ask(relay: true) with { SpokenWelcome = true }, id);
        Assert.DoesNotContain("Marie", relay.Gemma.Single().System); // the opener
        Assert.Contains("Marie", relay.Relay.Single().System); // the continuation keeps it as context
        Assert.DoesNotContain(GreetMark, relay.Relay.Single().System);

        var marie = id.Store!.Profiles.Single(p => p.Name == "Marie").Id;
        var again = new Router();
        await Run(again, Ask() with { SpokenWelcome = true, WelcomedSpeakerId = marie }, id); // already welcomed: the model greets
        Assert.Contains(GreetMark, again.Gemma.Single().System);
    }

    [Fact]
    public async Task Every_answer_prompt_tells_the_model_the_assistants_name()
    {
        var gemma = new Router();
        await Run(gemma, Ask(), null);
        Assert.Contains("Your name is Georges", gemma.Gemma.Single().System);

        var relay = new Router();
        await Run(relay, Ask(relay: true), null, Settings(v => v["ASSISTANT_NAME"] = "Albert"));
        Assert.Contains("Your name is Albert", relay.Gemma.Single().System); // the opener
        Assert.Contains("Your name is Albert", relay.Relay.Single().System); // the continuation
        Assert.DoesNotContain("Georges", relay.Relay.Single().System);

        var none = new Router();
        await Run(none, Ask(), null, Settings(v => v["ASSISTANT_IDENTITY_PROMPT"] = " "));
        Assert.DoesNotContain("Your name is", none.Gemma.Single().System);
    }

    [Fact]
    public async Task The_character_and_tu_or_vous_reach_the_opener_and_the_continuation()
    {
        var tu = new Router();
        await Run(tu, Ask(relay: true), null, Settings(v => v["ASSISTANT_CHARACTER_PROMPT"] = "Tu es {nom}, un pirate jovial."));
        foreach (var system in new[] { tu.Gemma.Single().System, tu.Relay.Single().System })
        {
            Assert.Contains("Tu es Georges, un pirate jovial.", system);
            Assert.Contains(DefaultPrompts.AddressTu, system);
        }

        var vous = new Router();
        await Run(vous, Ask(), null, Settings(v => { v["ASSISTANT_TUTOIEMENT"] = "false"; v["ASSISTANT_CHARACTER_PROMPT"] = ""; }));
        var gemma = vous.Gemma.Single().System;
        Assert.Contains(DefaultPrompts.AddressVous, gemma);
        Assert.DoesNotContain(DefaultPrompts.AddressTu, gemma);
        Assert.DoesNotContain(DefaultPrompts.AssistantCharacter, gemma);

        var d = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.True(d.AssistantTutoiement);
        Assert.Equal(DefaultPrompts.AssistantCharacter, d.AssistantCharacterPrompt);
        // The computer's own name, sex, character and tu / vous are Serveur settings now (each person chooses theirs in Assistant);
        // what the models are told about them stays in the Assistant view.
        Assert.Equal(SettingsCatalog.AssistantDefaults, SettingsCatalog.Find("ASSISTANT_NAME")!.Group);
        Assert.False(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("ASSISTANT_NAME")!.Group));
        Assert.True(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("ASSISTANT_IDENTITY_PROMPT")!.Group));
        Assert.True(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("WELCOME_TEXT")!.Group));
        Assert.False(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("LITELLM_MODEL")!.Group));
    }

    // ---- memory: what the assistant had just said, and questions about the user

    private static string Decoded(string? base64) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(base64!));

    [Fact]
    public async Task The_assistants_last_question_goes_to_the_memory_proxy_as_context()
    {
        var router = new Router();
        var history = new[] { new ConversationTurn("Je fais de la mécanique.", "Super ! Tu as des enfants ?") };
        await Run(router, Ask(relay: true) with { History = history }, null);
        foreach (var request in new[] { router.Gemma.Single(), router.Relay.Single() })
            Assert.Equal("Tu as des enfants ?", Decoded(request.Header(MemoryHeaders.Context)));
        Assert.Null(router.Relay.Single().Header(MemoryHeaders.Profile)); // an ordinary question
    }

    [Fact]
    public async Task The_last_answer_is_context_even_without_the_conversation_history()
    {
        var router = new Router();
        await Run(router, Ask() with { LastAnswer = "Bien sûr. Tu aimes le jardinage ?" }, null);
        Assert.Equal("Tu aimes le jardinage ?", Decoded(router.Gemma.Single().Header(MemoryHeaders.Context)));

        var none = new Router();
        await Run(none, Ask(), null);
        Assert.Null(none.Gemma.Single().Header(MemoryHeaders.Context)); // nothing said before
    }

    [Fact]
    public async Task A_relance_is_the_assistants_previous_turn_and_the_memory_context()
    {
        var router = new Router { Transcript = "Oui, très bien." };
        var relance = "Alors, ton imprimante 3D, elle tourne bien ?";
        var history = new[] { new ConversationTurn("Bonjour.", "Bonjour !") };
        await Run(router, Ask(relay: true) with { History = history, Preceding = relance, LastAnswer = "Autre chose." }, null);

        foreach (var request in new[] { router.Gemma.Single(), router.Relay.Single() })
        {
            Assert.Equal(relance, Decoded(request.Header(MemoryHeaders.Context))); // the relance wins over the last answer
            var roles = request.Json["messages"]!.AsArray().Select(m => (m!["role"]!.GetValue<string>(), m["content"]?.GetValue<string>())).ToList();
            var at = roles.FindIndex(r => r.Item2 == relance);
            Assert.True(at >= 2, "the relance is an assistant turn after the history");
            Assert.Equal(("assistant", relance), roles[at]);
            Assert.Equal(("user", Conversation.SilenceMarker), roles[at - 1]); // roles keep alternating
            Assert.Equal("user", roles[at + 1].Item1); // then the question
        }
    }

    [Theory]
    [InlineData("Qu'est-ce que tu sais de moi ?")]
    [InlineData("Quel genre de projet est-ce que j'aime ?")]
    public async Task A_question_about_the_user_asks_for_the_profile_and_how_to_answer_from_memory(string question)
    {
        var router = new Router { Transcript = question };
        await Run(router, Ask(relay: true), null);
        var relay = router.Relay.Single();
        Assert.Equal("1", relay.Header(MemoryHeaders.Profile));
        Assert.Contains("answer from the memories above", relay.System);
        Assert.Contains("don't know it yet", relay.System);
        // Gemma gets no memory from the proxy: its opener only leads in, and never says it doesn't know.
        var opener = router.Gemma.Single().System!;
        Assert.Contains(DefaultPrompts.AboutUserOpener, opener);
        Assert.DoesNotContain("answer from the memories above", opener);

        // Without the relay, Gemma answers alone: the memory prompt goes to it.
        var alone = new Router { Transcript = question };
        await Run(alone, Ask(), null);
        Assert.Contains("answer from the memories above", alone.Gemma.Single().System);
        Assert.DoesNotContain(DefaultPrompts.AboutUserOpener, alone.Gemma.Single().System);
    }

    [Fact]
    public async Task An_ordinary_question_asks_for_no_profile_and_adds_no_memory_prompt()
    {
        var router = new Router { Transcript = "Pourquoi le ciel est bleu ?" };
        await Run(router, Ask(relay: true), null);
        foreach (var request in new[] { router.Gemma.Single(), router.Relay.Single() })
        {
            Assert.Null(request.Header(MemoryHeaders.Profile));
            Assert.DoesNotContain("answer from the memories above", request.System);
            Assert.DoesNotContain(DefaultPrompts.AboutUserOpener, request.System);
        }
    }

    [Fact]
    public async Task An_empty_about_user_prompt_still_asks_for_the_profile_but_adds_nothing()
    {
        var router = new Router { Transcript = "Qu'est-ce que tu sais de moi ?" };
        await Run(router, Ask(), null, Settings(v => v["ABOUT_USER_PROMPT"] = " "));
        var request = router.Gemma.Single();
        Assert.Equal("1", request.Header(MemoryHeaders.Profile));
        Assert.DoesNotContain("answer from the memories above", request.System);
    }

    [Fact]
    public void The_about_user_prompt_is_a_setting_with_a_default()
    {
        Assert.Equal(DefaultPrompts.AboutUser, AppSettings.FromValues(new Dictionary<string, string>()).AboutUserPrompt);
        Assert.Equal("Autre", AppSettings.FromValues(new Dictionary<string, string> { ["ABOUT_USER_PROMPT"] = "Autre" }).AboutUserPrompt);
        Assert.NotNull(SettingsCatalog.Find("ABOUT_USER_PROMPT"));
        Assert.True(SettingsCatalog.Find("ABOUT_USER_PROMPT")!.Help.Length >= 20);
    }

    // ---- Per-person assistant identity (add-voice-onboarding)

    private static Persona Lea(AppSettings s) => Persona.Of(new PersonalSettings
    {
        AssistantName = "Léa", AssistantSex = "femme", AssistantCharacter = "Tu es {nom}, enjouée.", AssistantTutoiement = false,
        Sex = "femme", About = "Infirmière à Lévis.",
    }, s, "Marie", Now.AddDays(-70));

    [Fact]
    public async Task A_recognised_voice_is_answered_by_its_own_assistant_in_the_opener_and_the_continuation()
    {
        var (id, _, dir) = Identifier(); // Marie
        using var _d = dir;
        var settings = Settings();
        var router = new Router();
        var req = Ask(relay: true) with { PersonaFor = who => who == id.Store!.Profiles.Single(p => p.Name == "Marie").Id ? Lea(settings) : null };
        await Run(router, req, id, settings);
        foreach (var system in new[] { router.Gemma.Single().System, router.Relay.Single().System })
        {
            Assert.Contains("Your name is Léa", system);
            Assert.DoesNotContain("Georges", system);
            Assert.Contains("Tu es Léa, enjouée.", system);
            Assert.Contains(DefaultPrompts.AddressVous, system);
            Assert.Contains("You are une femme", system);
        }
    }

    [Fact]
    public async Task What_is_known_of_the_person_reaches_the_continuation_and_the_opener()
    {
        var (id, _, dir) = Identifier();
        using var _d = dir;
        var settings = Settings();
        var router = new Router();
        var req = Ask(relay: true) with { PersonaFor = _ => Lea(settings) };
        await Run(router, req, id, settings);
        foreach (var system in new[] { router.Gemma.Single().System, router.Relay.Single().System })
        {
            Assert.Contains("Infirmière à Lévis.", system);
            Assert.Contains("Marie is une femme", system);
            Assert.Contains("at Marie's service since", system);
            Assert.Contains("environ 2 mois", system);
        }
    }

    [Fact]
    public async Task Another_person_keeps_the_computers_identity_and_not_marie_s_card()
    {
        var (id, _, dir) = Identifier(voice: [1, 0, 0]); // François
        using var _d = dir;
        var settings = Settings();
        var router = new Router();
        var marieId = id.Store!.Profiles.Single(p => p.Name == "Marie").Id;
        var req = Ask(relay: true) with { PersonaFor = who => who == marieId ? Lea(settings) : null };
        await Run(router, req, id, settings);
        var system = router.Relay.Single().System;
        Assert.Contains("Your name is Georges", system);
        Assert.DoesNotContain("Léa", system);
        Assert.DoesNotContain("Infirmière", system);
    }

    [Fact]
    public async Task A_text_question_uses_the_active_profiles_identity_and_card()
    {
        var settings = Settings();
        var router = new Router();
        var req = new AnswerRequest([], PipelineMode.Answer, Relay: true, QuestionText: "Tu es contente ?", Person: Lea(settings));
        await Run(router, req, null, settings);
        var system = router.Relay.Single().System;
        Assert.Contains("Your name is Léa", system);
        Assert.Contains("Infirmière à Lévis.", system);
        Assert.Contains(DefaultPrompts.AddressVous, system);
    }

    [Fact]
    public async Task Gemma_gets_nothing_about_a_person_the_app_welcomed_itself_but_the_continuation_does()
    {
        var (id, _, dir) = Identifier(); // Marie, not welcomed yet: the app welcomes her
        using var _d = dir;
        var settings = Settings();
        var router = new Router();
        var req = Ask(relay: true) with { SpokenWelcome = true, PersonaFor = _ => Lea(settings) };
        await Run(router, req, id, settings);
        var opener = router.Gemma.Single().System;
        Assert.Contains("Your name is Léa", opener); // who the assistant is, always
        Assert.DoesNotContain("Marie", opener);
        Assert.DoesNotContain("Infirmière", opener);
        Assert.Contains("Infirmière à Lévis.", router.Relay.Single().System);
    }

    [Fact]
    public async Task Nobody_recognised_gives_the_computers_identity_and_no_card()
    {
        var router = new Router();
        await Run(router, Ask(relay: true, recognize: false), null);
        var system = router.Relay.Single().System;
        Assert.Contains("Your name is Georges", system);
        Assert.Contains("You are un homme", system);
        Assert.DoesNotContain("service since", system);
        Assert.DoesNotContain("said about themselves", system);
    }

    [Fact]
    public async Task The_persons_identity_reaches_the_search_continuation()
    {
        var (id, _, dir) = Identifier(voice: [0, 0, 1]); // a « oui » is too short to be identified
        using var _d = dir;
        var settings = Settings();
        var pending = new PendingSearch("Quel temps fait-il ?", "météo", Now.AddMinutes(1));
        var yes = new Router { Transcript = "oui" };
        var req = Ask(Short, relay: true, webSearch: true, pending: pending) with { Person = Lea(settings) };
        await Run(yes, req, id, settings);
        var system = yes.Relay.Single().System;
        Assert.Contains("Your name is Léa", system);
        Assert.Contains("Infirmière à Lévis.", system);
    }

    // ---- memory per person speaking (X-Mem0-Speaker)

    [Fact]
    public async Task A_recognised_voice_names_its_own_memory_even_when_another_profile_is_active()
    {
        var (id, _, dir) = Identifier(); // Marie speaks
        using var _d = dir;
        var settings = Settings();
        var router = new Router();
        var events = await Run(router, Ask(relay: true) with { Person = Lea(settings) with { Id = "lea01" } }, id, settings);
        var marie = StatsId(id, "Marie");
        foreach (var request in new[] { router.Gemma.Single(), router.Relay.Single() })
            Assert.Equal(marie, request.Header(MemoryHeaders.Speaker));
        Assert.Equal(marie, StatsOf(events).MemorySpeaker);
    }

    [Fact]
    public async Task Without_recognition_the_active_profile_names_the_memory()
    {
        var settings = Settings();
        var router = new Router();
        var events = await Run(router, Ask(relay: true, recognize: false) with { Person = Lea(settings) with { Id = "lea01" } }, null, settings);
        Assert.Equal("lea01", router.Relay.Single().Header(MemoryHeaders.Speaker));
        Assert.Equal("lea01", StatsOf(events).MemorySpeaker);
    }

    [Fact]
    public async Task A_yes_to_a_search_keeps_the_memory_of_who_asked()
    {
        var (id, _, dir) = Identifier(voice: [0, 0, 1]); // a « oui » is too short to be identified
        using var _d = dir;
        var settings = Settings();
        var marie = StatsId(id, "Marie");
        var pending = new PendingSearch("Quel temps fait-il ?", "météo", Now.AddMinutes(1), marie, "Marie");
        var yes = new Router { Transcript = "oui" };
        await Run(yes, Ask(Short, relay: true, webSearch: true, pending: pending) with { Person = Lea(settings) with { Id = "lea01" } }, id, settings);
        Assert.Equal(marie, yes.Relay.Single().Header(MemoryHeaders.Speaker));
    }

    [Fact]
    public async Task An_unrecognised_voice_goes_to_the_shared_guest_memory_whoever_is_active()
    {
        var (id, _, dir) = Identifier(voice: [0, 0, 1]); // a voice that matches nobody
        using var _d = dir;
        var settings = Settings();
        var router = new Router();
        var events = await Run(router, Ask(relay: true) with { Person = Lea(settings) with { Id = "lea01" } }, id, settings);
        Assert.Equal(MemoryHeaders.GuestSpeaker, router.Relay.Single().Header(MemoryHeaders.Speaker));
        Assert.Equal("guest", StatsOf(events).MemorySpeaker);
    }

    [Fact]
    public async Task A_voice_too_short_to_judge_keeps_the_active_profiles_memory()
    {
        var (id, _, dir) = Identifier(voice: [0, 0, 1]);
        using var _d = dir;
        var settings = Settings();
        var router = new Router { Transcript = "Et demain ?" };
        await Run(router, Ask(Short, relay: true) with { Person = Lea(settings) with { Id = "lea01" } }, id, settings);
        Assert.Equal("lea01", router.Relay.Single().Header(MemoryHeaders.Speaker));
    }

    [Fact]
    public async Task The_guest_persona_names_the_shared_guest_memory()
    {
        var settings = Settings();
        var router = new Router();
        await Run(router, Ask(relay: true, recognize: false) with { Person = Persona.Guest(settings) with { Id = MemoryHeaders.GuestSpeaker } }, null, settings);
        Assert.Equal("guest", router.Relay.Single().Header(MemoryHeaders.Speaker));
    }

    [Fact]
    public async Task The_guest_names_no_memory()
    {
        var router = new Router();
        var events = await Run(router, Ask(relay: true, recognize: false), null);
        foreach (var request in new[] { router.Gemma.Single(), router.Relay.Single() })
            Assert.Null(request.Header(MemoryHeaders.Speaker));
        Assert.Null(StatsOf(events).MemorySpeaker);
    }
}
