using System.Net;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>« Transcription Whisper »: Whisper (faster-whisper) writes the transcript and the question
/// instead of Gemma; Gemma still answers, and the Gemma path is unchanged with the option off.</summary>
public class WhisperTests
{
    private static readonly byte[] Wav = [82, 73, 70, 70, 1, 2, 3, 4];

    private static AppSettings Settings(string url = "http://whisper:8093/v1", string key = "") => AppSettings.FromValues(new Dictionary<string, string>
    {
        ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "", ["WHISPER_URL"] = url, ["WHISPER_API_KEY"] = key,
    });

    private sealed class Router(string whisperText, string gemmaTranscript = "Gemma a transcrit.")
    {
        public List<FakeRequest> Whisper { get; } = [];
        public List<FakeRequest> GemmaAudio { get; } = [];
        public List<FakeRequest> GemmaText { get; } = [];

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this) return Task.FromResult(Route(req));
        });

        private HttpResponseMessage Route(FakeRequest req)
        {
            if (req.Uri.AbsolutePath.EndsWith("/audio/transcriptions"))
            {
                Whisper.Add(req);
                return Json(HttpStatusCode.OK, $"{{\"text\":\" {whisperText}\"}}");
            }
            if (req.HasAudio)
            {
                GemmaAudio.Add(req);
                return req.IsStream ? Stream(new ScriptedStream(Sse([gemmaTranscript]))) : Completion(gemmaTranscript);
            }
            GemmaText.Add(req);
            return Stream(new ScriptedStream(Sse(["Il fait beau."])));
        }
    }

    private static async Task<(Router Router, List<PipelineEvent> Events)> Run(AnswerRequest req, string whisperText = "Quel temps fait-il ?",
        AppSettings? settings = null)
    {
        var r = new Router(whisperText);
        var s = settings ?? Settings();
        var http = new HttpClient(r.Handler);
        var whisper = s.WhisperConfigured ? new WhisperClient(http, s) : null;
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(), whisper: whisper);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return (r, events);
    }

    private static AnswerStats Stats(List<PipelineEvent> events) => events.OfType<Completed>().Single().Stats;

    [Fact]
    public async Task Transcribe_mode_with_whisper_gives_whisper_text_and_never_calls_gemma()
    {
        var (r, events) = await Run(new AnswerRequest(Wav, PipelineMode.Transcribe, Whisper: true));
        Assert.Single(r.Whisper);
        Assert.Empty(r.GemmaAudio);
        Assert.Empty(r.GemmaText);
        Assert.Equal("Quel temps fait-il ?", string.Concat(events.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Equal(Transcribers.Whisper, Stats(events).Transcriber);
        Assert.NotNull(Stats(events).GenerateMs);
    }

    [Fact]
    public async Task Whisper_request_carries_model_language_temperature_and_the_wav()
    {
        var (r, _) = await Run(new AnswerRequest(Wav, PipelineMode.Transcribe, Whisper: true), settings: Settings(key: "sk-w"));
        var req = r.Whisper.Single();
        Assert.Equal("http://whisper:8093/v1/audio/transcriptions", req.Uri.ToString());
        Assert.Equal("Bearer sk-w", req.Authorization);
        Assert.Contains("name=model", req.Body);
        Assert.Contains(AppSettings.DefaultWhisperModel, req.Body);
        Assert.Contains("name=language", req.Body);
        Assert.Contains("name=temperature", req.Body);
        Assert.Contains("filename=audio.wav", req.Body);
    }

    [Fact]
    public async Task Answer_mode_with_whisper_takes_the_question_from_whisper_and_gemma_answers_it()
    {
        var (r, events) = await Run(new AnswerRequest(Wav, PipelineMode.Answer, Whisper: true));
        Assert.Single(r.Whisper);
        Assert.Empty(r.GemmaAudio);
        var answer = Assert.Single(r.GemmaText);
        Assert.Contains("Quel temps fait-il ?", answer.Body);
        Assert.Equal("Quel temps fait-il ?", events.OfType<QuestionReady>().Single().Text);
        Assert.Equal("Il fait beau.", string.Concat(events.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Equal(Transcribers.Whisper, Stats(events).Transcriber);
    }

    [Fact]
    public async Task A_transcript_already_started_is_used_instead_of_transcribing_again()
    {
        var r = new Router("Quel temps fait-il ?");
        var s = Settings();
        var http = new HttpClient(r.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(),
            whisper: new WhisperClient(http, s));
        // A barge-in is transcribed first, to tell the assistant's own voice from a question; then it is answered.
        var transcript = pipeline.TranscribeQuestionAsync(Wav, useWhisper: true, CancellationToken.None);
        Assert.Equal("Quel temps fait-il ?", (await transcript).Text);

        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(new AnswerRequest(Wav, PipelineMode.Answer, Whisper: true, Transcript: transcript)))
            events.Add(e);

        Assert.Single(r.Whisper); // one request for both
        Assert.Equal("Quel temps fait-il ?", events.OfType<QuestionReady>().Single().Text);
        Assert.Equal("Il fait beau.", string.Concat(events.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Equal(Transcribers.Whisper, Stats(events).Transcriber);
        Assert.True(pipeline.WhisperAvailable);
    }

    [Fact]
    public async Task Gemma_can_transcribe_a_question_ahead_of_time_too()
    {
        var r = new Router("inutilisé", gemmaTranscript: "Combien de lunes a Mars ?");
        var s = Settings();
        var pipeline = new AnswerPipeline(new LiteLlmClient(new HttpClient(r.Handler), s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider());
        var text = (await pipeline.TranscribeQuestionAsync(Wav, useWhisper: false, CancellationToken.None)).Text;
        Assert.Equal("Combien de lunes a Mars ?", text);
        Assert.Empty(r.Whisper);
        Assert.Single(r.GemmaAudio);
        Assert.False(pipeline.WhisperAvailable);
    }

    [Theory]
    [InlineData(PipelineMode.Transcribe)]
    [InlineData(PipelineMode.Answer)]
    public async Task Option_off_keeps_gemma_transcribing(PipelineMode mode)
    {
        var (r, events) = await Run(new AnswerRequest(Wav, mode, Whisper: false));
        Assert.Empty(r.Whisper);
        Assert.Single(r.GemmaAudio);
        Assert.Equal(Transcribers.Gemma, Stats(events).Transcriber);
    }

    [Fact]
    public async Task Without_whisper_url_whisper_goes_through_the_litellm_proxy()
    {
        var (r, events) = await Run(new AnswerRequest(Wav, PipelineMode.Transcribe, Whisper: true), settings: Settings(url: ""));
        Assert.Equal("http://localaitools:4000/v1/audio/transcriptions", r.Whisper.Single().Uri.ToString());
        Assert.Empty(r.GemmaAudio);
        Assert.Equal(Transcribers.Whisper, Stats(events).Transcriber);
    }

    [Fact]
    public async Task Whisper_failure_is_a_model_error()
    {
        var s = Settings();
        var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(PlainText(HttpStatusCode.NotFound, "model not found"))));
        var e = await Assert.ThrowsAsync<ModelException>(() => new WhisperClient(http, s).TranscribeAsync(Wav, default));
        Assert.Contains("Whisper: HTTP 404", e.Message);
        Assert.Equal(404, e.StatusCode);
        Assert.Equal(ModelService.Whisper, e.Service);
    }

    [Fact]
    public async Task Whisper_unreachable_is_reported_as_such()
    {
        var http = new HttpClient(new FakeHandler((_, _) => throw new HttpRequestException("Connection refused")));
        var e = await Assert.ThrowsAsync<ModelException>(() => new WhisperClient(http, Settings()).TranscribeAsync(Wav, default));
        Assert.Equal(ModelFailure.Unreachable, e.Failure);
        Assert.Equal(ModelService.Whisper, e.Service);
        Assert.Null(e.StatusCode);
    }

    [Theory]
    [InlineData("Sous-titres réalisés par la communauté d'Amara.org", "")]
    [InlineData(" Merci d'avoir regardé ! ", "")]
    [InlineData("Sous-titrage FR ?", "")]
    [InlineData("...", "")]
    [InlineData("Merci d'avoir regardé le film hier ?", "Merci d'avoir regardé le film hier ?")]
    [InlineData(" Bonjour. ", "Bonjour.")]
    public void Whisper_inventions_on_silence_are_dropped(string heard, string expected) =>
        Assert.Equal(expected, WhisperText.Clean(heard));

    [Fact]
    public void Settings_read_whisper_values_and_reject_a_bad_url()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["WHISPER_URL"] = "http://localhost:8093/v1/", ["WHISPER_MODEL"] = "x/y", ["WHISPER_LANGUAGE"] = "",
        });
        Assert.Equal("http://localhost:8093/v1", s.WhisperUrl);
        Assert.True(s.WhisperConfigured);
        Assert.Equal("x/y", s.WhisperModel);
        Assert.Equal("", s.WhisperLanguage);
        Assert.Equal("http://localhost:8093/v1", s.WhisperEndpoint);
        var none = AppSettings.FromValues(new Dictionary<string, string>());
        Assert.Equal("", none.WhisperUrl); // shown empty in Serveur
        Assert.Equal("http://localaitools:4000/v1", none.WhisperEndpoint); // through the proxy
        Assert.True(none.WhisperConfigured);
        var bad = AppSettings.FromValues(new Dictionary<string, string> { ["WHISPER_URL"] = "localhost:8093" });
        Assert.Contains(bad.Errors, e => e.StartsWith("WHISPER_URL"));
        Assert.Equal("http://localaitools:4000/v1", bad.WhisperEndpoint);
    }

    [Fact]
    public void Through_litellm_the_litellm_key_is_used_unless_a_whisper_key_is_given()
    {
        var via = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_BASE_URL"] = "http://llm:4000/v1", ["LITELLM_API_KEY"] = "sk-llm", ["WHISPER_URL"] = "http://llm:4000/v1/",
        });
        Assert.Equal("sk-llm", via.WhisperApiKey);
        Assert.Equal("whisper", via.WhisperModel);
        var own = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_BASE_URL"] = "http://llm:4000/v1", ["LITELLM_API_KEY"] = "sk-llm", ["WHISPER_URL"] = "http://llm:4000/v1", ["WHISPER_API_KEY"] = "sk-w",
        });
        Assert.Equal("sk-w", own.WhisperApiKey);
        var direct = AppSettings.FromValues(new Dictionary<string, string>
        {
            ["LITELLM_BASE_URL"] = "http://llm:4000/v1", ["LITELLM_API_KEY"] = "sk-llm", ["WHISPER_URL"] = "http://other:8093/v1",
        });
        Assert.Equal("", direct.WhisperApiKey); // never sent to another server
        var empty = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_API_KEY"] = "sk-llm" });
        Assert.Equal("sk-llm", empty.WhisperApiKey); // no WHISPER_URL: through LiteLLM
    }

    [Fact]
    public void Stats_name_the_transcriber()
    {
        var groups = StatsPresenter.Build(new MessageStats { Server = new AnswerStats { Mode = PipelineMode.Transcribe, Transcriber = Transcribers.Whisper, GenerateMs = 300, AudioMs = 3000 } });
        Assert.Contains(groups.SelectMany(g => g.Chips), c => c.Label == "Moteur" && c.Value == "Whisper");
    }
}
