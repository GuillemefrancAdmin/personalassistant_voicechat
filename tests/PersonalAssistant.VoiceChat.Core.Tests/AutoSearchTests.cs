using PersonalAssistant.VoiceChat.Core.Browsing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>« Recherche automatique »: a decided search runs at once, without asking.</summary>
public class AutoSearchTests
{
    private const string SearchJson =
        "{\"results\":[{\"title\":\"Cinéma Opéra\",\"url\":\"https://cine.ex/\",\"snippet\":\"À l'affiche.\"}]}";

    private sealed class Llm(string decision)
    {
        public List<FakeRequest> Continuations { get; } = [];
        public int Searches { get; private set; }

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this)
            {
                if (req.Uri.AbsolutePath.EndsWith("/search/web-search")) { Searches++; return Task.FromResult(Json(System.Net.HttpStatusCode.OK, SearchJson)); }
                if (!req.IsStream) return Task.FromResult(Completion(req.System == DefaultPrompts.SearchReply ? "OUI" : decision));
                if (req.Model == "big") { Continuations.Add(req); return Task.FromResult(Stream(new ScriptedStream(Sse(["Dune joue à 19 h 15."])))); }
                return Task.FromResult(Stream(new ScriptedStream(Sse(["Je n'ai pas cette information. Voulez-vous que je cherche sur le web ?"]))));
            }
        });
    }

    private static AppSettings Settings() => AppSettings.FromValues(new Dictionary<string, string>
    {
        ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search",
    });

    private static async Task<(Llm Llm, List<PipelineEvent> Events)> Run(AnswerRequest req, string decision, FakePageBrowser? browser = null)
    {
        var llm = new Llm(decision);
        var s = Settings();
        var http = new HttpClient(llm.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s,
            new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 22, 15, 0, 0, TimeSpan.Zero)),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), pageBrowser: browser, reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return (llm, events);
    }

    private static AnswerRequest Ask(string q, bool auto, bool browse = false, bool view = false) =>
        new([], PipelineMode.Answer, Relay: true, WebSearch: true, QuestionText: q, AutoSearch: auto, BrowsePages: browse, WebView: view);

    private static string Said(List<PipelineEvent> events) => string.Concat(events.OfType<TextDelta>().Select(d => d.Text));

    [Fact]
    public async Task A_decided_search_runs_at_once_without_asking()
    {
        var (llm, events) = await Run(Ask("Quels films au cinéma Opéra ce soir ?", auto: true), "programmation cinéma Opéra 22 novembre 2026");
        Assert.Empty(events.OfType<SearchProposed>());
        Assert.Equal("programmation cinéma Opéra 22 novembre 2026", Assert.Single(events.OfType<SearchStarted>()).Query);
        Assert.Equal(1, llm.Searches);
        Assert.StartsWith("Je regarde sur le web. ", Said(events));
        Assert.DoesNotContain("Voulez-vous", Said(events));
        Assert.Contains("Dune joue", Said(events));
        var stats = events.OfType<Completed>().Single().Stats;
        Assert.True(stats.SearchAuto);
        Assert.Null(stats.SearchPending);
        Assert.Equal(["programmation cinéma Opéra 22 novembre 2026"], stats.SearchQueries);
        Assert.Single(llm.Continuations);
    }

    [Fact]
    public async Task The_spoken_line_is_a_setting()
    {
        Assert.Equal("Je regarde sur le web.", Settings().SearchAutoText);
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["SEARCH_AUTO_TEXT"] = "Une seconde." });
        Assert.Equal("Une seconde.", s.SearchAutoText);
    }

    [Fact]
    public async Task A_remark_runs_no_search()
    {
        var (llm, events) = await Run(Ask("Le temps est beau aujourd'hui.", auto: true), "NON");
        Assert.Empty(events.OfType<SearchProposed>());
        Assert.Empty(events.OfType<SearchStarted>());
        Assert.Equal(0, llm.Searches);
        Assert.NotEqual(true, events.OfType<Completed>().Single().Stats.SearchAuto);
    }

    [Fact]
    public async Task With_the_option_off_the_search_is_proposed_as_before()
    {
        var (llm, events) = await Run(Ask("Quels films au cinéma Opéra ce soir ?", auto: false), "programmation cinéma Opéra");
        Assert.Equal("programmation cinéma Opéra", Assert.Single(events.OfType<SearchProposed>()).Pending.Query);
        Assert.Empty(events.OfType<SearchStarted>());
        Assert.Equal(0, llm.Searches);
        Assert.Empty(llm.Continuations);
        Assert.NotEqual(true, events.OfType<Completed>().Single().Stats.SearchAuto);
    }

    [Fact]
    public async Task A_oui_after_an_automatic_search_is_a_new_question()
    {
        // The automatic answer leaves nothing pending: the next recording carries no PendingSearch.
        var (_, first) = await Run(Ask("Quels films au cinéma Opéra ce soir ?", auto: true), "programmation cinéma Opéra");
        Assert.Empty(first.OfType<SearchProposed>());
        var (llm, second) = await Run(Ask("Oui.", auto: true), "NON");
        Assert.Null(second.OfType<Completed>().Single().Stats.ConfirmReply);
        Assert.Equal(0, llm.Searches);
    }

    [Fact]
    public async Task A_named_site_still_opens_directly()
    {
        var browser = new FakePageBrowser();
        browser.Add(FakePageBrowser.Page("https://cine.ex/", "Cinéma Opéra", "Accueil du cinéma."));
        var (llm, events) = await Run(Ask("Va sur cine.ex.", auto: true, browse: true), "SITE cine.ex", browser);
        Assert.Equal(0, llm.Searches);
        Assert.StartsWith("Je vais voir sur ce site.", Said(events));
        Assert.NotEqual(true, events.OfType<Completed>().Single().Stats.SearchAuto);
    }

    [Fact]
    public async Task Page_starts_and_frames_reach_the_pipeline_only_with_the_web_view_on()
    {
        FakePageBrowser Cinema()
        {
            var b = new FakePageBrowser { FramesPerPage = 3 };
            b.Add(FakePageBrowser.Page("https://cine.ex/", "Cinéma Opéra", "Dune : 19 h 15."));
            return b;
        }
        var (_, shown) = await Run(Ask("Quels films au cinéma Opéra ce soir ?", auto: true, browse: true, view: true), "programmation cinéma Opéra", Cinema());
        Assert.Equal("https://cine.ex/", Assert.Single(shown.OfType<PageLoading>()).Url.ToString());
        Assert.Equal(3, shown.OfType<PageFrameReady>().Count());
        Assert.True(shown.FindIndex(e => e is PageLoading) < shown.FindIndex(e => e is PageFrameReady));
        Assert.True(shown.FindIndex(e => e is PageFrameReady) < shown.FindIndex(e => e is PageVisited));

        var (_, hidden) = await Run(Ask("Quels films au cinéma Opéra ce soir ?", auto: true, browse: true, view: false), "programmation cinéma Opéra", Cinema());
        Assert.Empty(hidden.OfType<PageLoading>());
        Assert.Empty(hidden.OfType<PageFrameReady>());
        Assert.Single(hidden.OfType<PageVisited>());
    }

    [Fact]
    public async Task An_automatic_search_reads_the_pages_when_browsing_is_on()
    {
        var browser = new FakePageBrowser();
        browser.Add(FakePageBrowser.Page("https://cine.ex/", "Cinéma Opéra", "Dune : 19 h 15."));
        var (_, events) = await Run(Ask("Quels films au cinéma Opéra ce soir ?", auto: true, browse: true), "programmation cinéma Opéra", browser);
        Assert.Equal(["Cinéma Opéra"], events.OfType<PageVisited>().Select(p => p.Title));
    }
}
