using PersonalAssistant.VoiceChat.Core.Browsing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>The answer pipeline with « Lire les pages web »: fake LiteLLM (decision, search, opener, continuation)
/// and a fake page browser.</summary>
public class BrowsePipelineTests
{
    private const string SearchJson =
        "{\"results\":[{\"title\":\"Cinéma Opéra\",\"url\":\"https://cine.ex/\",\"snippet\":\"À l'affiche.\"}," +
        "{\"title\":\"Autre\",\"url\":\"https://cine.ex/autre\",\"snippet\":\"…\"}]}";

    private sealed class Llm(string decision, string choice = "ANSWER")
    {
        public List<FakeRequest> Continuations { get; } = [];
        public int Searches { get; private set; }

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this)
            {
                if (req.Uri.AbsolutePath.EndsWith("/search/web-search")) { Searches++; return Task.FromResult(Json(System.Net.HttpStatusCode.OK, SearchJson)); }
                if (!req.IsStream)
                {
                    if (req.System == DefaultPrompts.BrowseChoose) return Task.FromResult(Completion(choice));
                    return Task.FromResult(Completion(req.System == DefaultPrompts.SearchReply ? "OUI" : decision));
                }
                if (req.Model == "big") { Continuations.Add(req); return Task.FromResult(Stream(new ScriptedStream(Sse(["Dune joue à 19 h 15."])))); }
                return Task.FromResult(Stream(new ScriptedStream(Sse(["Je n'ai pas cette information. Voulez-vous que je cherche sur le web ?"]))));
            }
        });
    }

    private static AppSettings Settings() => AppSettings.FromValues(new Dictionary<string, string>
    {
        ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search",
    });

    private static FakePageBrowser Cinema(TimeSpan delay = default)
    {
        var b = new FakePageBrowser { Delay = delay };
        b.Add(FakePageBrowser.Page("https://cine.ex/", "Cinéma Opéra", "Accueil du cinéma.", ("Horaires", "https://cine.ex/horaires")));
        b.Add(FakePageBrowser.Page("https://cine.ex/horaires", "Horaires", "Dune : 19 h 15."));
        return b;
    }

    private static async Task<(Llm Llm, List<PipelineEvent> Events)> Run(
        AnswerRequest req, string decision, FakePageBrowser? browser, string choice = "ANSWER",
        TimeProvider? time = null, CancellationToken ct = default)
    {
        var llm = new Llm(decision, choice);
        var s = Settings();
        var http = new HttpClient(llm.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s,
            time ?? new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 22, 15, 0, 0, TimeSpan.Zero)),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), pageBrowser: browser, reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req, ct)) events.Add(e);
        return (llm, events);
    }

    private static PendingSearch Pending() =>
        new("Quels films au cinéma Opéra et à quelle heure ?", "programmation cinéma Opéra", DateTimeOffset.MaxValue);

    private static AnswerRequest Yes(bool browse) =>
        new([], PipelineMode.Answer, Relay: true, WebSearch: true, Pending: Pending(), QuestionText: "Oui.", BrowsePages: browse);

    private static string ToolResult(FakeRequest continuation) =>
        continuation.Json["messages"]!.AsArray().Single(m => m!["role"]!.GetValue<string>() == "tool")!["content"]!.GetValue<string>();

    [Fact]
    public async Task A_confirmed_search_reads_the_pages_and_follows_the_chosen_link()
    {
        var (llm, events) = await Run(Yes(browse: true), "NON", Cinema(), choice: "OPEN 1");
        Assert.Equal(["Cinéma Opéra", "Horaires"], events.OfType<PageVisited>().Select(p => p.Title));
        var tool = ToolResult(Assert.Single(llm.Continuations));
        Assert.Contains("<<<PAGE 2: Horaires — https://cine.ex/horaires>>>", tool);
        Assert.Contains("Dune : 19 h 15.", tool);
        var stats = events.OfType<Completed>().Single().Stats;
        Assert.Equal(2, stats.BrowsePages);
        Assert.Null(stats.BrowseError);
        // Screenshots of the pages read go to the relay model.
        Assert.Equal("user", llm.Continuations[0].Json["messages"]!.AsArray().Last()!["role"]!.GetValue<string>());
        Assert.True(events.FindIndex(e => e is PageVisited) < events.FindIndex(e => e is TextDelta d && d.Text.Contains("Dune")));
    }

    [Fact]
    public async Task With_the_option_off_nothing_is_browsed()
    {
        var browser = Cinema();
        var (llm, events) = await Run(Yes(browse: false), "NON", browser);
        Assert.Empty(browser.Opened);
        Assert.Empty(events.OfType<PageVisited>());
        Assert.DoesNotContain("<<<PAGE", ToolResult(Assert.Single(llm.Continuations)));
        Assert.Null(events.OfType<Completed>().Single().Stats.BrowsePages);
    }

    [Fact]
    public async Task A_named_site_is_opened_without_confirmation()
    {
        var browser = Cinema();
        var req = new AnswerRequest([], PipelineMode.Answer, Relay: true, WebSearch: true, BrowsePages: true,
            QuestionText: "Va sur cine.ex et dis-moi ce qui joue.");
        var (llm, events) = await Run(req, "SITE cine.ex", browser);
        Assert.Empty(events.OfType<SearchProposed>());
        Assert.Empty(events.OfType<SearchStarted>());
        Assert.Equal(0, llm.Searches);
        Assert.Equal("https://cine.ex/", Assert.Single(browser.Opened).ToString());
        Assert.StartsWith("Je vais voir sur ce site.", string.Concat(events.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Contains("Accueil du cinéma.", ToolResult(Assert.Single(llm.Continuations)));
        Assert.Equal("https://cine.ex/", events.OfType<Completed>().Single().Stats.BrowseSite);
    }

    [Fact]
    public async Task Without_a_browser_a_named_site_becomes_a_proposed_search()
    {
        var req = new AnswerRequest([], PipelineMode.Answer, Relay: true, WebSearch: true, BrowsePages: true, QuestionText: "Va sur cine.ex.");
        var (_, events) = await Run(req, "SITE cine.ex", browser: null);
        Assert.Equal("cine.ex", Assert.Single(events.OfType<SearchProposed>()).Pending.Query);
    }

    [Fact]
    public async Task The_wait_line_is_said_once_when_browsing_is_slow()
    {
        var (_, events) = await Run(Yes(browse: true), "NON", Cinema(TimeSpan.FromMilliseconds(1800)), choice: "OPEN 1",
            time: TimeProvider.System);
        var text = string.Concat(events.OfType<TextDelta>().Select(d => d.Text));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "Je consulte la page…"));
        Assert.StartsWith("D'accord, je lance la recherche. Je consulte la page… ", text);
        Assert.Contains("Dune joue", text);
    }

    [Fact]
    public async Task Cancellation_stops_browsing()
    {
        using var cts = new CancellationTokenSource(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Run(Yes(browse: true), "NON", Cinema(TimeSpan.FromSeconds(10)), time: TimeProvider.System, ct: cts.Token));
    }

    [Theory]
    [InlineData("SITE cinemaentreprise.com", "https://cinemaentreprise.com/")]
    [InlineData("SITE https://cine.ex/horaires", "https://cine.ex/horaires")]
    [InlineData("site « www.a.ex »", "https://www.a.ex/")]
    [InlineData("SITE localhost", null)]
    [InlineData("SITE ftp://a.ex", null)]
    [InlineData("météo Saguenay", null)]
    public void Site_lines_are_parsed(string line, string? expected) =>
        Assert.Equal(expected, SearchReplies.ParseSite(line)?.ToString());
}
