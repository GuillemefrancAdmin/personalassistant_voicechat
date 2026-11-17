using System.Net;
using Gemma4Transcribe.Core.Configuration;
using Gemma4Transcribe.Core.Tests.Fakes;
using Gemma4Transcribe.Core.Tts;
using static Gemma4Transcribe.Core.Tests.Fakes.Responses;

namespace Gemma4Transcribe.Core.Tests;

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
        Assert.Equal("http://localaitools:3900/v1/audio/voices", h.Requests[0].Uri.ToString());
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
        Assert.Equal("omnivoice", json["model"]!.GetValue<string>());
        Assert.Equal("default", json["voice"]!.GetValue<string>());
        Assert.Equal("[sigh] Bonjour.", json["input"]!.GetValue<string>());
        Assert.Equal("pcm", json["response_format"]!.GetValue<string>());
        Assert.Equal("audio", json["stream_format"]!.GetValue<string>());
        Assert.Equal("fr", json["language"]!.GetValue<string>());
        Assert.Equal(42, json["seed"]!.GetValue<int>());
        Assert.False(json.ContainsKey("num_step"));
        Assert.Equal("http://localaitools:3900/v1/audio/speech", h.Requests[0].Uri.ToString());
    }

    [Fact]
    public async Task Optional_fields_and_api_key()
    {
        var s = Settings(v =>
        {
            v["VOICE_STUDIO_API_KEY"] = "vs-key";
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
        Assert.Equal("Bearer vs-key", h.Requests[0].Authorization);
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
        var e = await Assert.ThrowsAsync<VoiceStudioException>(
            () => Client(h, busyWait: TimeSpan.FromMilliseconds(100)).SynthesizeAsync("Bonjour.", null, default));
        Assert.Equal("Voice Studio 429: busy", e.Message);
        Assert.True(h.Requests.Count > 2);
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
