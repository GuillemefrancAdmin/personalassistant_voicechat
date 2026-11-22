using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PersonalAssistant.VoiceChat.Core.Tests.Fakes;

/// <summary>HTTP handler that answers each request through a delegate and records the request bodies.</summary>
public sealed class FakeHandler(Func<FakeRequest, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    private readonly List<FakeRequest> _requests = [];
    public IReadOnlyList<FakeRequest> Requests { get { lock (_requests) return _requests.ToList(); } }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var fake = new FakeRequest(request.RequestUri!, request.Headers.Authorization?.ToString(), body, headers);
        lock (_requests) _requests.Add(fake);
        return await respond(fake, ct);
    }
}

public sealed record FakeRequest(Uri Uri, string? Authorization, string Body, IReadOnlyDictionary<string, string>? Headers = null)
{
    public string? Header(string name) => Headers is not null && Headers.TryGetValue(name, out var v) ? v : null;
    public JsonObject Json => JsonNode.Parse(Body)!.AsObject();
    public bool IsStream => Json["stream"]?.GetValue<bool>() == true;
    public string Model => Json["model"]!.GetValue<string>();
    public string? System => Json["messages"]!.AsArray().FirstOrDefault(m => m!["role"]!.GetValue<string>() == "system")?["content"]?.GetValue<string>();
    public bool HasAudio => Body.Contains("\"input_audio\"");
}

public static class Responses
{
    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage PlainText(HttpStatusCode status, string text) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };

    /// <summary>Non-streaming completion body.</summary>
    public static HttpResponseMessage Completion(string text, int completionTokens = 5) => Json(HttpStatusCode.OK,
        JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { role = "assistant", content = text } } },
            usage = new { prompt_tokens = 100, completion_tokens = completionTokens },
        }));

    public static HttpResponseMessage Stream(ScriptedStream stream) =>
        new(HttpStatusCode.OK) { Content = new StreamContent(stream) };

    public static string DeltaLine(string content) =>
        "data: " + JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { content } } } }) + "\n\n";

    public static string UsageLine(int prompt, int completion) =>
        "data: " + JsonSerializer.Serialize(new { choices = Array.Empty<object>(), usage = new { prompt_tokens = prompt, completion_tokens = completion } }) + "\n\n";

    public const string DoneLine = "data: [DONE]\n\n";

    /// <summary>Stream steps for the given deltas, then usage and [DONE].</summary>
    public static object[] Sse(IEnumerable<string> deltas, int completionTokens = 0) =>
        [.. deltas.Select(DeltaLine), UsageLine(50, completionTokens == 0 ? deltas.Count() : completionTokens), DoneLine];
}

/// <summary>Read-only stream driven by a script. Each step is either a string (returned by
/// one Read call) or a <see cref="Func{Task}"/> run when the reader asks for the next data,
/// which makes timing-sensitive tests deterministic.</summary>
public sealed class ScriptedStream(params object[] steps) : Stream
{
    private readonly Queue<object> _steps = new(steps);
    private byte[] _current = [];
    private int _offset;
    public bool Disposed { get; private set; }
    /// <summary>When set, Read blocks after the script ends until cancelled (an endless stream).</summary>
    public bool HangAtEnd { get; init; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        while (_offset >= _current.Length)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            if (_steps.Count == 0)
            {
                if (!HangAtEnd) return 0;
                await Task.Delay(Timeout.Infinite, ct);
            }
            switch (_steps.Dequeue())
            {
                case string s: _current = Encoding.UTF8.GetBytes(s); _offset = 0; break;
                case Func<Task> f: await f(); break;
                case Action a: a(); break;
            }
        }
        var n = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsMemory(_offset, n).CopyTo(buffer);
        _offset += n;
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
