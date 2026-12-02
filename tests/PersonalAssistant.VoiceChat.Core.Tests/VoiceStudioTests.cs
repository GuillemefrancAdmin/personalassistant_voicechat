using System.Net;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using PersonalAssistant.VoiceChat.Core.Tts;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class VoiceStudioClientTests
{
    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string>();
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static VoiceStudioClient Client(FakeHandler h, AppSettings? s = null, TimeSpan? busyWait = null) =>
        new(new HttpClient(h), s ?? Settings(), busyWait, TimeSpan.FromMilliseconds(10));

    private static HttpResponseMessage Pcm(params short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), samples[i]);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    }

    [Fact]
    public async Task Voices_profiles_first_then_sorted_by_name()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"voices":[
              {"id":"alloy","name":"alloy","type":"openai_alias"},
              {"voice_id":"p2","name":"zoé","type":"profile","language":"French"},
              {"id":"p1","name":"Narrateur","type":"profile","language":"French"},
              {"name":"no id"},
              {"id":"echo","type":"openai_alias"}
            ]}
            """)));
        var list = await Client(h).ListVoicesAsync(default);
        Assert.Equal(["p1", "p2", "alloy", "echo"], list.Voices.Select(v => v.Id));
        Assert.Equal("Narrateur (French)", list.Voices[0].Display);
        Assert.Equal("echo", list.Voices[3].Name);
        Assert.Equal("default", list.Default);
        Assert.Equal("http://localaitools:4000/v1/audio/voices", h.Requests[0].Uri.ToString()); // through the proxy
        Assert.Null(h.Requests[0].Authorization);
    }

    [Theory]
    [InlineData("""{"error":{"message":"bad key"}}""", "Voice Studio 401: bad key")]
    [InlineData("""{"error":"bad key"}""", "Voice Studio 401: bad key")]
    [InlineData("""{"detail":"bad key"}""", "Voice Studio 401: bad key")]
    [InlineData("plain failure", "Voice Studio 401: plain failure")]
    public async Task Voice_errors_are_mapped(string body, string expected)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.Unauthorized, body)));
        var e = await Assert.ThrowsAsync<VoiceStudioException>(() => Client(h).ListVoicesAsync(default));
        Assert.Equal(expected, e.Message);
    }

    [Fact]
    public async Task Unreachable_is_reported()
    {
        var h = new FakeHandler((_, _) => throw new HttpRequestException("Connection refused"));
        var e = await Assert.ThrowsAsync<VoiceStudioException>(() => Client(h).SynthesizeAsync("Bonjour.", null, default));
        Assert.Equal("Voice Studio unreachable: Connection refused", e.Message);
    }

    [Fact]
    public async Task Stale_connection_is_retried_once()
    {
        var calls = 0;
        var h = new FakeHandler((_, _) => ++calls == 1
            ? throw new HttpRequestException("An error occurred while sending the request.", new IOException("Connection reset"))
            : Task.FromResult(Pcm(1, 2)));
        Assert.Equal(2, (await Client(h).SynthesizeAsync("Bonjour.", null, default)).Length);
        Assert.Equal(2, h.Requests.Count);
        Assert.Equal(h.Requests[0].Body, h.Requests[1].Body);
    }

    [Fact]
    public async Task Default_payload_and_pcm_conversion()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Pcm(0, 16384, -32768)));
        var samples = await Client(h).SynthesizeAsync("[Sigh] Bonjour.", null, default);
        Assert.Equal([0f, 0.5f, -1f], samples);
        var json = h.Requests[0].Json;
        Assert.Equal("voicestudio-tts", json["model"]!.GetValue<string>());
        Assert.Equal("default", json["voice"]!.GetValue<string>());
        Assert.Equal("[sigh] Bonjour.", json["input"]!.GetValue<string>());
        Assert.Equal("pcm", json["response_format"]!.GetValue<string>());
        Assert.Equal("audio", json["stream_format"]!.GetValue<string>());
        Assert.Equal("fr", json["language"]!.GetValue<string>());
        Assert.Equal(42, json["seed"]!.GetValue<int>());
        Assert.False(json.ContainsKey("num_step"));
        // Speech goes through the LiteLLM endpoint (its base URL ends in /v1).
        Assert.Equal("http://localaitools:4000/v1/audio/speech", h.Requests[0].Uri.ToString());
        Assert.Null(h.Requests[0].Authorization); // no LiteLLM key set
    }

    [Fact]
    public async Task Optional_fields_and_litellm_key()
    {
        var s = Settings(v =>
        {
            v["LITELLM_API_KEY"] = "proxy-key";
            v["VOICE_STUDIO_API_KEY"] = "ignored";
            v["VOICE_STUDIO_NUM_STEP"] = "32";
            v["VOICE_STUDIO_SEED"] = "";
            v["VOICE_STUDIO_LANGUAGE"] = "";
        });
        var h = new FakeHandler((_, _) => Task.FromResult(Pcm(1)));
        await Client(h, s).SynthesizeAsync("Salut.", "Narrateur", default);
        var json = h.Requests[0].Json;
        Assert.Equal("Narrateur", json["voice"]!.GetValue<string>());
        Assert.Equal(32, json["num_step"]!.GetValue<int>());
        Assert.False(json.ContainsKey("seed"));
        Assert.False(json.ContainsKey("language"));
        Assert.Equal("Bearer proxy-key", h.Requests[0].Authorization);
    }

    [Fact]
    public async Task Voice_list_goes_to_the_voices_address_without_the_proxy_key()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """{"voices":[]}""")));
        var c = Client(h, Settings(v => { v["LITELLM_API_KEY"] = "proxy-key"; v["VOICE_STUDIO_VOICES_URL"] = "http://100.1.2.3:3900/"; }));
        await c.ListVoicesAsync(default);
        Assert.Equal("http://100.1.2.3:3900/v1/audio/voices", h.Requests[0].Uri.ToString());
        Assert.Null(h.Requests[0].Authorization);

        c.VoicesUrl = "http://other:3900"; // an agent's voices_url applies from the next load
        await c.ListVoicesAsync(default);
        Assert.Equal("http://other:3900/v1/audio/voices", h.Requests[1].Uri.ToString());

        // Voice Studio's own key, when set, goes with a voice list read from Voice Studio only.
        var keyed = Client(h, Settings(v => { v["LITELLM_API_KEY"] = "proxy-key"; v["VOICE_STUDIO_VOICES_API_KEY"] = "vs-key"; v["VOICE_STUDIO_VOICES_URL"] = "http://100.1.2.3:3900"; }));
        await keyed.ListVoicesAsync(default);
        Assert.Equal("Bearer vs-key", h.Requests[2].Authorization);

        // Through the proxy (no VOICE_STUDIO_VOICES_URL): the LiteLLM key, never Voice Studio's.
        var proxied = Client(h, Settings(v => { v["LITELLM_API_KEY"] = "proxy-key"; v["VOICE_STUDIO_VOICES_API_KEY"] = "vs-key"; }));
        await proxied.ListVoicesAsync(default);
        Assert.Equal("http://localaitools:4000/v1/audio/voices", h.Requests[^1].Uri.ToString());
        Assert.Equal("Bearer proxy-key", h.Requests[^1].Authorization);
        await keyed.SynthesizeAsync("Bonjour.", null, default);
        Assert.Equal("Bearer proxy-key", h.Requests[^1].Authorization);
    }

    [Theory]
    [InlineData(400, """{"error":{"message":"Invalid model name passed in model=omnivoice"}}""", "Voice Studio 400: Invalid model name passed in model=omnivoice")]
    [InlineData(500, """{"error":{"message":"litellm.InternalServerError: connection refused"}}""", "Voice Studio 500: litellm.InternalServerError: connection refused")]
    public async Task Proxy_errors_keep_the_voice_studio_wording(int status, string body, string expected)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json((HttpStatusCode)status, body)));
        var e = await Assert.ThrowsAsync<VoiceStudioException>(() => Client(h).SynthesizeAsync("Bonjour.", null, default));
        Assert.Equal(expected, e.Message);
    }

    [Fact]
    public async Task Empty_text_after_normalization_is_not_sent()
    {
        var h = new FakeHandler((_, _) => throw new InvalidOperationException("not called"));
        Assert.Empty(await Client(h).SynthesizeAsync("  [music] ", null, default));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Busy_then_free_succeeds()
    {
        var calls = 0;
        var h = new FakeHandler((_, _) => Task.FromResult(++calls <= 2
            ? Json(HttpStatusCode.TooManyRequests, """{"detail":"busy"}""")
            : Pcm(100)));
        var samples = await Client(h).SynthesizeAsync("Bonjour.", null, default);
        Assert.Single(samples);
        Assert.Equal(3, h.Requests.Count);
    }

    [Fact]
    public async Task Busy_past_deadline_reports_error()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.TooManyRequests, """{"detail":"busy"}""")));
        // One request costs tens of ms on a loaded runner, so a 100 ms wait left room for only two
        // attempts and the retry count became a coin toss. A second keeps the deadline test and gives room.
        var e = await Assert.ThrowsAsync<VoiceStudioException>(
            () => Client(h, busyWait: TimeSpan.FromSeconds(1)).SynthesizeAsync("Bonjour.", null, default));
        Assert.Equal("Voice Studio 429: busy", e.Message);
        Assert.True(h.Requests.Count >= 3, $"only {h.Requests.Count} attempts before the deadline");
    }

    [Fact]
    public async Task Cancellation_closes_the_response()
    {
        using var cts = new CancellationTokenSource();
        var stream = new ScriptedStream("\0\0") { HangAtEnd = true };
        var h = new FakeHandler((_, _) => Task.FromResult(Stream(stream)));
        var task = Client(h).SynthesizeAsync("Bonjour.", null, cts.Token);
        await Task.Delay(50);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(stream.Disposed);
    }
}

/// <summary>Allowed voices (VOICE_STUDIO_VOICES), port of tests_py/test_voices.py.</summary>
public class AllowedVoicesTests
{
    private static readonly VoiceInfo[] Voices =
    [
        new("3e46a72a", "Male-standard", "profile", "Auto"),
        new("b55cfbdd", "female-standard", "profile", "Auto"),
        new("demo0001", "Demo Voice", "profile", "English"),
        new("alloy", "alloy", "openai_alias", ""),
    ];

    private static AppSettings Settings(string voices = "", string voice = "default") => AppSettings.FromValues(
        new Dictionary<string, string> { ["VOICE_STUDIO_VOICES"] = voices, ["VOICE_STUDIO_VOICE"] = voice });

    [Fact]
    public void No_list_keeps_every_voice()
    {
        var list = VoiceList.Filter(Voices, [], "alloy");
        Assert.Equal(Voices, list.Voices);
        Assert.Equal("alloy", list.Default);
        Assert.Null(list.AllowedIds);
    }

    [Fact]
    public void Keeps_wanted_voices_in_wanted_order()
    {
        var list = VoiceList.Filter(Voices, ["female-standard", "Male-standard"], "3e46a72a");
        Assert.Equal(["female-standard", "Male-standard"], list.Voices.Select(v => v.Name));
        Assert.Equal("3e46a72a", list.Default);
    }

    [Fact]
    public void Match_by_id_and_name_ignoring_case()
    {
        var list = VoiceList.Filter(Voices, ["MALE-STANDARD", "b55cfbdd", "male-standard"], "x");
        Assert.Equal(["3e46a72a", "b55cfbdd"], list.Voices.Select(v => v.Id));
    }

    [Fact]
    public void Default_outside_list_becomes_first_allowed() =>
        Assert.Equal("b55cfbdd", VoiceList.Filter(Voices, ["female-standard", "Male-standard"], "alloy").Default);

    [Fact]
    public void None_found_falls_back_to_all()
    {
        var list = VoiceList.Filter(Voices, ["nope"], "alloy");
        Assert.Equal(Voices, list.Voices);
        Assert.Equal("alloy", list.Default);
        Assert.True(list.IsAllowed("demo0001"));
    }

    [Fact]
    public void Synthesis_voice_is_restricted()
    {
        var s = Settings("female-standard,Male-standard", "3e46a72a");
        var list = VoiceList.Filter(Voices, s.VoiceStudioVoices, s.VoiceStudioVoice);
        Assert.Equal("b55cfbdd", VoiceList.ResolveVoice(list, "b55cfbdd", s));
        Assert.Equal("3e46a72a", VoiceList.ResolveVoice(list, "alloy", s));
        Assert.Equal("3e46a72a", VoiceList.ResolveVoice(list, null, s));
        // Voice Studio down: the configured default.
        Assert.Equal("3e46a72a", VoiceList.ResolveVoice(null, "alloy", s));
    }

    [Fact]
    public void Synthesis_voice_unrestricted_without_list()
    {
        var s = Settings();
        Assert.Equal("alloy", VoiceList.ResolveVoice(null, "alloy", s));
        Assert.Equal("default", VoiceList.ResolveVoice(null, "", s));
    }

    [Fact]
    public async Task List_request_applies_the_setting()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"voices":[
              {"id":"alloy","name":"alloy","type":"openai_alias"},
              {"id":"b55cfbdd","name":"female-standard","type":"profile"},
              {"id":"3e46a72a","name":"Male-standard","type":"profile"}
            ]}
            """)));
        var list = await new VoiceStudioClient(new HttpClient(h), Settings("female-standard,Male-standard"))
            .ListVoicesAsync(default);
        Assert.Equal(["b55cfbdd", "3e46a72a"], list.Voices.Select(v => v.Id));
        Assert.Equal("b55cfbdd", list.Default);
    }
}
