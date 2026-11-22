using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Search;

/// <summary>Outcome of one search: the text given to the model as the tool result, the
/// number of results kept, the error for the stats (null on success), the duration, and the results'
/// addresses in order (for « Lire les pages web »).</summary>
public sealed record SearchOutcome(string Text, int Kept, string? Error, double ElapsedMs, IReadOnlyList<Uri>? Urls = null)
{
    public IReadOnlyList<Uri> ResultUrls => Urls ?? [];
}

/// <summary>Web search through the LiteLLM proxy's search endpoint
/// (<c>POST {base}/search/{tool}</c>); the provider (SearXNG, Tavily…) is configured in LiteLLM.</summary>
public sealed class WebSearchClient(HttpClient http, string baseUrl, string apiKey, string tool, int maxResults)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    public TimeSpan Timeout { get; init; } = DefaultTimeout;

    /// <summary>Runs one search. Never throws except on cancellation by <paramref name="ct"/>:
    /// a failure becomes text telling the model to answer without the search.</summary>
    public async Task<SearchOutcome> SearchAsync(string query, CancellationToken ct)
    {
        var t0 = Stopwatch.GetTimestamp();
        SearchOutcome Done(string text, int kept, string? error) => new(text, kept, error, Timing.MsSince(t0));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        var payload = new JsonObject { ["query"] = query, ["max_results"] = maxResults };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/search/{tool}")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", apiKey) },
        };
        string body;
        int status;
        try
        {
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Done(SearchResultsFormatter.FailedText("délai dépassé"), 0, "timeout");
        }
        catch (HttpRequestException e)
        {
            return Done(SearchResultsFormatter.FailedText("service injoignable"), 0, $"unreachable: {e.Message}");
        }

        if (status != 200)
            return Done(SearchResultsFormatter.FailedText($"erreur {status}"), 0,
                $"HTTP {status}: {(body.Length > 200 ? body[..200] : body)}");

        List<SearchResult> results;
        try
        {
            results = ParseResults(body);
        }
        catch (JsonException)
        {
            return Done(SearchResultsFormatter.FailedText("réponse illisible"), 0, "invalid JSON");
        }
        var (text, kept) = SearchResultsFormatter.Format(query, results, maxResults);
        var urls = results
            .Select(r => Uri.TryCreate(r.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u : null)
            .OfType<Uri>().ToList();
        return Done(text, kept, kept > 0 ? null : "no results") with { Urls = urls };
    }

    private static List<SearchResult> ParseResults(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var list = new List<SearchResult>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var r in results.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object) continue;
            list.Add(new SearchResult(Str(r, "title"), Str(r, "url"), Str(r, "snippet"), Str(r, "date") ?? Str(r, "last_updated")));
        }
        return list;
    }

    private static string? Str(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() is { Length: > 0 } s ? s : null,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => v.GetRawText(),
        };
    }
}
