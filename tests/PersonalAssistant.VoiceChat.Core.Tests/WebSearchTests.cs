using System.Net;
using System.Text.Json;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class WebSearchTextTests
{
    [Fact]
    public void French_date_and_sentence()
    {
        Assert.Equal("18 novembre 2026", FrenchDates.Date(new DateOnly(2026, 11, 18)));
        Assert.Equal("1er décembre 2026", FrenchDates.Date(new DateOnly(2026, 12, 1)));
        Assert.Equal("Nous sommes le mercredi 18 novembre 2026.", FrenchDates.Sentence(new DateOnly(2026, 11, 18)));
        Assert.Equal("Nous sommes le dimanche 1er août 2027.", FrenchDates.Sentence(new DateOnly(2027, 8, 1)));
    }

    [Theory]
    [InlineData("Oui.", "oui")]
    [InlineData("Ouais, s'il te plaît.", "oui")]
    [InlineData("D’accord.", "oui")]
    [InlineData("OK", "oui")]
    [InlineData("Vas-y, cherche.", "oui")]
    [InlineData("« Oui, vas-y. »", "oui")]
    [InlineData("Bien sûr", "oui")]
    [InlineData("Non merci.", "non")]
    [InlineData("Pas besoin.", "non")]
    [InlineData("Laisse faire.", "non")]
    [InlineData("Pourquoi le ciel est bleu ?", null)]
    [InlineData("Oui mais avant dis-moi pourquoi le ciel est bleu", null)]
    [InlineData("Nonobstant tout ça", null)]
    public void Quick_reply(string reply, string? expected) => Assert.Equal(expected, SearchReplies.Quick(reply));

    [Theory]
    [InlineData("OUI", "oui")]
    [InlineData("Oui.", "oui")]
    [InlineData("« NON »", "non")]
    [InlineData("AUTRE", "autre")]
    [InlineData("", "autre")]
    public void Classification_word(string word, string expected) => Assert.Equal(expected, SearchReplies.ParseClassification(word));

    [Theory]
    [InlineData("NON", "")]
    [InlineData("Non.", "")]
    [InlineData("", "")]
    [InlineData("météo Montréal 18 novembre 2026", "météo Montréal 18 novembre 2026")]
    [InlineData("\"météo Saguenay\"\nautre ligne", "météo Saguenay")]
    [InlineData("« prix essence Québec »", "prix essence Québec")]
    [InlineData("Nonantième anniversaire", "Nonantième anniversaire")]
    public void Decision_line(string line, string expected) => Assert.Equal(expected, SearchReplies.ParseDecision(line));

    [Fact]
    public void Decision_is_capped_at_200_characters() =>
        Assert.Equal(200, SearchReplies.ParseDecision(new string('a', 300)).Length);

    [Theory]
    [InlineData("https://www.meteomedia.com/fr/montreal", "www.meteomedia.com")]
    [InlineData("http:///go/v1/abc", "")]
    [InlineData("https://User@Site.Example:8443/x?y", "site.example")]
    [InlineData("not a url", "")]
    [InlineData(null, "")]
    public void Host(string? url, string expected) => Assert.Equal(expected, SearchResultsFormatter.Host(url));

    internal static readonly SearchResult[] Results =
    [
        new("Météo Montréal - MétéoMédia", "https://www.meteomedia.com/fr/montreal", "Neige légère, -3 °C.", "2026-11-18T06:00:00"),
        new("Broken redirect", "http:///go/v1/abc", "no host", null),
        new("Météo Montréal - MétéoMédia", "https://www.meteomedia.com/dup", "same title", null),
        new("Environnement Canada", "https://meteo.gc.ca/montreal", "Avertissement de neige.", null),
        .. Enumerable.Range(0, 10).Select(i => new SearchResult($"Site {i}", $"https://site{i}.example/x", "s", null)),
    ];

    [Fact]
    public void Results_are_filtered_and_formatted()
    {
        var (text, kept) = SearchResultsFormatter.Format("météo Montréal", Results, 5);
        Assert.Equal(5, kept);
        Assert.StartsWith("Résultats de recherche pour « météo Montréal » :\n", text);
        Assert.Contains("- Météo Montréal - MétéoMédia — Neige légère, -3 °C. (2026-11-18) [meteomedia.com]", text);
        Assert.Contains("- Environnement Canada — Avertissement de neige. [meteo.gc.ca]", text);
        Assert.DoesNotContain("Broken redirect", text);
        Assert.DoesNotContain("same title", text);
    }

    [Fact]
    public void Results_text_is_capped()
    {
        var many = Enumerable.Range(0, 40).Select(i => new SearchResult($"T{i}", $"https://s{i}.ex/", new string('x', 400), null));
        var (text, kept) = SearchResultsFormatter.Format("q", many, 50);
        Assert.True(text.Length < SearchResultsFormatter.MaxChars + 200);
        Assert.InRange(kept, 1, 39);
    }

    [Fact]
    public void No_usable_result_gives_the_not_found_text()
    {
        var (text, kept) = SearchResultsFormatter.Format("rien", [new("x", "http:///go/1", null, null)], 5);
        Assert.Equal(0, kept);
        Assert.Contains("n'a rien trouvé pour « rien »", text);
    }
}

