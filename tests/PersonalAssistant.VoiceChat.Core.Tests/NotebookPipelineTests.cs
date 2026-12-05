using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>« Carnets NotebookLM »: questions about the user's notebooks answered from NotebookLM through the proxy.</summary>
public class NotebookPipelineTests
{
    private const string Notebook = "etape de gestion de projet"; // first in Fixtures/notebooks/list.json

    private sealed class Proxy
    {
        public string Decision = "NON";
        public string SearchDecision = "NON";
        public Func<CancellationToken, Task<HttpResponseMessage>> Ask = _ => Task.FromResult(Json(HttpStatusCode.OK, NotebookClientTests.Fixture("ask-success.json")));
        public string[] Continuation = ["Les risques sont identifiés tôt [1, 2]. ", "**Ensuite** on les évalue [3", "]."];
        public List<FakeRequest> Asks { get; } = [];
        public List<FakeRequest> Continuations { get; } = [];
        public List<FakeRequest> Decisions { get; } = [];
        public int Searches;

        public FakeHandler Handler => new((req, ct) =>
        {
            lock (this)
            {
                if (req.Uri.AbsolutePath.EndsWith("/mcp-rest/tools/call"))
                {
                    var name = req.Json["name"]!.GetValue<string>();
                    if (name == "notebook_list") return Task.FromResult(Json(HttpStatusCode.OK, NotebookClientTests.Fixture("list.json")));
                    if (name == "notebook_get") return Task.FromResult(Json(HttpStatusCode.OK, NotebookClientTests.Fixture("get.json")));
                    Asks.Add(req);
                    return Ask(ct);
                }
                if (req.Uri.AbsolutePath.EndsWith("/search/web-search"))
                {
                    Searches++;
                    return Task.FromResult(Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"x\",\"url\":\"https://x.ex/\",\"snippet\":\"y\"}]}"));
                }
                if (!req.IsStream)
                {
                    if (req.System!.StartsWith("You decide whether a voice assistant should answer the user's last message from one of"))
                    {
                        Decisions.Add(req);
                        return Task.FromResult(Completion(Decision));
                    }
                    return Task.FromResult(Completion(req.System.StartsWith("You decide whether a voice assistant needs a web search") ? SearchDecision : "NON"));
                }
                if (req.Model == "big") { Continuations.Add(req); return Task.FromResult(Stream(new ScriptedStream(Sse(Continuation)))); }
                return Task.FromResult(Stream(new ScriptedStream(Sse(["Voyons cela. "]))));
            }
        });
    }

    private static AppSettings Settings(Dictionary<string, string>? extra = null)
    {
        var values = new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search",
            ["LITELLM_BASE_URL"] = "http://proxy:4000/v1",
        };
        foreach (var (k, v) in extra ?? []) values[k] = v;
        return AppSettings.FromValues(values);
    }

    private sealed record Rig(AnswerPipeline Pipeline, Proxy Proxy, FakeTimeProvider Time);

    private static async Task<Rig> Build(Proxy proxy, AppSettings? settings = null)
    {
        var s = settings ?? Settings();
        var http = new HttpClient(proxy.Handler);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        var notebooks = new NotebookClient(http, s.LiteLlmBaseUrl, "", s.NotebookServer, s.NotebookListTool, s.NotebookAskTool);
        var catalog = new NotebookCatalog(notebooks.ListAsync, TimeSpan.FromMinutes(5), time);
        await catalog.RefreshAsync();
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, time,
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), reactivity: Reactif.Qualite,
            notebookClient: notebooks, notebookCatalog: catalog);
        return new Rig(pipeline, proxy, time);
    }

    private static AnswerRequest Ask(string q, bool notebooks = true, bool webSearch = true, bool auto = false, PendingNotebook? pending = null) =>
        new([], PipelineMode.Answer, Relay: true, WebSearch: webSearch, AutoSearch: auto, QuestionText: q, Notebooks: notebooks, PendingNotebook: pending);

    private static async Task<List<PipelineEvent>> Run(Rig rig, AnswerRequest req, CancellationToken ct = default)
    {
        var events = new List<PipelineEvent>();
        await foreach (var e in rig.Pipeline.RunAsync(req, ct)) events.Add(e);
        return events;
    }

    private static string Said(IEnumerable<PipelineEvent> events) => string.Concat(events.OfType<TextDelta>().Select(d => d.Text));

    [Theory]
    [InlineData("Comment volent les avions ?")]
    [InlineData("C'est quoi la gestion des risques en projet ?")]
    public async Task A_general_question_never_asks_a_notebook(string question)
    {
        var rig = await Build(new Proxy { Decision = "NON" });
        var events = await Run(rig, Ask(question));
        Assert.Single(rig.Proxy.Decisions);
        Assert.Empty(rig.Proxy.Asks);
        Assert.Empty(events.OfType<NotebookStarted>());
        Assert.StartsWith("Voyons cela.", Said(events));
        var stats = events.OfType<Completed>().Single().Stats;
        Assert.True(stats.Notebooks);
        Assert.Null(stats.Notebook);
    }

    [Fact]
    public async Task With_the_option_off_no_decision_is_made()
    {
        var rig = await Build(new Proxy { Decision = "CARNET 1 : Quels risques ?" });
        var events = await Run(rig, Ask("Qu'est-ce que dit mon carnet sur les risques ?", notebooks: false));
        Assert.Empty(rig.Proxy.Decisions);
        Assert.Empty(rig.Proxy.Asks);
        Assert.False(events.OfType<Completed>().Single().Stats.Notebooks);
    }

    [Fact]
    public async Task The_decision_gets_the_numbered_titles_and_the_date()
    {
        var rig = await Build(new Proxy());
        await Run(rig, Ask("Bonjour"));
        var system = rig.Proxy.Decisions.Single().System!;
        Assert.Contains($"1. {Notebook}", system);
        Assert.Contains("1er décembre 2026", system);
    }

    [Fact]
    public async Task A_picked_notebook_is_asked_and_its_answer_said_without_citations()
    {
        var rig = await Build(new Proxy { Decision = "CARNET 1 : Que dit le carnet sur la gestion des risques du projet ?" });
        var events = await Run(rig, Ask("Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ?"));

        var said = Said(events);
        Assert.StartsWith($"Je regarde dans le carnet « {Notebook} ».", said);
        Assert.Contains("Les risques sont identifiés tôt. Ensuite on les évalue.", said);
        Assert.DoesNotMatch(@"\[\s*\d", said);
        Assert.DoesNotContain("**", said);

        var started = Assert.Single(events.OfType<NotebookStarted>());
        Assert.Equal(Notebook, started.Notebook);
        Assert.Equal("ad76b8d8-78f9-44a4-9607-71de93d042ea", started.NotebookId);
        var args = rig.Proxy.Asks.Single().Json["arguments"]!;
        Assert.Equal(Notebook, args["notebook"]!.GetValue<string>());
        Assert.Equal("Que dit le carnet sur la gestion des risques du projet ?", args["question"]!.GetValue<string>());

        // The relay model gets the cleaned answer as marked data: no citation marks, no markdown.
        var payload = rig.Proxy.Continuations.Single();
        var user = payload.Json["messages"]!.AsArray().Last()!["content"]!.GetValue<string>();
        Assert.Contains("<<<CARNET>>>", user);
        Assert.DoesNotMatch(@"\[\s*\d", user);
        Assert.DoesNotContain("**", user);
        Assert.Contains(Notebook, payload.System);

        var sources = Assert.Single(events.OfType<NotebookSourcesCited>()).Sources;
        Assert.Equal("Free Download: ISO Project Management Plan Template", sources[0].Title);
        Assert.True(sources.Count <= AnswerPipeline.MaxNotebookSources);
        Assert.Empty(events.OfType<NotebookWaiting>()); // answered at once: no wait line

        // The start line comes before the sources (which need the notebook's answer).
        Assert.True(events.FindIndex(e => e is TextDelta) < events.FindIndex(e => e is NotebookSourcesCited));
        var stats = events.OfType<Completed>().Single().Stats;
        Assert.Equal(Notebook, stats.Notebook);
        Assert.Equal(sources.Count, stats.NotebookSources);
        Assert.NotNull(stats.NotebookMs);
        Assert.Null(stats.NotebookError);
    }

    [Fact]
    public async Task A_notebook_pick_wins_over_a_search()
    {
        var rig = await Build(new Proxy { Decision = "CARNET 1 : Quels risques ?", SearchDecision = "gestion des risques projet" });
        var events = await Run(rig, Ask("Que dit mon carnet sur les risques ?", auto: true));
        Assert.Equal(0, rig.Proxy.Searches);
        Assert.Empty(events.OfType<SearchProposed>());
        Assert.Empty(events.OfType<SearchStarted>());
        Assert.Single(rig.Proxy.Asks);
        var stats = events.OfType<Completed>().Single().Stats;
        Assert.Null(stats.SearchPending);
        Assert.Null(stats.SearchQueries);
    }

    [Fact]
    public async Task Wait_lines_are_said_while_the_notebook_thinks()
    {
        var release = new TaskCompletionSource();
        var proxy = new Proxy
        {
            Decision = "CARNET 1 : Quels risques ?",
            Ask = async ct =>
            {
                await release.Task.WaitAsync(ct);
                return Json(HttpStatusCode.OK, NotebookClientTests.Fixture("ask-success.json"));
            },
        };
        var rig = await Build(proxy);
        var events = new List<PipelineEvent>();
        var run = Task.Run(async () =>
        {
            await foreach (var e in rig.Pipeline.RunAsync(Ask("Que dit mon carnet sur les risques ?")))
                lock (events) events.Add(e);
        });
        async Task Until(Func<bool> condition)
        {
            for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(10);
            Assert.True(condition());
        }
        int Waits() { lock (events) return events.OfType<NotebookWaiting>().Count(); }
        await Until(() => { lock (events) return events.OfType<NotebookStarted>().Any(); });
        await Until(() => proxy.Asks.Count == 1);
        Assert.StartsWith("Je regarde dans le carnet", Said(events.ToList())); // before NotebookLM answers

        rig.Time.Advance(TimeSpan.FromSeconds(14));
        await Task.Delay(50);
        Assert.Equal(0, Waits());
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        await Until(() => Waits() == 1);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        await Until(() => Waits() == 2);

        release.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        var said = Said(events);
        Assert.Equal(2, CountOf(said, "Je cherche encore dans le carnet…"));
        Assert.True(said.IndexOf("Je cherche encore", StringComparison.Ordinal) < said.IndexOf("Les risques sont", StringComparison.Ordinal));
    }

    private static int CountOf(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

    [Fact]
    public async Task No_fitting_notebook_asks_which_and_keeps_the_question()
    {
        var rig = await Build(new Proxy { Decision = "CARNET ?" });
        var events = await Run(rig, Ask("Regarde dans mes carnets ce qu'on dit sur les risques."));
        Assert.Empty(rig.Proxy.Asks);
        Assert.Empty(rig.Proxy.Continuations);
        var said = Said(events);
        Assert.StartsWith("Dans quel carnet faut-il regarder ?", said);
        Assert.Contains($"« {Notebook} »", said);
        var which = Assert.Single(events.OfType<NotebookAskedWhich>());
        Assert.Contains(Notebook, which.Titles);
        Assert.Equal("Regarde dans mes carnets ce qu'on dit sur les risques.", which.Pending.Question);
        Assert.Equal(rig.Time.GetUtcNow() + AnswerPipeline.PendingSearchTtl, which.Pending.ExpiresAt);
    }

    [Fact]
    public async Task A_reply_naming_a_notebook_runs_the_kept_question()
    {
        var rig = await Build(new Proxy { Decision = "CARNET 1 : Que dit le carnet sur les risques ?" });
        var pending = new PendingNotebook("Regarde dans mes carnets ce qu'on dit sur les risques.", rig.Time.GetUtcNow().AddMinutes(4));
        var events = await Run(rig, Ask("Celui sur la gestion de projet.", pending: pending));
        Assert.Contains("Regarde dans mes carnets ce qu'on dit sur les risques.", rig.Proxy.Decisions.Single().Json["messages"]!.AsArray().Last()!["content"]!.GetValue<string>());
        Assert.Equal(Notebook, Assert.Single(events.OfType<NotebookStarted>()).Notebook);
        Assert.Single(rig.Proxy.Asks);
    }

    [Fact]
    public async Task A_new_question_while_one_is_kept_is_not_taken_for_the_reply()
    {
        var rig = await Build(new Proxy { Decision = "CARNET ?" });
        var pending = new PendingNotebook("Que dit mon carnet de cuisine sur les sauces ?", rig.Time.GetUtcNow().AddMinutes(4));
        var events = await Run(rig, Ask("Regarde dans mes carnets ce qu'on dit sur les risques.", pending: pending));
        Assert.Equal("Regarde dans mes carnets ce qu'on dit sur les risques.", Assert.Single(events.OfType<NotebookAskedWhich>()).Pending.Question);
        Assert.DoesNotContain("cuisine", rig.Proxy.Decisions.Single().Json["messages"]!.AsArray().Last()!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_unknown_notebook_is_named_at_once()
    {
        var rig = await Build(new Proxy { Decision = "CARNET INCONNU" });
        var events = await Run(rig, Ask("Que dit mon carnet de cuisine sur les sauces ?"));
        Assert.Empty(rig.Proxy.Asks);
        Assert.StartsWith("Je ne trouve pas ce carnet. Les carnets sont :", Said(events));
        Assert.Contains($"« {Notebook} »", Said(events));
        Assert.Single(events.OfType<NotebookNotFound>());
        Assert.Equal("not_found", events.OfType<Completed>().Single().Stats.NotebookError);
    }

    [Fact]
    public async Task A_request_to_create_a_notebook_never_reaches_the_notebook_path()
    {
        // 2026-12-05: Gemma answered CARNET INCONNU for a creation; the proxy created it, the app said « introuvable ».
        var rig = await Build(new Proxy { Decision = "CARNET INCONNU" });
        var events = await Run(rig, Ask("Crée un nouveau carnet NotebookLM intitulé « Test connexion Google »."));
        Assert.Empty(rig.Proxy.Decisions); // Gemma is not asked
        Assert.Empty(rig.Proxy.Asks);
        Assert.Empty(events.OfType<NotebookNotFound>());
        Assert.Empty(events.OfType<NotebookAskedWhich>());
        var stats = events.OfType<Completed>().Single().Stats;
        Assert.True(stats.NotebookCreateRequest);
        Assert.Null(stats.NotebookError);
    }

    [Fact]
    public async Task The_proxy_not_finding_the_notebook_names_its_titles()
    {
        var rig = await Build(new Proxy
        {
            Decision = "CARNET 1 : Quels risques ?",
            Ask = _ => Task.FromResult(Json(HttpStatusCode.OK, NotebookClientTests.Fixture("ask-not-found.json"))),
        });
        var events = await Run(rig, Ask("Que dit mon carnet sur les risques ?"));
        var notFound = Assert.Single(events.OfType<NotebookNotFound>());
        Assert.Contains("Test LiteLLM - thermopompes", notFound.Titles);
        Assert.Contains("Je ne trouve pas ce carnet.", Said(events));
        Assert.Contains("« Test LiteLLM - thermopompes »", Said(events));
        Assert.Empty(rig.Proxy.Continuations);
    }

    [Fact]
    public async Task A_timeout_says_a_short_line_and_the_next_question_is_answered()
    {
        var proxy = new Proxy
        {
            Decision = "CARNET 1 : Quels risques ?",
            Ask = async ct => { await Task.Delay(Timeout.Infinite, ct); return null!; },
        };
        var rig = await Build(proxy, Settings(new() { ["NOTEBOOK_TIMEOUT_MS"] = "1000" }));
        var events = await Run(rig, Ask("Que dit mon carnet sur les risques ?"));
        Assert.Equal("timeout", Assert.Single(events.OfType<NotebookFailed>()).Reason);
        Assert.EndsWith("Le carnet met trop de temps à répondre. On pourra réessayer plus tard. ", Said(events));
        Assert.Equal("timeout", events.OfType<Completed>().Single().Stats.NotebookError);
        Assert.Empty(proxy.Continuations);

        proxy.Decision = "NON";
        var next = await Run(rig, Ask("Comment volent les avions ?"));
        Assert.StartsWith("Voyons cela.", Said(next));
        Assert.Single(proxy.Continuations);
    }

    [Fact]
    public async Task A_failure_says_a_short_line()
    {
        var rig = await Build(new Proxy
        {
            Decision = "CARNET 1 : Quels risques ?",
            Ask = _ => Task.FromResult(PlainText(HttpStatusCode.BadGateway, "down")),
        });
        var events = await Run(rig, Ask("Que dit mon carnet sur les risques ?"));
        Assert.Equal("error", Assert.Single(events.OfType<NotebookFailed>()).Reason);
        Assert.EndsWith("Je n'ai pas pu consulter le carnet. ", Said(events));
        Assert.StartsWith("error: HTTP 502", events.OfType<Completed>().Single().Stats.NotebookError);
    }

    [Fact]
    public async Task Stopping_during_the_wait_ends_the_answer_and_the_next_one_works()
    {
        var proxy = new Proxy
        {
            Decision = "CARNET 1 : Quels risques ?",
            Ask = async ct => { await Task.Delay(Timeout.Infinite, ct); return null!; },
        };
        var rig = await Build(proxy);
        using var cts = new CancellationTokenSource();
        var events = new List<PipelineEvent>();
        var run = Task.Run(async () =>
        {
            await foreach (var e in rig.Pipeline.RunAsync(Ask("Que dit mon carnet sur les risques ?"), cts.Token))
                lock (events) events.Add(e);
        });
        for (var i = 0; i < 400 && proxy.Asks.Count == 0; i++) await Task.Delay(10);
        Assert.Single(proxy.Asks);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
        List<PipelineEvent> seen;
        lock (events) seen = events.ToList();
        Assert.Empty(seen.OfType<Completed>());
        Assert.Empty(seen.OfType<NotebookWaiting>());
        Assert.Empty(proxy.Continuations);

        proxy.Decision = "NON";
        var next = await Run(rig, Ask("Comment volent les avions ?"));
        Assert.StartsWith("Voyons cela.", Said(next));
    }

    [Fact]
    public async Task Decision_text_with_a_kept_question()
    {
        var text = AnswerPipeline.NotebookDecisionText("Celui sur la gestion de projet.", [],
            new PendingNotebook("Que disent mes carnets sur les risques ?", DateTimeOffset.MaxValue));
        Assert.Contains("« Que disent mes carnets sur les risques ? »", text);
        Assert.EndsWith("Réponse de l'utilisateur : Celui sur la gestion de projet.", text);
        Assert.Equal("Bonjour", AnswerPipeline.NotebookDecisionText("Bonjour", [], null));
        await Task.CompletedTask;
    }
}
