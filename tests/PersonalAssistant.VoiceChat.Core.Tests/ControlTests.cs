using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Records what the tools asked for; refuses what the window would refuse.</summary>
internal sealed class FakeController : IAssistantController
{
    public ControlState State = new()
    {
        Mode = "answer", Chunking = "sentences", ChunkingOptions = ["sentences", "first-rest", "whole"],
        Voice = "v1", Voices = [new ControlVoice("v1", "female-standard"), new ControlVoice("v2", "Male-standard")],
        Listening = "off", Relay = true, Speak = true,
    };
    public readonly List<string> Calls = [];
    public ControlOptions? LastOptions;
    public byte[]? LastWav;
    public AudioInjection? LastInjection;
    public TaskCompletionSource<QuestionResult> Answer = new();

    public Task<ControlState> GetStateAsync(CancellationToken ct) { Calls.Add("state"); return Task.FromResult(State); }

    public Task<ControlState> SetOptionsAsync(ControlOptions options, CancellationToken ct)
    {
        Calls.Add("options");
        if (options.Voice is { } v && State.Voices.All(x => x.Id != v && x.Name != v))
            throw new ControlException($"voice \"{v}\" is not offered.");
        LastOptions = options;
        State = State with { Relay = options.Relay ?? State.Relay };
        return Task.FromResult(State);
    }

    public Task<QuestionTicket> AskTextAsync(string question, CancellationToken ct)
    {
        Calls.Add("text:" + question);
        return Task.FromResult(new QuestionTicket("q1", Answer.Task));
    }

    public Task<QuestionTicket> AskAudioAsync(byte[] wav, AudioInjection injection, CancellationToken ct)
    {
        Calls.Add("audio");
        LastWav = wav;
        LastInjection = injection;
        return Task.FromResult(new QuestionTicket("q2", Answer.Task));
    }

    public Task<ControlState> StopAsync(CancellationToken ct) { Calls.Add("stop"); return Task.FromResult(State); }
    public Task<ControlState> NewConversationAsync(CancellationToken ct) { Calls.Add("new"); return Task.FromResult(State); }

    public Task<HistoryPage> GetHistoryAsync(int limit, CancellationToken ct)
    {
        Calls.Add($"history:{limit}");
        return Task.FromResult(new HistoryPage
        {
            ConversationId = "c1", Title = "Q",
            Entries = [new HistoryItem { Kind = "exchange", Number = 1, Question = "Q", Answer = "A", FromControl = true, HasQuestionAudio = true }],
        });
    }

    public Task<IReadOnlyList<ConversationInfo>> ListConversationsAsync(CancellationToken ct)
    {
        Calls.Add("conversations");
        IReadOnlyList<ConversationInfo> list =
        [
            new ConversationInfo { Id = "c2", Title = "Récente", Exchanges = 1, Current = true, LastUsed = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero) },
            new ConversationInfo { Id = "c1", Title = "Ancienne", Exchanges = 3, LastUsed = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero) },
        ];
        return Task.FromResult(list);
    }
}

public sealed class ControlEventLogTests
{
    [Fact]
    public async Task Events_are_numbered_in_order_and_read_after_a_number()
    {
        var log = new ControlEventLog();
        log.Append("a");
        log.Append("b", new { x = 1 });
        log.Append("c");
        var page = await log.ReadAsync(1, 0, 100, default);
        Assert.Equal(["b", "c"], page.Events.Select(e => e.Type));
        Assert.Equal([2L, 3L], page.Events.Select(e => e.Seq));
        Assert.Equal(3, page.LastSeq);
        Assert.False(page.Missed);
        Assert.Equal(2, (await log.ReadAsync(0, 0, 2, default)).Events.Count);
    }

    [Fact]
    public async Task A_wait_is_released_by_the_next_event()
    {
        var log = new ControlEventLog();
        var read = log.ReadAsync(0, 10_000, 10, default);
        await Task.Delay(50);
        Assert.False(read.IsCompleted);
        log.Append("x");
        var page = await read.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("x", Assert.Single(page.Events).Type);
    }

    [Fact]
    public async Task A_wait_times_out_empty_and_is_capped_at_30_s()
    {
        var time = new FakeTimeProvider();
        var log = new ControlEventLog(time: time);
        var read = log.ReadAsync(0, 120_000, 10, default);
        time.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(20);
        Assert.False(read.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(2));
        var page = await read.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(page.Events);
        Assert.False(page.Missed);
    }

    [Fact]
    public async Task Evicted_events_are_reported_as_missed()
    {
        var log = new ControlEventLog(capacity: 3);
        for (var i = 0; i < 10; i++) log.Append("e" + i);
        var page = await log.ReadAsync(2, 0, 100, default);
        Assert.True(page.Missed);
        Assert.Equal([8L, 9L, 10L], page.Events.Select(e => e.Seq));
        Assert.False((await log.ReadAsync(8, 0, 100, default)).Missed);
    }