public class WebSearchClientTests
{
    private static WebSearchClient Client(FakeHandler handler, TimeSpan? timeout = null) =>
        new(new HttpClient(handler), "http://litellm:4000/v1/", "sk-test", "web-search", 5)
        { Timeout = timeout ?? WebSearchClient.DefaultTimeout };

    [Fact]
    public async Task Search_success_keeps_max_results()
    {
        var body = JsonSerializer.Serialize(new
        {
            @object = "search",
            results = WebSearchTextTests.Results.Select(r => new { title = r.Title, url = r.Url, snippet = r.Snippet, date = r.Date })
                .Concat(Enumerable.Range(0, 33).Select(i => new { title = (string?)$"Extra {i}", url = (string?)$"https://x{i}.ex/", snippet = (string?)"s", date = (string?)null })),
        });
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(HttpStatusCode.OK, body)));
        var outcome = await Client(handler).SearchAsync("météo Montréal", CancellationToken.None);

        var req = Assert.Single(handler.Requests);
        Assert.Equal("http://litellm:4000/v1/search/web-search", req.Uri.ToString());
        Assert.Equal("Bearer sk-test", req.Authorization);
        Assert.Equal("météo Montréal", req.Json["query"]!.GetValue<string>());
        Assert.Equal(5, req.Json["max_results"]!.GetValue<int>());
        Assert.Null(outcome.Error);
        Assert.Equal(5, outcome.Kept);
        Assert.Contains("(2026-11-18) [meteomedia.com]", outcome.Text);
    }

    [Fact]
    public async Task Error_status_tells_the_model_to_answer_anyway()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.PlainText(HttpStatusCode.InternalServerError, "boom")));
        var outcome = await Client(handler).SearchAsync("q", CancellationToken.None);
        Assert.Equal(0, outcome.Kept);
        Assert.StartsWith("HTTP 500", outcome.Error);
        Assert.Contains("n'a pas fonctionné (erreur 500)", outcome.Text);
        Assert.Contains("Réponds avec ce que tu sais", outcome.Text);
    }

    [Fact]
    public async Task Timeout_after_the_limit()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Responses.Json(HttpStatusCode.OK, "{}");
        });
        var outcome = await Client(handler, TimeSpan.FromMilliseconds(100)).SearchAsync("q", CancellationToken.None);
        Assert.Equal((0, "timeout"), (outcome.Kept, outcome.Error));
        Assert.Contains("délai dépassé", outcome.Text);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_a_timeout()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Responses.Json(HttpStatusCode.OK, "{}");
        });
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(handler).SearchAsync("q", cts.Token));
    }

    [Fact]
    public async Task Unreachable_service()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("connection refused"));
        var outcome = await Client(handler).SearchAsync("q", CancellationToken.None);
        Assert.StartsWith("unreachable:", outcome.Error);
        Assert.Contains("service injoignable", outcome.Text);
    }

    [Fact]
    public async Task Invalid_json()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.PlainText(HttpStatusCode.OK, "<html>")));
        var outcome = await Client(handler).SearchAsync("q", CancellationToken.None);
        Assert.Equal("invalid JSON", outcome.Error);
        Assert.Contains("réponse illisible", outcome.Text);
    }

    [Fact]
    public async Task Empty_results()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(HttpStatusCode.OK, "{\"results\":[]}")));
        var outcome = await Client(handler).SearchAsync("rien", CancellationToken.None);
        Assert.Equal((0, "no results"), (outcome.Kept, outcome.Error));
        Assert.Contains("n'a rien trouvé pour « rien »", outcome.Text);
    }
}
