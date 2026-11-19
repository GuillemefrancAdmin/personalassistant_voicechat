using System.Net;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class ChatPayloadsTests
{
    [Fact]
    public void Audio_payload_matches_python_build_payload()
    {
        var json = ChatPayloads.Audio("gemma-audio", "QUJD", "Transcribe.", stream: true).ToJsonString();
        Assert.Equal(
            """{"model":"gemma-audio","stream":true,"max_tokens":500,"messages":[{"role":"user","content":[{"type":"input_audio","input_audio":{"data":"QUJD","format":"wav"}},{"type":"text","text":"Transcribe."}]}]}""",
            json);
    }

    [Fact]
    public void Audio_payload_with_temperature_puts_it_after_max_tokens()
    {
        var json = ChatPayloads.Audio("gemma-audio", "QUJD", "Transcribe.", stream: false, temperature: 0).ToJsonString();
        Assert.StartsWith("""{"model":"gemma-audio","stream":false,"max_tokens":500,"temperature":0,"messages":[""", json);
    }

    [Fact]
    public void Text_payload_matches_python_build_text_payload()
    {
        var json = ChatPayloads.Text("m", "sys", "q", stream: false).ToJsonString();
        Assert.Equal(
            """{"model":"m","stream":false,"max_tokens":2000,"messages":[{"role":"system","content":"sys"},{"role":"user","content":"q"}]}""",
            json);
    }

    [Fact]
    public void Opener_uses_100_tokens_and_usage_option()
    {
        var json = ChatPayloads.WithUsage(ChatPayloads.Text("m", "s", "q", true, ChatPayloads.OpenerMaxTokens)).ToJsonString();
        Assert.Equal(
            """{"model":"m","stream":true,"max_tokens":100,"messages":[{"role":"system","content":"s"},{"role":"user","content":"q"}],"stream_options":{"include_usage":true}}""",
            json);
    }

    [Fact]
    public void Continuation_payload_with_and_without_reasoning_effort()
    {
        var with = ChatPayloads.Continuation("big", "sys", "q", "opener", "low");
        var expected = System.Text.Json.Nodes.JsonNode.Parse(
            """{"model":"big","stream":true,"max_tokens":3000,"messages":[{"role":"system","content":"sys"},{"role":"user","content":"q"},{"role":"assistant","content":"opener"},{"role":"user","content":"Continue ta réponse là où elle s'arrête."}],"reasoning_effort":"low"}""");
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(expected, with), with.ToJsonString());
        Assert.Equal("big", with["model"]!.GetValue<string>()); // key order: model first, like the Python dict
        var without = ChatPayloads.Continuation("big", "sys", "q", "opener", "").ToJsonString();
        Assert.DoesNotContain("reasoning_effort", without);
    }
}

public class LiteLlmClientTests
{
    private static LiteLlmClient Client(FakeHandler h) => new(new HttpClient(h), "http://llm:4000/v1", "sk-test");

    [Fact]
    public async Task Streams_deltas_with_bearer_auth()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Stream(new ScriptedStream(Sse(["Bon", "jour"])))));
        await using var s = await Client(h).OpenStreamAsync(ChatPayloads.Text("m", "s", "q", true), default);
        var deltas = new List<string>();
        await foreach (var c in s.ReadAsync(default)) if (c.Delta is { } d) deltas.Add(d);
        Assert.Equal(["Bon", "jour"], deltas);
        Assert.Equal("http://llm:4000/v1/chat/completions", h.Requests[0].Uri.ToString());
        Assert.Equal("Bearer sk-test", h.Requests[0].Authorization);
    }

    [Fact]
    public async Task Json_error_message_is_extracted()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.BadRequest, """{"error":{"message":"audio not supported"}}""")));
        var e = await Assert.ThrowsAsync<ModelException>(() => Client(h).OpenStreamAsync(ChatPayloads.Text("m", "s", "q", true), default));
        Assert.Equal("LiteLLM 400: audio not supported", e.Message);
    }

    [Fact]
    public async Task Plain_error_body_is_used_as_is()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(PlainText(HttpStatusCode.InternalServerError, "boom")));
        var e = await Assert.ThrowsAsync<ModelException>(() => Client(h).CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default));
        Assert.Equal("LiteLLM 500: boom", e.Message);
    }

    [Fact]
    public async Task Connection_failure_is_unreachable()
    {
        var h = new FakeHandler((_, _) => throw new HttpRequestException("No such host is known."));
        var e = await Assert.ThrowsAsync<ModelException>(() => Client(h).OpenStreamAsync(ChatPayloads.Text("m", "s", "q", true), default));
        Assert.Equal("LiteLLM unreachable: No such host is known.", e.Message);
    }

    [Fact]
    public async Task Complete_returns_trimmed_text_and_usage()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Completion("  Quelle heure est-il ?\n", 7)));
        var r = await Client(h).CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default);
        Assert.Equal("Quelle heure est-il ?", r.Text);
        Assert.Equal(7, r.Usage.CompletionTokens);
    }
}