    [Fact]
    public async Task Concurrent_writers_get_unique_numbers()
    {
        var log = new ControlEventLog(capacity: 10_000);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 500; i++) log.Append("w");
        })));
        var all = new List<ControlEvent>();
        long after = 0;
        while (true)
        {
            var page = await log.ReadAsync(after, 0, 500, default);
            if (page.Events.Count == 0) break;
            all.AddRange(page.Events);
            after = page.Events[^1].Seq;
        }
        Assert.Equal(4000, all.Count);
        Assert.Equal(Enumerable.Range(1, 4000).Select(i => (long)i), all.Select(e => e.Seq));
    }
}

public sealed class ControlServerTests : IAsyncLifetime
{
    private const string Token = "s3cret-token";
    private readonly FakeController _app = new();
    private readonly ControlEventLog _events = new();
    private readonly List<string> _log = [];
    private ControlServer _server = null!;

    public async Task InitializeAsync() =>
        _server = await ControlServer.StartAsync(0, Token, _app, _events, l => { lock (_log) _log.Add(l); });

    public async Task DisposeAsync() => await _server.DisposeAsync();

    private Task<McpClient> Connect(string token = Token) => McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
    {
        Endpoint = _server.Endpoint,
        TransportMode = HttpTransportMode.StreamableHttp,
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
    }));

    private static JsonElement Json(CallToolResult r)
    {
        if (r.StructuredContent is { } s) return JsonSerializer.SerializeToElement(s);
        var text = Assert.IsType<TextContentBlock>(r.Content[0]).Text;
        return JsonDocument.Parse(text).RootElement;
    }

    private static string Text(CallToolResult r) => string.Join("", r.Content.OfType<TextContentBlock>().Select(c => c.Text));

    [Fact]
    public async Task Requests_without_the_right_token_get_401_and_reach_no_tool()
    {
        using var http = new HttpClient();
        var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"stop","arguments":{}}}""",
            System.Text.Encoding.UTF8, "application/json");
        var none = await http.PostAsync(_server.Endpoint, body);
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);

        using var wrong = new HttpRequestMessage(HttpMethod.Post, _server.Endpoint) { Content = body };
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "other");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(wrong)).StatusCode);
        Assert.Empty(_app.Calls);
    }

    [Fact]
    public async Task The_right_token_lists_every_tool()
    {
        await using var client = await Connect();
        var names = (await client.ListToolsAsync()).Select(t => t.Name).Order();
        Assert.Equal(["ask_audio", "ask_text", "get_events", "get_history", "get_state", "list_conversations", "new_conversation", "set_options", "stop"], names);
    }

    [Fact]
    public async Task It_listens_on_loopback_only()
    {
        Assert.Equal("127.0.0.1", _server.Endpoint.Host);
        var lan = Dns.GetHostAddresses(Dns.GetHostName())
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan is null) return; // no other interface on this machine
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var ex = await Assert.ThrowsAnyAsync<SocketException>(() => socket.ConnectAsync(lan, _server.Endpoint.Port));
        Assert.Equal(SocketError.ConnectionRefused, ex.SocketErrorCode);
    }

    [Fact]
    public async Task A_taken_port_throws()
    {
        await Assert.ThrowsAnyAsync<IOException>(() =>
            ControlServer.StartAsync(_server.Endpoint.Port, Token, _app, _events));
    }

    [Fact]
    public async Task Get_state_returns_the_state_without_secrets()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("get_state");
        Assert.NotEqual(true, r.IsError);
        var json = Json(r);
        Assert.Equal("answer", json.GetProperty("mode").GetString());
        Assert.Equal(2, json.GetProperty("voices").GetArrayLength());
        Assert.DoesNotContain(Token, json.GetRawText());
        Assert.Contains(_log, l => l.Contains("get_state"));
    }

    [Fact]
    public async Task Set_options_passes_only_what_was_given()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["relay"] = false, ["mode"] = "Répondre" });
        Assert.NotEqual(true, r.IsError);
        Assert.False(Json(r).GetProperty("relay").GetBoolean());
        Assert.Equal(PipelineMode.Answer, _app.LastOptions!.Mode);
        Assert.False(_app.LastOptions.Relay);
        Assert.Null(_app.LastOptions.Speak);
        Assert.Null(_app.LastOptions.Voice);
        Assert.Null(_app.LastOptions.Face);
    }

    [Fact]
    public async Task Set_options_passes_the_face_option()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["face"] = false });
        Assert.NotEqual(true, r.IsError);
        Assert.False(_app.LastOptions!.Face);
        Assert.Null(_app.LastOptions.Relay);
        var tools = await client.ListToolsAsync();
        var schema = tools.Single(t => t.Name == "set_options").JsonSchema.GetRawText();
        Assert.Contains("\"face\"", schema);
        Assert.Contains("face", ControlTools.OptionNames);
        Assert.True(Json(await client.CallToolAsync("get_state")).TryGetProperty("face", out _));
    }

    [Fact]
    public async Task Invalid_options_are_refused_with_their_name_and_change_nothing()
    {
        await using var client = await Connect();
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["mode"] = "dictée", ["relay"] = false });
        Assert.True(bad.IsError);
        Assert.Contains("mode", Text(bad));
        Assert.DoesNotContain("options", _app.Calls);

        var voice = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice"] = "Robot" });
        Assert.True(voice.IsError);
        Assert.Contains("Robot", Text(voice));
        Assert.Null(_app.LastOptions);

        var unknown = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["relay"] = false, ["web-search"] = false });
        Assert.True(unknown.IsError);
        Assert.Contains("web-search", Text(unknown));
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Ask_text_returns_at_once_or_waits_for_the_answer()
    {
        await using var client = await Connect();
        var submitted = Json(await client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = " Bonjour ? " }));
        Assert.Equal("submitted", submitted.GetProperty("status").GetString());
        Assert.Contains("text:Bonjour ?", _app.Calls);

        var waiting = client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = "Et ensuite ?", ["wait"] = true }).AsTask();
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        _app.Answer.SetResult(new QuestionResult { Id = "q1", Status = "completed", Question = "Et ensuite ?", Answer = "Voilà.", Stats = new AnswerStats { FirstTokenMs = 321 } });
        var done = Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.Equal("Voilà.", done.GetProperty("answer").GetString());
        Assert.Equal(321, done.GetProperty("stats").GetProperty("firstTokenMs").GetDouble());
    }

    [Fact]
    public async Task Ask_text_refuses_an_empty_question()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = "  " });
        Assert.True(r.IsError);
        Assert.Empty(_app.Calls);
    }

    [Fact]
    public async Task Ask_audio_reads_a_file_or_base64_and_checks_its_arguments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"control-{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        try
        {
            await using var client = await Connect();
            var r = await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["path"] = path, ["as"] = "microphone" });
            Assert.NotEqual(true, r.IsError);
            Assert.Equal([1, 2, 3], _app.LastWav);
            Assert.Equal(AudioInjection.Microphone, _app.LastInjection);

            await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["wav_base64"] = Convert.ToBase64String([9, 9]) });
            Assert.Equal([9, 9], _app.LastWav);
            Assert.Equal(AudioInjection.Recording, _app.LastInjection);

            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?>())).IsError);
            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["path"] = path + ".missing" })).IsError);
            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["path"] = path, ["as"] = "speaker" })).IsError);
            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["wav_base64"] = "%%%" })).IsError);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Stop_new_conversation_and_history_reach_the_app()
    {
        await using var client = await Connect();
        await client.CallToolAsync("stop");
        await client.CallToolAsync("new_conversation");
        var history = Json(await client.CallToolAsync("get_history", new Dictionary<string, object?> { ["limit"] = 5 }));
        Assert.Equal(["stop", "new", "history:5"], _app.Calls);
        Assert.Equal("c1", history.GetProperty("conversationId").GetString());
        Assert.Equal("Q", history.GetProperty("title").GetString());
        var first = history.GetProperty("entries")[0];
        Assert.True(first.GetProperty("fromControl").GetBoolean());
        Assert.True(first.GetProperty("hasQuestionAudio").GetBoolean());
        Assert.False(first.GetProperty("hasAnswerAudio").GetBoolean());
    }

    [Fact]
    public async Task List_conversations_gives_the_most_recent_first_with_the_current_one()
    {
        await using var client = await Connect();
        var result = Json(await client.CallToolAsync("list_conversations"));
        var list = result.ValueKind == JsonValueKind.Array ? result : result.GetProperty("result");
        Assert.Equal(["c2", "c1"], list.EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.True(list[0].GetProperty("current").GetBoolean());
        Assert.False(list[1].GetProperty("current").GetBoolean());
        Assert.Equal(3, list[1].GetProperty("exchanges").GetInt32());
        Assert.Equal(["conversations"], _app.Calls);
    }

    [Fact]
    public async Task Get_events_waits_for_new_events()
    {
        await using var client = await Connect();
        _events.Append("question", new { text = "Q" });
        var page = Json(await client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = 0 }));
        Assert.Equal("question", page.GetProperty("events")[0].GetProperty("type").GetString());
        var last = page.GetProperty("lastSeq").GetInt64();

        var waiting = client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = last, ["wait_ms"] = 10_000 }).AsTask();
        await Task.Delay(100);
        _events.Append("answer_text", new { text = "Bon" });
        var next = Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("answer_text", next.GetProperty("events")[0].GetProperty("type").GetString());
    }
}
