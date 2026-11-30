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

    private static async Task<List<PipelineEvent>> Run(Router r, AnswerRequest req, SpeakerIdentifier? speakers, AppSettings? settings = null)
    {
        var s = settings ?? Settings();
        var http = new HttpClient(r.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(Now),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), speakers, reactivity: Reactif.Qualite);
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
        fake.Delay = TimeSpan.FromMilliseconds(600);
        var router = new Router();
        var clock = Stopwatch.StartNew();
        var events = await Run(router, Ask(), id);
        clock.Stop();

        Assert.True(clock.ElapsedMilliseconds < 450, $"the answer waited {clock.ElapsedMilliseconds} ms");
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
        Assert.True(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("ASSISTANT_NAME")!.Group));
        Assert.True(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("WELCOME_TEXT")!.Group));
        Assert.False(SettingsCatalog.IsAssistantGroup(SettingsCatalog.Find("LITELLM_MODEL")!.Group));
    }
}
