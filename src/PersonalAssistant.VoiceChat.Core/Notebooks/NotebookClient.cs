using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>A NotebookLM notebook as <c>notebook_list</c> gives it.</summary>
public sealed record NotebookInfo(string Id, string Title, int SourceCount = 0);

/// <summary>A source of a notebook, as <c>notebook_get</c> gives it.</summary>
public sealed record NotebookSource(string Id, string Title, string? Url = null);

public enum NotebookStatus { Success, NotFound, Timeout, Error }

/// <summary>The outcome of one <c>notebook_ask</c>: the answer (markdown with citation marks), the ids of the sources
/// it cites in citation order, the notebook titles on <see cref="NotebookStatus.NotFound"/>, and the error otherwise.</summary>
public sealed record NotebookAnswer(
    NotebookStatus Status, string? Notebook, string Answer, IReadOnlyList<string> CitedSourceIds,
    IReadOnlyList<string> Notebooks, string? Error, double ElapsedMs);

/// <summary>The outcome of <c>notebook_list</c>: the notebooks, or null with the error.</summary>
public sealed record NotebookListResult(IReadOnlyList<NotebookInfo>? Notebooks, string? Error)
{
    /// <summary>The list failed because the proxy's NotebookLM login expired.</summary>
    public bool AuthExpired => Notebooks is null && NotebookAuth.IsExpired(Error);
}

/// <summary>The outcome of <c>save_auth_tokens</c>: accepted, refused by the proxy (the tool is not allowed for the key),
/// or failed with the error.</summary>
public sealed record SaveTokensResult(bool Ok, bool Refused, string? Error);

