using System.Net;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tts;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ModelWarmUpTests
{
    private sealed class FakeSpeech(bool fail = false) : ISpeechSynthesizer
    {
        public List<string?> Voices { get; } = [];
        public Task<float[]> SynthesizeAsync(string text, string? voice, CancellationToken ct)
        {
            lock (Voices) Voices.Add(voice);
            return fail ? throw new VoiceStudioException("Voice Studio unreachable: down") : Task.FromResult(new float[10]);
        }
    }

    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string>
        {
            ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["CONTINUE_REASONING_EFFORT"] = "none",
            ["WEB_SEARCH_TOOL"] = "web-search",
        };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static (ModelWarmUp, FakeHandler) Create(AppSettings s, FakeSpeech speech, HttpStatusCode llmStatus = HttpStatusCode.OK)
    {
        var h = new FakeHandler((req, _) => Task.FromResult(req.Uri.AbsolutePath.EndsWith("/search/web-search")
            ? Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"t\",\"url\":\"https://a.ex/\",\"snippet\":\"s\"}]}")
            : llmStatus == HttpStatusCode.OK ? Completion("Bonjour") : PlainText(llmStatus, "down")));
        var http = new HttpClient(h);
        var warm = new ModelWarmUp(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, speech,
            s.WebSearchConfigured ? new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5) : null);
        return (warm, h);
    }

    [Fact]
    public async Task Loads_relay_then_gemma_text_and_audio_plus_search_and_each_voice()
    {
        var speech = new FakeSpeech();
        var (warm, h) = Create(Settings(), speech);
        var steps = await warm.RunAsync(["b55cfbdd", "3e46a72a", "b55cfbdd"]);

        Assert.All(steps, s => Assert.True(s.Ok, s.Error));
        var chats = h.Requests.Where(r => r.Uri.AbsolutePath.EndsWith("/chat/completions")).ToList();
        Assert.Equal(["big", "gemma", "gemma"], chats.Select(r => r.Model));
        Assert.Equal("none", chats[0].Json["reasoning_effort"]!.GetValue<string>());
        Assert.False(chats[1].HasAudio);
        Assert.True(chats[2].HasAudio); // Gemma last, with audio
        Assert.All(chats, r => Assert.Equal(5, r.Json["max_tokens"]!.GetValue<int>()));
        Assert.Single(h.Requests, r => r.Uri.AbsolutePath.EndsWith("/search/web-search"));
        Assert.Equal(["b55cfbdd", "3e46a72a"], speech.Voices);
    }

    [Fact]
    public async Task Skips_relay_and_search_when_not_configured()
    {
        var (warm, h) = Create(Settings(v => { v["CONTINUE_MODEL"] = ""; v["WEB_SEARCH_TOOL"] = ""; }), new FakeSpeech());
        var steps = await warm.RunAsync(["default"]);
        Assert.Equal(["gemma text gemma", "gemma audio gemma", "voice default"], steps.Select(s => s.Name));
        Assert.DoesNotContain(h.Requests, r => r.Uri.AbsolutePath.Contains("/search/"));
    }

    [Fact]
    public async Task Failures_are_reported_not_thrown()
    {
        var (warm, _) = Create(Settings(), new FakeSpeech(fail: true), HttpStatusCode.ServiceUnavailable);
        var steps = await warm.RunAsync(["default"]);
        Assert.Contains(steps, s => s is { Name: "relay model big", Ok: false });
        Assert.Contains(steps, s => s is { Name: "voice default", Ok: false } && s.Error!.Contains("unreachable"));
        Assert.Contains(steps, s => s is { Name: "web search web-search", Ok: true });
    }
}
