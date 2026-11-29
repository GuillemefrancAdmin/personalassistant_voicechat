using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Relay web search with voice confirmation (port of tests_py/test_relay_search_loop.py, revision 2).</summary>
public class WebSearchPipelineTests
{
    private const string Question = "Quelle est la météo à Montréal aujourd'hui ?";
    private const string Query = "météo Montréal 18 novembre 2026";
    private static readonly byte[] Wav = [1, 2, 3, 4];
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 15, 0, 0, TimeSpan.Zero);

    /// <summary>A fake LiteLLM that answers by request kind and records each kind.</summary>
    private sealed class FakeLiteLlm
    {
        public string Transcript { get; init; } = Question;
        public string Decision { get; init; } = "NON";
        public HttpStatusCode DecisionStatus { get; init; } = HttpStatusCode.OK;
        public string ReplyWord { get; init; } = "AUTRE";
        public HttpStatusCode ReplyStatus { get; init; } = HttpStatusCode.OK;
        public string[] Opener { get; init; } = ["Ah, la météo, bonne question."];
        public string[] Continuation { get; init; } = ["Il neige."];
        public HttpStatusCode SearchStatus { get; init; } = HttpStatusCode.OK;

        public List<FakeRequest> Decisions { get; } = [];
        public List<FakeRequest> Replies { get; } = [];
        public List<FakeRequest> Openers { get; } = [];
        public List<FakeRequest> Continuations { get; } = [];
        public List<FakeRequest> Searches { get; } = [];

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this) return Task.FromResult(Route(req));
        });

        private HttpResponseMessage Route(FakeRequest req)
        {
            if (req.Uri.AbsolutePath.EndsWith("/search/web-search", StringComparison.Ordinal))
            {
                Searches.Add(req);
                if (SearchStatus != HttpStatusCode.OK) return PlainText(SearchStatus, "search down");
                return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    results = new[]
                    {
                        new { title = "Météo Montréal", url = "https://www.meteomedia.com/montreal", snippet = "Neige légère, -3 °C." },
                        new { title = "Environnement Canada", url = "https://meteo.gc.ca/montreal", snippet = "Avertissement de neige." },
                    },
                }));
            }
            if (req.HasAudio) return Completion(Transcript);
            if (!req.IsStream)
            {
                if (req.System == DefaultPrompts.SearchReply)
                {
                    Replies.Add(req);
                    return ReplyStatus == HttpStatusCode.OK ? Completion(ReplyWord) : PlainText(ReplyStatus, "boom");
                }
                Decisions.Add(req);
                return DecisionStatus == HttpStatusCode.OK ? Completion(Decision) : PlainText(DecisionStatus, "boom");
            }
            if (req.Model == "big")
            {
                Continuations.Add(req);
                return Stream(new ScriptedStream(Sse(Continuation)));
            }
            Openers.Add(req);
            return Stream(new ScriptedStream(Sse(Opener)));
        }
    }

    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search",
            ["LITELLM_API_KEY"] = "sk-test",
        };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static async Task<List<PipelineEvent>> Run(
        FakeLiteLlm fake, AnswerRequest req, AppSettings? settings = null, FakeTimeProvider? time = null)
    {
        var s = settings ?? Settings();
        var http = new HttpClient(fake.Handler);
        var pipeline = new AnswerPipeline(
            new LiteLlmClient(http, s.LiteLlmBaseUrl, s.LiteLlmApiKey), s, time ?? new FakeTimeProvider(Now),
            new WebSearchClient(http, s.LiteLlmBaseUrl, s.LiteLlmApiKey, s.WebSearchTool, s.WebSearchMaxResults), reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return events;
    }

    private static AnswerRequest Ask(bool webSearch = true, bool relay = true, PendingSearch? pending = null) =>
        new(Wav, PipelineMode.Answer, Relay: relay, WebSearch: webSearch, Pending: pending);

    private static PendingSearch Pending(DateTimeOffset? expires = null) => new(Question, Query, expires ?? Now.AddMinutes(4));

    private static string Text(IEnumerable<PipelineEvent> events) => string.Concat(events.OfType<TextDelta>().Select(d => d.Text));
    private static AnswerStats Stats(IEnumerable<PipelineEvent> events) => events.OfType<Completed>().Single().Stats;

    [Fact]
    public async Task Option_off_offers_no_search()
    {
        var fake = new FakeLiteLlm { Decision = Query };
        var events = await Run(fake, Ask(webSearch: false));
        Assert.False(Stats(events).WebSearch);
        Assert.Empty(fake.Decisions);
        Assert.Empty(events.OfType<SearchProposed>());
        Assert.Null(fake.Continuations.Single().Json["tools"]);
    }

    [Fact]
    public async Task Empty_search_tool_offers_no_search()
    {
        var fake = new FakeLiteLlm { Decision = Query };
        var events = await Run(fake, Ask(), Settings(v => v["WEB_SEARCH_TOOL"] = ""));
        Assert.False(Stats(events).WebSearch);
        Assert.Empty(fake.Decisions);
    }

    [Fact]
    public async Task No_relay_no_search()
    {
        var fake = new FakeLiteLlm { Decision = Query };
        var events = await Run(fake, Ask(relay: false));
        Assert.False(Stats(events).WebSearch);
        Assert.Empty(fake.Decisions);
        Assert.Empty(fake.Continuations);
    }

    [Fact]
    public async Task Search_needed_asks_for_confirmation_and_stops()
    {
        var fake = new FakeLiteLlm
        {
            Decision = "« " + Query + " »",
            Opener = ["Je n'ai pas la météo sous la main.", " Voulez-vous que je cherche sur le web ?"],
        };
        var events = await Run(fake, Ask());

        var decision = Assert.Single(fake.Decisions).Json;
        var system = decision["messages"]![0]!["content"]!.GetValue<string>();
        Assert.DoesNotContain("{date}", system);
        Assert.Contains("Today is 18 novembre 2026.", system);
        Assert.Equal(Question, decision["messages"]![1]!["content"]!.GetValue<string>());
        Assert.Equal(0, decision["temperature"]!.GetValue<double>());
        Assert.Equal(40, decision["max_tokens"]!.GetValue<int>());
        Assert.False(decision["stream"]!.GetValue<bool>());

        Assert.StartsWith(DefaultPrompts.OpenerSearch, Assert.Single(fake.Openers).System);
        Assert.Empty(fake.Continuations);
        Assert.Empty(fake.Searches);

        var proposed = Assert.Single(events.OfType<SearchProposed>()).Pending;
        Assert.Equal(new PendingSearch(Question, Query, Now + AnswerPipeline.PendingSearchTtl), proposed);
        Assert.True(events.FindIndex(e => e is SearchProposed) > events.FindLastIndex(e => e is TextDelta));
        var s = Stats(events);
        Assert.True(s.WebSearch);
        Assert.Equal(Query, s.SearchPending);
        Assert.NotNull(s.SearchDecisionMs);
        Assert.Null(s.Continued);
    }

    [Fact]
    public async Task Confirmed_reply_runs_search_and_answers_original_question()
    {
        var fake = new FakeLiteLlm { Transcript = "Oui, vas-y.", Continuation = ["Il neige.", "[FIN]"] };
        var events = await Run(fake, Ask(pending: Pending()));

        Assert.Equal("Oui, vas-y.", Assert.IsType<QuestionReady>(events[0]).Text);
        Assert.Equal(Query, Assert.IsType<SearchStarted>(events[1]).Query);
        Assert.Equal("D'accord, je lance la recherche. ", Assert.IsType<TextDelta>(events[2]).Text);
        Assert.Equal("D'accord, je lance la recherche. Il neige.", Text(events)); // no double space
        Assert.Empty(fake.Replies); // « oui » recognised directly
        Assert.Empty(fake.Decisions);
        Assert.Empty(fake.Openers);

        var search = Assert.Single(fake.Searches);
        Assert.Equal("Bearer sk-test", search.Authorization);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($"{{\"query\":\"{Query}\",\"max_results\":5}}"), search.Json));

        var continuation = Assert.Single(fake.Continuations).Json;
        Assert.Null(continuation["tools"]);
        var messages = continuation["messages"]!.AsArray();
        var user = messages[1]!["content"]!.GetValue<string>();
        Assert.StartsWith(Question, user);
        Assert.EndsWith(DefaultPrompts.WebSearchHint, user);
        Assert.Equal("tool", messages[^1]!["role"]!.GetValue<string>());
        Assert.Contains("Neige légère", messages[^1]!["content"]!.GetValue<string>());

        var s = Stats(events);
        Assert.Equal(ConfirmReply.Yes, s.ConfirmReply);
        Assert.Equal([Query], s.SearchQueries);
        Assert.Equal([2], s.SearchResults);
        Assert.NotNull(s.SearchMs);
        Assert.Null(s.WebSearchError);
        Assert.True(s.Continued);
    }

    [Fact]
    public async Task Continuation_after_search_matches_the_python_payload()
    {
        var fake = new FakeLiteLlm { Transcript = "Oui." };
        await Run(fake, Ask(pending: Pending()));
        var s = Settings();
        var opener = "D'accord, je lance la recherche. ";
        var identity = s.AssistantIdentityPrompt.Replace("{nom}", "Georges");
        var system = $"{s.AnswerTextPrompt} {identity} {s.ContinuePrompt} {s.WebSearchPrompt} Nous sommes le mercredi 18 novembre 2026. " +
                     $"L'introduction déjà dite à voix haute est : « {opener} » Écris seulement la suite.";
        var toolResult = "Résultats de recherche pour « " + Query + " » :\n" +
                         "- Météo Montréal — Neige légère, -3 °C. [meteomedia.com]\n" +
                         "- Environnement Canada — Avertissement de neige. [meteo.gc.ca]";
        var expected = new JsonObject
        {
            ["model"] = "big",
            ["stream"] = true,
            ["max_tokens"] = 3000,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = Question + DefaultPrompts.WebSearchHint },
                new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JsonArray(new JsonObject
                    {
                        ["id"] = "call_0",
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = "web_search", ["arguments"] = "{\"query\": \"" + Query + "\"}" },
                    }),
                },
                new JsonObject { ["role"] = "tool", ["tool_call_id"] = "call_0", ["content"] = toolResult }),
            ["reasoning_effort"] = "low",
        };
        var actual = fake.Continuations.Single().Json;
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());
    }

    [Fact]
    public async Task Declined_reply_says_ok_and_stops()
    {
        var fake = new FakeLiteLlm { Transcript = "Non merci." };
        var events = await Run(fake, Ask(pending: Pending()));
        Assert.Equal("D'accord. ", Text(events));
        Assert.Empty(fake.Continuations);
        Assert.Empty(fake.Searches);
        Assert.Empty(fake.Openers);
        Assert.Empty(events.OfType<SearchProposed>());
        Assert.Equal(ConfirmReply.No, Stats(events).ConfirmReply);
    }

    [Fact]
    public async Task Other_reply_is_handled_as_a_new_question()
    {
        var fake = new FakeLiteLlm { Transcript = "Pourquoi le ciel est bleu ?", ReplyWord = "AUTRE", Decision = "NON" };
        var events = await Run(fake, Ask(pending: Pending()));
        Assert.Single(fake.Replies);
        Assert.Equal(5, fake.Replies[0].Json["max_tokens"]!.GetValue<int>());
        Assert.Single(fake.Decisions);
        Assert.StartsWith(DefaultPrompts.Opener, Assert.Single(fake.Openers).System);
        var continuation = Assert.Single(fake.Continuations).Json;
        Assert.Null(continuation["tools"]);
        Assert.Equal("Pourquoi le ciel est bleu ?", continuation["messages"]![1]!["content"]!.GetValue<string>());
        Assert.Empty(fake.Searches);
        Assert.Equal(ConfirmReply.Other, Stats(events).ConfirmReply);
        Assert.Contains("Il neige.", Text(events));
    }

    [Fact]
    public async Task Expired_proposal_is_ignored()
    {
        var fake = new FakeLiteLlm { Transcript = "Oui." };
        var events = await Run(fake, Ask(pending: Pending(Now.AddSeconds(-1))));
        Assert.Null(Stats(events).ConfirmReply);
        Assert.DoesNotContain("je lance la recherche", Text(events));
        Assert.StartsWith(DefaultPrompts.Opener, Assert.Single(fake.Openers).System);
        Assert.Empty(fake.Searches);
    }

    [Fact]
    public async Task Proposal_ignored_when_search_is_off()
    {
        var fake = new FakeLiteLlm { Transcript = "Oui." };
        var events = await Run(fake, Ask(webSearch: false, pending: Pending()));
        Assert.Null(Stats(events).ConfirmReply);
        Assert.Empty(fake.Searches);
    }

    [Fact]
    public async Task No_search_decision_keeps_normal_opener()
    {
        var fake = new FakeLiteLlm { Transcript = "Comment volent les avions ?", Decision = "NON." };
        var events = await Run(fake, Ask());
        Assert.StartsWith(DefaultPrompts.Opener, Assert.Single(fake.Openers).System);
        Assert.Null(fake.Continuations.Single().Json["tools"]);
        Assert.Empty(events.OfType<SearchProposed>());
        var s = Stats(events);
        Assert.Null(s.SearchPending);
        Assert.NotNull(s.SearchDecisionMs);
    }

    [Fact]
    public async Task Decision_error_falls_back_to_normal_flow()
    {
        var fake = new FakeLiteLlm { DecisionStatus = HttpStatusCode.InternalServerError };
        var events = await Run(fake, Ask());
        Assert.StartsWith("decision failed", Stats(events).WebSearchError);
        Assert.StartsWith(DefaultPrompts.Opener, Assert.Single(fake.Openers).System);
        Assert.Contains("Il neige.", Text(events));
        Assert.Empty(events.OfType<SearchProposed>());
    }

    [Fact]
    public async Task Classification_error_counts_as_another_question()
    {
        var fake = new FakeLiteLlm { Transcript = "Hmm, peut-être, je ne sais pas trop.", ReplyStatus = HttpStatusCode.BadGateway };
        var events = await Run(fake, Ask(pending: Pending()));
        Assert.Equal(ConfirmReply.Other, Stats(events).ConfirmReply);
        Assert.Single(fake.Decisions);
    }

    [Fact]
    public async Task Failed_search_still_answers()
    {
        var fake = new FakeLiteLlm { Transcript = "Oui.", SearchStatus = HttpStatusCode.InternalServerError, Continuation = ["Je n'ai pas pu vérifier."] };
        var events = await Run(fake, Ask(pending: Pending()));
        Assert.EndsWith("Je n'ai pas pu vérifier.", Text(events));
        var s = Stats(events);
        Assert.StartsWith("HTTP 500", s.WebSearchError);
        Assert.Equal([0], s.SearchResults);
        var tool = fake.Continuations.Single().Json["messages"]!.AsArray()[^1]!;
        Assert.Contains("n'a pas fonctionné", tool["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Expressive_style_applies_to_the_search_continuation()
    {
        var fake = new FakeLiteLlm { Transcript = "Oui." };
        await Run(fake, Ask(pending: Pending()) with { Expressive = true });
        Assert.Contains(DefaultPrompts.Expressive, fake.Continuations.Single().System);
    }
}