/// <summary>NotebookLM through the LiteLLM proxy's MCP REST route
/// (<c>POST {proxy root}/mcp-rest/tools/call</c> with <c>server_id</c>, <c>name</c> and <c>arguments</c>).
/// Never throws except on cancellation by the caller's token.</summary>
public sealed class NotebookClient(
    HttpClient http, string baseUrl, string apiKey, string server, string listTool, string askTool,
    Func<string?>? assistantName = null)
{
    public const string GetTool = "notebook_get";
    public static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The proxy's root: the MCP REST route is not under <c>/v1</c>.</summary>
    internal static string ProxyRoot(string baseUrl)
    {
        var root = baseUrl.Trim().TrimEnd('/');
        return root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? root[..^3] : root;
    }

    public async Task<NotebookListResult> ListAsync(CancellationToken ct)
    {
        var (tool, error) = await CallAsync(listTool, new JsonObject(), ListTimeout, ct).ConfigureAwait(false);
        if (tool is null) return new(null, error);
        if (Str(tool, "status") is { } status && status != "success")
            return new(null, Str(tool, "error") ?? status);
        if (tool["notebooks"] is not JsonArray array) return new(null, "no notebooks field");
        var list = new List<NotebookInfo>();
        foreach (var n in array.OfType<JsonObject>())
        {
            if (Str(n, "id") is not { } id || Str(n, "title") is not { } title) continue;
            var count = n["source_count"] is JsonValue v && v.TryGetValue<int>(out var c) ? c : 0;
            list.Add(new NotebookInfo(id, title, count));
        }
        return new(list, null);
    }

    /// <summary>Asks one notebook (by exact title). <paramref name="timeout"/> bounds the call.</summary>
    public async Task<NotebookAnswer> AskAsync(string question, string notebook, TimeSpan timeout, CancellationToken ct)
    {
        var t0 = Stopwatch.GetTimestamp();
        var args = new JsonObject { ["question"] = question, ["notebook"] = notebook };
        var (tool, error) = await CallAsync(askTool, args, timeout, ct).ConfigureAwait(false);
        NotebookAnswer Done(NotebookStatus s, string answer = "", IReadOnlyList<string>? cited = null,
            IReadOnlyList<string>? notebooks = null, string? err = null, string? title = null) =>
            new(s, title ?? notebook, answer, cited ?? [], notebooks ?? [], err, Timing.MsSince(t0));

        if (tool is null) return Done(error == "timeout" ? NotebookStatus.Timeout : NotebookStatus.Error, err: error);
        var status = Str(tool, "status");
        if (status != "success")
        {
            var titles = tool["notebooks"] is JsonArray a
                ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : x is JsonObject o ? Str(o, "title") : null)
                    .OfType<string>().Where(s => s.Length > 0).ToList()
                : null;
            var message = Str(tool, "error") ?? status ?? "no status";
            return titles is { Count: > 0 }
                ? Done(NotebookStatus.NotFound, notebooks: titles, err: message)
                : Done(NotebookStatus.Error, err: message);
        }
        var answer = Str(tool, "answer");
        if (answer is null) return Done(NotebookStatus.Error, err: "no answer");
        return Done(NotebookStatus.Success, answer, CitedIds(tool), title: Str(tool, "notebook"));
    }

    /// <summary>The notebook's sources (id, title, address); empty on any failure.</summary>
    public async Task<IReadOnlyList<NotebookSource>> GetSourcesAsync(string notebookId, CancellationToken ct)
    {
        var (tool, _) = await CallAsync(GetTool, new JsonObject { ["notebook_id"] = notebookId }, ListTimeout, ct).ConfigureAwait(false);
        if (tool?["sources"] is not JsonArray array) return [];
        return array.OfType<JsonObject>()
            .Select(s => Str(s, "id") is { } id && Str(s, "title") is { } title ? new NotebookSource(id, title, Str(s, "url")) : null)
            .OfType<NotebookSource>().ToList();
    }

    /// <summary>Gives the proxy's NotebookLM server fresh cookies (<c>save_auth_tokens</c> with <c>cookies</c> only: the server
    /// derives the rest). The cookie header is never logged or returned.</summary>
    public async Task<SaveTokensResult> SaveAuthTokensAsync(string cookieHeader, CancellationToken ct)
    {
        var (tool, error) = await CallAsync(NotebookAuth.SaveTokensTool, new JsonObject { ["cookies"] = cookieHeader }, ListTimeout, ct).ConfigureAwait(false);
        if (tool is null)
            return new(false, error is not null && error.StartsWith("HTTP 403", StringComparison.Ordinal)
                && error.Contains("not allowed", StringComparison.OrdinalIgnoreCase), error);
        return Str(tool, "status") is { } status && status != "success"
            ? new(false, false, Str(tool, "error") ?? status)
            : new(true, false, null);
    }

    /// <summary>The cited source ids in citation order, without duplicates: <c>references</c> by citation number,
    /// else <c>citations</c> by key, else <c>sources_used</c>.</summary>
    internal static IReadOnlyList<string> CitedIds(JsonObject tool)
    {
        IEnumerable<string?> ids = [];
        if (tool["references"] is JsonArray refs && refs.Count > 0)
            ids = refs.OfType<JsonObject>()
                .OrderBy(r => r["citation_number"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : int.MaxValue)
                .Select(r => Str(r, "source_id"));
        else if (tool["citations"] is JsonObject cites && cites.Count > 0)
            ids = cites.OrderBy(kv => int.TryParse(kv.Key, out var n) ? n : int.MaxValue)
                .Select(kv => kv.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);
        else if (tool["sources_used"] is JsonArray used)
            ids = used.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);
        return ids.OfType<string>().Where(s => s.Length > 0).Distinct().ToList();
    }

    /// <summary>Calls one tool. Returns the tool's JSON object, or null with the error (<c>timeout</c> on time out).</summary>
    private async Task<(JsonObject? Tool, string? Error)> CallAsync(string tool, JsonObject args, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        var payload = new JsonObject { ["server_id"] = server, ["name"] = tool, ["arguments"] = args };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ProxyRoot(baseUrl)}/mcp-rest/tools/call")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", apiKey) },
        };
        if (assistantName?.Invoke()?.Trim() is { Length: > 0 } name)
            request.Headers.TryAddWithoutValidation(LiteLlmClient.AssistantNameHeader, Uri.EscapeDataString(name));
        string body;
        int status;
        try
        {
            using var response = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "timeout");
        }
        catch (HttpRequestException e)
        {
            return (null, $"unreachable: {e.Message}");
        }
        if (status != 200) return (null, $"HTTP {status}: {(body.Length > 200 ? body[..200] : body)}");
        try
        {
            return ParseToolResult(body) is { } parsed ? (parsed, null) : (null, "unexpected reply");
        }
        catch (JsonException)
        {
            return (null, "invalid JSON");
        }
    }

    /// <summary>The tool's JSON from an MCP call result: <c>structuredContent</c>, else the JSON in
    /// <c>content[0].text</c>, else the body itself when it already is the tool's object.</summary>
    internal static JsonObject? ParseToolResult(string body)
    {
        if (JsonNode.Parse(body) is not JsonObject root) return null;
        if (root["structuredContent"] is JsonObject structured) return structured;
        if (root["content"] is JsonArray content)
            foreach (var item in content.OfType<JsonObject>())
                if (Str(item, "text") is { } text && text.TrimStart().StartsWith('{') && JsonNode.Parse(text) is JsonObject inner)
                    return inner;
        return root.ContainsKey("status") ? root : null;
    }

    private static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
}