public class AnswerPipelineTests
{
    private static readonly byte[] Wav = [1, 2, 3, 4];

    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big" };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static AnswerPipeline Pipeline(FakeHandler h, AppSettings s, TimeProvider? time = null) =>
        new(new LiteLlmClient(new HttpClient(h), s.LiteLlmBaseUrl, s.LiteLlmApiKey), s, time);

    private static async Task<List<PipelineEvent>> Run(AnswerPipeline p, AnswerRequest r, CancellationToken ct = default)
    {
        var events = new List<PipelineEvent>();
        await foreach (var e in p.RunAsync(r, ct)) events.Add(e);
        return events;
    }

    private static string Text(IEnumerable<PipelineEvent> events) => string.Concat(events.OfType<TextDelta>().Select(d => d.Text));
    private static AnswerStats Stats(IEnumerable<PipelineEvent> events) => events.OfType<Completed>().Single().Stats;

    [Fact]
    public async Task Transcribe_mode_streams_deltas_then_stats()
    {
        var time = new FakeTimeProvider();
        var h = new FakeHandler((req, _) => Task.FromResult(Stream(new ScriptedStream(
            (Action)(() => time.Advance(TimeSpan.FromMilliseconds(300))),
            DeltaLine("Bonjour"),
            (Action)(() => time.Advance(TimeSpan.FromSeconds(2))),
            DeltaLine(" tout le monde"),
            UsageLine(120, 101),
            DoneLine))));
        var events = await Run(Pipeline(h, Settings(), time), new AnswerRequest(Wav, PipelineMode.Transcribe, AudioMs: 4000, ConvertMs: 12));

        Assert.IsType<TextDelta>(events[0]);
        Assert.IsType<TextDelta>(events[1]);
        Assert.IsType<Completed>(events[^1]);
        Assert.Equal("Bonjour tout le monde", Text(events));
        var s = Stats(events);
        Assert.Equal(300, s.FirstTokenMs);
        Assert.Equal(2300, s.GenerateMs);
        Assert.Equal(50.0, s.TokensPerS);
        Assert.Equal(120, s.PromptTokens);
        Assert.Equal(101, s.CompletionTokens);
        Assert.Equal(4000, s.AudioMs);
        Assert.Null(s.AnswerFrom);
        var req = Assert.Single(h.Requests);
        Assert.True(req.HasAudio);
        Assert.Contains("Transcribe the audio in French", req.Body);
        Assert.Contains("\"include_usage\":true", req.Body);
    }

