using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Network;
using PersonalAssistant.VoiceChat.Core.Text;

namespace PersonalAssistant.VoiceChat.Core.Llm;

/// <param name="Memories">The long-term memories the proxy gave the model for this request (its response headers); null when
/// the client did not ask or there were none.</param>
public sealed record CompletionResult(string Text, TokenUsage Usage, double ElapsedMs, IReadOnlyList<UsedMemory>? Memories = null);

/// <summary>OpenAI-compatible chat completions through the LiteLLM proxy.</summary>
/// <param name="assistantName">The assistant's current name, sent with every request as <see cref="AssistantNameHeader"/>
/// (the proxy files the NotebookLM notebooks the assistant creates into a collection of that name). Null or blank: not sent.</param>
public sealed class LiteLlmClient(HttpClient http, string baseUrl, string apiKey, Func<string?>? assistantName = null)
{
    /// <summary>The assistant's name, percent-encoded UTF-8 (header values must be ASCII).</summary>
    public const string AssistantNameHeader = "X-Assistant-Name";

    private Uri Endpoint => new($"{baseUrl.TrimEnd('/')}/chat/completions");

    private HttpRequestMessage Request(JsonObject payload, IReadOnlyDictionary<string, string>? headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", apiKey) },
        };
        if (headers is not null)
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        if (assistantName?.Invoke()?.Trim() is { Length: > 0 } assistant)
            request.Headers.TryAddWithoutValidation(AssistantNameHeader, Uri.EscapeDataString(assistant));
        return request;
    }

    /// <summary>Non-streaming completion, with optional extra request headers. Throws <see cref="ModelException"/> on failure.</summary>
    public async Task<CompletionResult> CompleteAsync(JsonObject payload, CancellationToken ct, IReadOnlyDictionary<string, string>? headers = null)
    {
        var t0 = Stopwatch.GetTimestamp();
        using var response = await SendAsync(payload, HttpCompletionOption.ResponseContentRead, headers, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content");
            var text = (content.ValueKind == JsonValueKind.String ? content.GetString() : null) ?? "";
            TokenUsage usage = new(null, null);
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                usage = new TokenUsage(SseLineParser.GetInt(u, "prompt_tokens"), SseLineParser.GetInt(u, "completion_tokens"));
            return new CompletionResult(text.Trim(), usage, Timing.MsSince(t0), MemoryHeaders.From(response) is { Count: > 0 } memories ? memories : null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new ModelException($"LiteLLM: unexpected response: {Truncate(body)}", e, failure: ModelFailure.BadReply);
        }
    }

    /// <summary>Opens a streaming completion, with optional extra request headers (such as
    /// <see cref="MemoryHeaders.Cite"/>). Throws <see cref="ModelException"/> when LiteLLM
    /// is unreachable or answers with a non-200 status.</summary>
    public async Task<ChatStream> OpenStreamAsync(JsonObject payload, CancellationToken ct, IReadOnlyDictionary<string, string>? headers = null)
    {
        var response = await SendAsync(payload, HttpCompletionOption.ResponseHeadersRead, headers, ct).ConfigureAwait(false);
        try
        {
            var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return new ChatStream(response, body);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        JsonObject payload, HttpCompletionOption option, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            using var request = Request(payload, headers);
            response = await http.SendAsync(request, option, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            var message = NetworkErrorHelper.DescribeNetworkError(e, Endpoint.ToString(), "LiteLLM");
            throw new ModelException(message, e, (int?)e.StatusCode, ModelFailure.Unreachable);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            var message = NetworkErrorHelper.DescribeNetworkError(e, Endpoint.ToString(), "LiteLLM");
            throw new ModelException(message, e, failure: ModelFailure.Timeout);
        }
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var message = ErrorMessage(body);
            Trace.WriteLine($"[LiteLLM {(int)response.StatusCode}] {message}");
            throw new ModelException($"LiteLLM {(int)response.StatusCode}: {message}", statusCode: (int)response.StatusCode);
        }
    }

    /// <summary><c>error.message</c> from a JSON error body, else the raw body.</summary>
    internal static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                && err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                return msg.GetString()!;
        }
        catch (JsonException) { }
        return body;
    }

    private static string Truncate(string s) => s.Length <= 300 ? s : s[..300] + "…";
}

/// <summary>An open streaming response; disposing it closes the connection.</summary>
public sealed class ChatStream(HttpResponseMessage response, Stream body) : IAsyncDisposable
{
    /// <summary>The long-term memories the proxy gave the model for this answer (none when it reported none).</summary>
    public IReadOnlyList<UsedMemory> Memories { get; } = MemoryHeaders.From(response);

    /// <summary>The notebooks the proxy reports in its response header as created for this answer (none when it reported none).</summary>
    public IReadOnlyList<Notebooks.CreatedNotebook> CreatedNotebooks { get; } =
        response.Headers.TryGetValues(Notebooks.CreatedNotebooks.Header, out var values)
            ? [.. values.SelectMany(Notebooks.CreatedNotebooks.Parse)]
            : [];

    public async IAsyncEnumerable<SseChunk> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        // Disposing the response on cancellation unblocks a pending read on any transport.
        await using var _ = ct.Register(response.Dispose);
        using var reader = new StreamReader(body, Encoding.UTF8);
        while (true)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (ct.IsCancellationRequested && e is not OperationCanceledException)
            {
                throw new OperationCanceledException(ct);
            }
            if (line is null) yield break;
            if (SseLineParser.Parse(line) is { } chunk) yield return chunk;
        }
    }

    public ValueTask DisposeAsync()
    {
        response.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal static class Timing
{
    public static double MsSince(long startTimestamp) =>
        Math.Round(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, 1);

    public static double MsBetween(long start, long end) =>
        Math.Round(Stopwatch.GetElapsedTime(start, end).TotalMilliseconds, 1);
}
