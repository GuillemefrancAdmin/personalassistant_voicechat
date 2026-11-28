using System.Net;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>A question given as text (local control point): no transcription, and every request after
/// it the same as for the same question transcribed.</summary>
public class TextQuestionPipelineTests
{
    private const string Question = "Quelle est la météo à Montréal ?";
    private static readonly byte[] Wav = [1, 2, 3, 4];
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 15, 0, 0, TimeSpan.Zero);
    private static readonly ConversationTurn[] Turns = [new("Bonjour.", "Bonjour !")];

    private sealed class Router(string transcript, string decision)
    {
        public List<FakeRequest> Transcriptions { get; } = [];
        /// <summary>Every request except the transcription, in order, as JSON text.</summary>
        public List<string> Others { get; } = [];

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this) return Task.FromResult(Route(req));
        });

        private HttpResponseMessage Route(FakeRequest req)
        {
            if (req.Uri.AbsolutePath.EndsWith("/search/web-search"))
            {
                Others.Add("search:" + req.Json.ToJsonString());
                return Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"Météo\",\"url\":\"https://a.ex/\",\"snippet\":\"Neige.\"}]}");
            }
            if (!req.IsStream && req.HasAudio)
            {
                Transcriptions.Add(req);
                return Completion(transcript);
            }
            Others.Add(req.Json.ToJsonString());
            if (!req.IsStream) return Completion(req.System == DefaultPrompts.SearchReply ? "OUI" : decision);
            return Stream(new ScriptedStream(Sse([req.Model == "big" ? "Il neige." : "Bonne question."])));
        }
    }

    private static AppSettings Settings(bool answerFromText = true) => AppSettings.FromValues(new Dictionary<string, string>
    {
        ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search",
        ["ANSWER_FROM_TEXT"] = answerFromText ? "1" : "0",
    });

    private static async Task<(Router Router, List<PipelineEvent> Events)> Run(
        AnswerRequest req, string transcript = Question, string decision = "NON", AppSettings? settings = null,
        SpeakerIdentifier? speakers = null)
    {
        var r = new Router(transcript, decision);
        var s = settings ?? Settings();
        var http = new HttpClient(r.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(Now),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), speakers, reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return (r, events);
    }

    private static AnswerRequest Spoken(bool relay, bool webSearch, PendingSearch? pending = null) =>
        new(Wav, PipelineMode.Answer, Relay: relay, WebSearch: webSearch, History: Turns, Pending: pending);

    private static AnswerRequest Typed(string question, bool relay, bool webSearch, PendingSearch? pending = null) =>
        new([], PipelineMode.Answer, Relay: relay, WebSearch: webSearch, History: Turns, Pending: pending, QuestionText: question);

    [Theory]
    [InlineData(false, false, "NON")] // direct answer
    [InlineData(true, false, "NON")] // relay
    [InlineData(true, true, "NON")] // relay, search decided against
    [InlineData(true, true, "météo Montréal 20 novembre 2026")] // relay, search proposed
    public async Task Requests_are_those_of_the_same_question_transcribed(bool relay, bool webSearch, string decision)
    {
        var (spoken, spokenEvents) = await Run(Spoken(relay, webSearch), decision: decision);
        var (typed, typedEvents) = await Run(Typed(Question, relay, webSearch), decision: decision);
        Assert.Single(spoken.Transcriptions);
        Assert.Empty(typed.Transcriptions);
        Assert.NotEmpty(typed.Others);
        Assert.Equal(spoken.Others, typed.Others);
        Assert.Equal(Question, typedEvents.OfType<QuestionReady>().Single().Text);
        Assert.Equal(spokenEvents.OfType<TextDelta>().Select(d => d.Text), typedEvents.OfType<TextDelta>().Select(d => d.Text));
        var stats = typedEvents.OfType<Completed>().Single().Stats;
        Assert.Equal("text", stats.AnswerFrom);
        Assert.Null(stats.QuestionMs);
    }

    [Fact]
    public async Task A_typed_yes_answers_a_pending_search_like_a_spoken_one()
    {
        var pending = new PendingSearch(Question, "météo Montréal", Now.AddMinutes(1));
        var (spoken, _) = await Run(Spoken(true, true, pending), transcript: "Oui.");
        var (typed, typedEvents) = await Run(Typed("Oui.", true, true, pending));
        Assert.Empty(typed.Transcriptions);
        Assert.Equal(spoken.Others, typed.Others);
        Assert.Contains(typed.Others, o => o.StartsWith("search:"));
        Assert.Equal("météo Montréal", typedEvents.OfType<SearchStarted>().Single().Query);
    }

    [Fact]
    public async Task Answered_from_the_text_even_when_answers_come_from_the_audio()
    {
        var (r, events) = await Run(Typed(Question, false, false), settings: Settings(answerFromText: false));
        Assert.Empty(r.Transcriptions);
        Assert.DoesNotContain(r.Others, o => o.Contains("input_audio"));
        Assert.Equal("text", events.OfType<Completed>().Single().Stats.AnswerFrom);
    }

    [Fact]
    public async Task No_speaker_recognition_for_a_typed_question()
    {
        var speakers = new SpeakerIdentifier(() => throw new InvalidOperationException("must not load"), 0.5, 1000);
        var (_, events) = await Run(Typed(Question, false, false) with { RecognizeSpeakers = true }, speakers: speakers);
        Assert.Empty(events.OfType<SpeakerIdentified>());
        Assert.Null(events.OfType<Completed>().Single().Stats.Speaker);
    }

    [Fact]
    public async Task Ignored_in_transcribe_mode()
    {
        var (r, _) = await Run(new AnswerRequest(Wav, PipelineMode.Transcribe, QuestionText: "ignoré"));
        Assert.Contains(r.Others, o => o.Contains("input_audio")); // the audio is transcribed as usual
    }
}