    [Fact]
    public async Task Transcription_requests_use_temperature_zero_and_answers_do_not()
    {
        // Transcrire mode: the streamed transcription carries temperature 0.
        var h = new FakeHandler((_, _) => Task.FromResult(Stream(new ScriptedStream(Sse(["Bonjour"])))));
        await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Transcribe));
        Assert.Equal(0, h.Requests.Single().Json["temperature"]!.GetValue<double>());

        // Répondre, two-step: the question transcription has it, the answer from the text does not.
        var h2 = new FakeHandler((req, _) => Task.FromResult(req.IsStream
            ? Stream(new ScriptedStream(Sse(["Huit."])))
            : Completion("Combien de pattes ?")));
        await Run(Pipeline(h2, Settings()), new AnswerRequest(Wav, PipelineMode.Answer));
        Assert.Equal(0, h2.Requests.Single(r => !r.IsStream).Json["temperature"]!.GetValue<double>());
        Assert.Null(h2.Requests.Single(r => r.IsStream).Json["temperature"]);

        // Answering straight from the audio is not a transcription.
        var h3 = new FakeHandler((req, _) => Task.FromResult(req.IsStream
            ? Stream(new ScriptedStream(Sse(["Huit."])))
            : PlainText(HttpStatusCode.InternalServerError, "boom")));
        await Run(Pipeline(h3, Settings()), new AnswerRequest(Wav, PipelineMode.Answer));
        Assert.Null(h3.Requests.Single(r => r.IsStream).Json["temperature"]);

        // TRANSCRIBE_TEMPERATURE= (empty) sends no temperature at all.
        var h4 = new FakeHandler((_, _) => Task.FromResult(Stream(new ScriptedStream(Sse(["Bonjour"])))));
        await Run(Pipeline(h4, Settings(v => v["TRANSCRIBE_TEMPERATURE"] = "")), new AnswerRequest(Wav, PipelineMode.Transcribe));
        Assert.Null(h4.Requests.Single().Json["temperature"]);
    }

    [Fact]
    public async Task Newlines_in_deltas_are_flattened()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Stream(new ScriptedStream(Sse(["a\nb"])))));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Transcribe));
        Assert.Equal("a b", Text(events));
    }

    [Fact]
    public async Task Answer_two_step_sends_question_first_and_answers_from_text()
    {
        var h = new FakeHandler((req, _) => Task.FromResult(req.IsStream
            ? Stream(new ScriptedStream(Sse(["Huit", " pattes."])))
            : Completion("Combien de pattes a une araignée ?")));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer));

        var q = Assert.IsType<QuestionReady>(events[0]);
        Assert.Equal("Combien de pattes a une araignée ?", q.Text);
        Assert.Equal("Huit pattes.", Text(events));
        var s = Stats(events);
        Assert.Equal("text", s.AnswerFrom);
        Assert.NotNull(s.QuestionMs);
        Assert.Equal(5, s.QuestionTokens);
        Assert.False(s.Relay);
        var answerReq = h.Requests.Single(r => r.IsStream);
        Assert.False(answerReq.HasAudio);
        Assert.StartsWith("You are a French voice assistant", answerReq.System);
        Assert.Equal(2000, answerReq.Json["max_tokens"]!.GetValue<int>());
    }

    [Fact]
    public async Task Answer_falls_back_to_audio_when_question_fails()
    {
        var h = new FakeHandler((req, _) => Task.FromResult(req.IsStream
            ? Stream(new ScriptedStream(Sse(["Huit."])))
            : PlainText(HttpStatusCode.InternalServerError, "down")));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Empty(events.OfType<QuestionReady>());
        Assert.Equal("Huit.", Text(events));
        var s = Stats(events);
        Assert.Equal("audio", s.AnswerFrom);
        Assert.False(s.Relay);
        var answerReq = h.Requests.Single(r => r.IsStream);
        Assert.True(answerReq.HasAudio);
        Assert.Contains("Listen to the audio and answer", answerReq.Body);
        Assert.Equal(500, answerReq.Json["max_tokens"]!.GetValue<int>());
    }

    [Fact]
    public async Task Parallel_mode_emits_question_between_deltas()
    {
        var questionGate = new TaskCompletionSource();
        var h = new FakeHandler(async (req, ct) =>
        {
            if (!req.IsStream)
            {
                await questionGate.Task.WaitAsync(ct);
                return Completion("La question ?");
            }
            return Stream(new ScriptedStream(
                DeltaLine("Un"), DeltaLine(" deux"), DeltaLine(" trois"),
                (Func<Task>)(async () => { questionGate.SetResult(); await Task.Delay(200); }),
                DeltaLine(" quatre"), UsageLine(1, 4), DoneLine));
        });
        var events = await Run(Pipeline(h, Settings(v => v["ANSWER_FROM_TEXT"] = "0")), new AnswerRequest(Wav, PipelineMode.Answer));

        var qIndex = events.FindIndex(e => e is QuestionReady);
        Assert.Equal(3, events.Take(qIndex).Count(e => e is TextDelta));
        Assert.Equal("La question ?", ((QuestionReady)events[qIndex]).Text);
        Assert.Equal("Un deux trois quatre", Text(events));
        Assert.Equal("audio", Stats(events).AnswerFrom);
    }

    [Fact]
    public async Task Parallel_question_arriving_after_stream_end_is_still_sent()
    {
        var h = new FakeHandler(async (req, ct) =>
        {
            if (!req.IsStream)
            {
                await Task.Delay(150, ct);
                return Completion("Tard ?");
            }
            return Stream(new ScriptedStream(Sse(["Vite."])));
        });
        var events = await Run(Pipeline(h, Settings(v => v["ANSWER_FROM_TEXT"] = "0")), new AnswerRequest(Wav, PipelineMode.Answer));
        Assert.IsType<QuestionReady>(events[^2]);
        Assert.IsType<Completed>(events[^1]);
    }

    private static FakeHandler RelayHandler(object[] openerSteps, Func<FakeRequest, HttpResponseMessage> continuation) =>
        new((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Comment volent les avions ?")
            : req.Model == "big" ? continuation(req)
            : Stream(new ScriptedStream(openerSteps))));

    [Fact]
    public async Task Relay_streams_opener_then_filtered_continuation()
    {
        var h = RelayHandler(
            Sse(["Les avions,", " voilà une belle question."]),
            _ => Stream(new ScriptedStream(Sse(["**Ils** volent grâce", " à la portance.[FI", "N]"]))));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Les avions, voilà une belle question. Ils volent grâce à la portance.", Text(events));
        var s = Stats(events);
        Assert.True(s.Relay);
        Assert.True(s.Continued);
        Assert.False(s.OpenerCut);
        Assert.Equal("Les avions, voilà une belle question.".Length, s.OpenerChars);
        Assert.NotNull(s.ContinueFirstTokenMs);
        Assert.NotNull(s.ContinueMs);

        var opener = h.Requests.Single(r => r.IsStream && r.Model == "gemma");
        Assert.StartsWith("You are a French voice assistant. The user's message is their spoken question, transcribed from French speech. Do NOT answer it", opener.System);
        Assert.Equal(100, opener.Json["max_tokens"]!.GetValue<int>());
        var cont = h.Requests.Single(r => r.Model == "big");
        Assert.Equal("low", cont.Json["reasoning_effort"]!.GetValue<string>());
        Assert.Contains("The beginning of your answer", cont.System);
        var messages = cont.Json["messages"]!.AsArray();
        Assert.Equal("Comment volent les avions ?", messages[1]!["content"]!.GetValue<string>());
        Assert.Equal("Les avions, voilà une belle question.", messages[2]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Relay_opener_is_cut_past_max_words()
    {
        var words = string.Join(' ', Enumerable.Range(1, 27).Select(i => "mot" + i));
        var opener = new ScriptedStream(DeltaLine(words), DeltaLine(". Et encore"), DeltaLine(" bien plus."), DoneLine) { HangAtEnd = true };
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Q ?")
            : req.Model == "big" ? Stream(new ScriptedStream(Sse(["Suite."])))
            : Stream(opener)));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal(words + ". Suite.", Text(events));
        var s = Stats(events);
        Assert.True(s.OpenerCut);
        Assert.Equal(words.Length + 1, s.OpenerChars);
        Assert.True(opener.Disposed);
    }

    [Fact]
    public async Task Relay_continuation_failure_keeps_the_opener()
    {
        var h = RelayHandler(Sse(["Bonne question."]), _ => PlainText(HttpStatusCode.InternalServerError, "nope"));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
        Assert.Equal("Bonne question.", Text(events));
        Assert.False(Stats(events).Continued);
    }

    [Fact]
    public async Task Relay_disabled_without_continue_model()
    {
        var h = RelayHandler(Sse(["Huit."]), _ => throw new InvalidOperationException("not called"));
        var events = await Run(Pipeline(h, Settings(v => v["CONTINUE_MODEL"] = "")), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
        Assert.False(Stats(events).Relay);
        Assert.StartsWith("You are a French voice assistant. The user's message is their spoken question, transcribed from French speech (it may", h.Requests.Single(r => r.IsStream).System);
        Assert.DoesNotContain(h.Requests, r => r.Model == "big");
    }

    [Fact]
    public async Task Expressive_prompt_only_when_requested_in_answer_mode()
    {
        var h = new FakeHandler((req, _) => Task.FromResult(req.IsStream ? Stream(new ScriptedStream(Sse(["x"]))) : Completion("Q ?")));
        var p = Pipeline(h, Settings(v => v["EXPRESSIVE_PROMPT"] = "EXPRESSIF"));

        await Run(p, new AnswerRequest(Wav, PipelineMode.Answer, Expressive: true));
        Assert.EndsWith(" EXPRESSIF", h.Requests.Last(r => r.IsStream).System);

        await Run(p, new AnswerRequest(Wav, PipelineMode.Answer, Expressive: false));
        Assert.DoesNotContain("EXPRESSIF", h.Requests.Last(r => r.IsStream).Body);

        await Run(p, new AnswerRequest(Wav, PipelineMode.Transcribe, Expressive: true));
        Assert.DoesNotContain("EXPRESSIF", h.Requests.Last().Body);
    }

    [Fact]
    public async Task Expressive_applies_to_audio_and_continuation_prompts()
    {
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? PlainText(HttpStatusCode.InternalServerError, "x")
            : Stream(new ScriptedStream(Sse(["x."])))));
        await Run(Pipeline(h, Settings(v => v["EXPRESSIVE_PROMPT"] = "EXPRESSIF")), new AnswerRequest(Wav, PipelineMode.Answer, Expressive: true));
        Assert.Contains("aloud. EXPRESSIF", h.Requests.Single(r => r.IsStream).Body);

        var r2 = RelayHandler(Sse(["Bonne question."]), _ => Stream(new ScriptedStream(Sse(["Oui."]))));
        await Run(Pipeline(r2, Settings(v => v["EXPRESSIVE_PROMPT"] = "EXPRESSIF")), new AnswerRequest(Wav, PipelineMode.Answer, Expressive: true, Relay: true));
        Assert.Contains("EXPRESSIF The beginning of your answer", r2.Requests.Single(r => r.Model == "big").System);
        Assert.EndsWith(" EXPRESSIF", r2.Requests.Single(r => r.IsStream && r.Model == "gemma").System);
    }

    [Fact]
    public async Task Cancellation_disposes_the_upstream_response()
    {
        using var cts = new CancellationTokenSource();
        var stream = new ScriptedStream(DeltaLine("Début")) { HangAtEnd = true };
        var h = new FakeHandler((_, _) => Task.FromResult(Stream(stream)));
        var p = Pipeline(h, Settings());
        var got = new List<PipelineEvent>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var e in p.RunAsync(new AnswerRequest(Wav, PipelineMode.Transcribe), cts.Token))
            {
                got.Add(e);
                cts.Cancel();
            }
        });
        Assert.Single(got);
        Assert.True(stream.Disposed);
    }

    [Fact]
    public async Task Stream_open_error_is_reported()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.BadRequest, """{"error":{"message":"audio not supported"}}""")));
        var e = await Assert.ThrowsAsync<ModelException>(() => Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Transcribe)));
        Assert.Equal("LiteLLM 400: audio not supported", e.Message);
    }
}
