using System.Net;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Text;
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
            """{"model":"big","stream":true,"max_tokens":3000,"messages":[{"role":"system","content":"sys The introduction already spoken aloud is: « opener ». Write only what comes after it, without repeating or commenting on it, and never say that you are resuming, continuing or where you stopped."},{"role":"user","content":"q"}],"reasoning_effort":"low"}""");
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
        Assert.Equal(400, e.StatusCode);
        Assert.Equal(ModelFailure.Status, e.Failure);
        Assert.Equal(ModelService.LiteLlm, e.Service);
    }

    [Fact]
    public async Task Plain_error_body_is_used_as_is()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(PlainText(HttpStatusCode.InternalServerError, "boom")));
        var e = await Assert.ThrowsAsync<ModelException>(() => Client(h).CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default));
        Assert.Equal("LiteLLM 500: boom", e.Message);
        Assert.Equal(500, e.StatusCode);
    }

    [Fact]
    public async Task Connection_failure_is_unreachable()
    {
        var h = new FakeHandler((_, _) => throw new HttpRequestException("No such host is known."));
        var e = await Assert.ThrowsAsync<ModelException>(() => Client(h).OpenStreamAsync(ChatPayloads.Text("m", "s", "q", true), default));
        Assert.Equal("LiteLLM unreachable: No such host is known.", e.Message);
        Assert.Null(e.StatusCode);
        Assert.Equal(ModelFailure.Unreachable, e.Failure);
    }

    [Fact]
    public async Task A_refused_key_keeps_its_status()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.Unauthorized, """{"error":{"message":"Authentication Error"}}""")));
        var e = await Assert.ThrowsAsync<ModelException>(() => Client(h).CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default));
        Assert.Equal(401, e.StatusCode);
        Assert.Equal(ModelFailure.Status, e.Failure);
    }

    [Fact]
    public async Task Complete_returns_trimmed_text_and_usage()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Completion("  Quelle heure est-il ?\n", 7)));
        var r = await Client(h).CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default);
        Assert.Equal("Quelle heure est-il ?", r.Text);
        Assert.Equal(7, r.Usage.CompletionTokens);
    }

    [Fact]
    public async Task Every_request_carries_the_assistant_s_current_name_percent_encoded()
    {
        var name = "Hélène";
        var h = new FakeHandler((_, _) => Task.FromResult(Completion("x")));
        var client = new LiteLlmClient(new HttpClient(h), "http://llm:4000/v1", "sk-test", () => name);

        await client.CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default);
        name = "Georges";
        await using (var s = await client.OpenStreamAsync(ChatPayloads.Text("m", "s", "q", true), default)) { }

        Assert.Equal("H%C3%A9l%C3%A8ne", h.Requests[0].Header(LiteLlmClient.AssistantNameHeader));
        Assert.Equal("Georges", h.Requests[1].Header(LiteLlmClient.AssistantNameHeader));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task No_assistant_name_sends_no_header(string? name)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Completion("x")));
        await new LiteLlmClient(new HttpClient(h), "http://llm:4000/v1", "sk-test", () => name)
            .CompleteAsync(ChatPayloads.Text("m", "s", "q", false), default);

        Assert.Null(h.Requests[0].Header(LiteLlmClient.AssistantNameHeader));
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

    private static AnswerPipeline Pipeline(FakeHandler h, AppSettings s, TimeProvider? time = null, string reactivity = Reactif.Qualite) =>
        new(new LiteLlmClient(new HttpClient(h), s.LiteLlmBaseUrl, s.LiteLlmApiKey), s, time, reactivity: reactivity);

    /// <summary>The same pipeline with the web search wired (the confirmed-search path needs a client).</summary>
    private static AnswerPipeline SearchPipeline(FakeHandler h, AppSettings s) =>
        new(new LiteLlmClient(new HttpClient(h), s.LiteLlmBaseUrl, s.LiteLlmApiKey), s, null,
            new WebSearchClient(new HttpClient(h), s.LiteLlmBaseUrl, s.LiteLlmApiKey, s.WebSearchTool, 5));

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

    /// <summary><paramref name="openerSteps"/> is the opener stream's own step list (a shared
    /// ScriptedStream would be consumed by the first request that reads it).</summary>
    private static FakeHandler RelayHandler(object[] openerSteps, Func<FakeRequest, HttpResponseMessage> continuation) =>
        new((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Comment volent les avions ?")
            : req.Model == "big" ? continuation(req)
            : Stream(new ScriptedStream(openerSteps))));

    [Fact]
    public async Task Relay_streams_opener_then_filtered_continuation()
    {
        var h = RelayHandler(
            Sse(["Les avions,", " d'accord."]),
            _ => Stream(new ScriptedStream(Sse(["**Ils** volent grâce", " à la portance.[FI", "N]"]))));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Les avions, d'accord. Ils volent grâce à la portance.", Text(events));
        var s = Stats(events);
        Assert.True(s.Relay);
        Assert.True(s.Continued);
        Assert.False(s.OpenerCut);
        Assert.Equal("Les avions, d'accord.".Length, s.OpenerChars);
        Assert.NotNull(s.ContinueFirstTokenMs);
        Assert.NotNull(s.ContinueMs);

        var opener = h.Requests.Single(r => r.IsStream && r.Model == "gemma");
        Assert.StartsWith("You are a French voice assistant. The user's message is their spoken question, transcribed from French speech. Say only the FIRST sentence", opener.System);
        Assert.Equal(100, opener.Json["max_tokens"]!.GetValue<int>());
        var cont = h.Requests.Single(r => r.Model == "big");
        Assert.Equal("low", cont.Json["reasoning_effort"]!.GetValue<string>());
        Assert.Contains("The first sentence of your answer", cont.System);
        var messages = cont.Json["messages"]!.AsArray();
        // The question last, the spoken opener in the system prompt: no « continue where it stops » message for the model
        // to answer « je m'arrêtais sur… ».
        Assert.Equal(2, messages.Count);
        Assert.Equal("Comment volent les avions ?", messages[1]!["content"]!.GetValue<string>());
        Assert.Contains("« Les avions, d'accord. »", cont.System);
        Assert.Contains("never say that you are resuming", cont.System);
        Assert.DoesNotContain(messages, m => m!["role"]!.GetValue<string>() == "assistant");
    }

    [Fact]
    public async Task Speculative_continuation_opens_before_the_opener_ends()
    {
        var h = RelayHandler(
            [DeltaLine("Les avions,"), (Func<Task>)(async () => await Task.Delay(500)), DeltaLine(" d'accord."), DoneLine],
            _ => Stream(new ScriptedStream(Sse([" Elles volent."]))));
        var events = await Run(Pipeline(h, Settings(), reactivity: Reactif.Equilibre), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Les avions, d'accord. Elles volent.", Text(events));
        var s = Stats(events);
        Assert.True(s.Continued);
        Assert.NotNull(s.ContinueOpenMs);
        // The continuation request opened before the opener's last delta (the opener waits 500 ms: a margin for a loaded machine).
        Assert.True(s.ContinueOpenMs < 500, $"continueOpenMs {s.ContinueOpenMs}");
        Assert.True(s.ContinueFirstTokenMs! >= s.ContinueOpenMs);

        var cont = h.Requests.Single(r => r.Model == "big");
        var messages = cont.Json["messages"]!.AsArray();
        // Just the question, last: no empty assistant turn and no « Continue ta réponse » after it.
        Assert.Equal("user", messages[^1]!["role"]!.GetValue<string>());
        Assert.Equal("Comment volent les avions ?", messages[^1]!["content"]!.GetValue<string>());
        Assert.DoesNotContain(messages, m => m!["role"]!.GetValue<string>() == "assistant");
        Assert.Contains("will speak the first sentence of your answer", cont.System);
        Assert.DoesNotContain("The first sentence of your answer", cont.System);
    }

    [Fact]
    public async Task Speculation_opens_when_the_question_arrives_mid_opener()
    {
        // The opener is still streaming when the transcription lands (150 ms), and ends after it.
        var opener = new ScriptedStream(DeltaLine("Avec plaisir."), (Func<Task>)(async () => await Task.Delay(300)), DoneLine);
        var h = new FakeHandler(async (req, ct) =>
        {
            if (!req.IsStream)
            {
                await Task.Delay(150, ct); // the transcription lands while the opener streams
                return Completion("Quelle heure est-il ?");
            }
            return req.Model == "big"
                ? Stream(new ScriptedStream(DeltaLine(" Il est quatre heures."), DoneLine))
                : Stream(opener);
        });
        var events = await Run(Pipeline(h, Settings(v => v["ANSWER_FROM_TEXT"] = "0"), reactivity: Reactif.Equilibre),
            new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Avec plaisir. Il est quatre heures.", Text(events));
        var s = Stats(events);
        Assert.NotNull(s.ContinueOpenMs);
        Assert.True(s.ContinueOpenMs >= 100, $"continueOpenMs {s.ContinueOpenMs}"); // opened with the transcription
        var cont = h.Requests.Single(r => r.Model == "big");
        Assert.Equal("Quelle heure est-il ?", cont.Json["messages"]!.AsArray()[^1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Qualite_keeps_the_serial_continuation()
    {
        // The serial path reads the opener to its end, so the stream must finish (no HangAtEnd).
        var h = RelayHandler(
            [DeltaLine("Avec plaisir."), (Func<Task>)(async () => await Task.Delay(150)), DoneLine],
            _ => Stream(new ScriptedStream(Sse([" Quatre heures."]))));
        var events = await Run(Pipeline(h, Settings(), reactivity: Reactif.Qualite), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Avec plaisir. Quatre heures.", Text(events));
        var cont = h.Requests.Single(r => r.Model == "big");
        Assert.Contains("The first sentence of your answer", cont.System);
        var messages = cont.Json["messages"]!.AsArray();
        Assert.Contains("« Avec plaisir. »", cont.System); // the real opener, said in the system prompt
        Assert.Equal("user", messages[^1]!["role"]!.GetValue<string>());
        Assert.Equal(2, messages.Count);
    }

    [Fact]
    public async Task Unsupported_route_keeps_the_serial_continuation()
    {
        // The « relais spéculatif » check failed: Équilibré answers exactly as Qualité does.
        var h = RelayHandler(
            [DeltaLine("Avec plaisir."), (Func<Task>)(async () => await Task.Delay(100)), DoneLine],
            _ => Stream(new ScriptedStream(Sse([" Quatre heures."]))));
        var p = Pipeline(h, Settings(), reactivity: Reactif.Equilibre);
        p.SpeculativeSupported = false;
        var events = await Run(p, new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Avec plaisir. Quatre heures.", Text(events));
        Assert.Null(Stats(events).ContinueOpenMs);
        var cont = h.Requests.Single(r => r.Model == "big");
        Assert.Equal(2, cont.Json["messages"]!.AsArray().Count);
        Assert.Contains("The first sentence of your answer", cont.System);
        Assert.Contains("« Avec plaisir. »", cont.System);
    }

    [Fact]
    public async Task The_opener_is_told_the_last_three_openings_so_it_varies_its_wording()
    {
        var openers = new Queue<string>(["Les avions, d'accord.", "Les oiseaux, d'accord.",
            "Les ballons, d'accord.", "Les fusées, voyons ça.", "Les cerfs-volants, tiens."]);
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Q ?")
            : req.Model == "big" ? Stream(new ScriptedStream(Sse([" La suite."])))
            : Stream(new ScriptedStream(Sse([openers.Dequeue()])))));
        var p = Pipeline(h, Settings());
        Assert.Empty(p.RecentOpeners);

        for (var i = 0; i < 5; i++)
            await Run(p, new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        var asked = h.Requests.Where(r => r.IsStream && r.Model != "big").Select(r => r.System).ToList();
        Assert.Equal(5, asked.Count);
        Assert.DoesNotContain("Your last openings", asked[0]); // nothing said yet
        Assert.Contains("« Les avions, d'accord. »", asked[1]);
        Assert.DoesNotContain("oiseaux", asked[1]);
        Assert.Contains("« Les avions, d'accord. »", asked[2]);
        Assert.Contains("« Les oiseaux, d'accord. »", asked[2]);
        // Only the last three: the fifth request no longer lists the first opening.
        Assert.DoesNotContain("« Les avions, d'accord. »", asked[4]); // (the prompt's own example uses plain quotes)
        Assert.Contains("« Les oiseaux, d'accord. »", asked[4]);
        Assert.Contains("« Les ballons, d'accord. »", asked[4]);
        Assert.Contains("« Les fusées, voyons ça. »", asked[4]);
        Assert.Contains("Do not reuse their wording", asked[4]);
        Assert.Equal(["Les ballons, d'accord.", "Les fusées, voyons ça.", "Les cerfs-volants, tiens."], p.RecentOpeners);

        // A new pipeline (a new session) starts with none, and the continuation never sees them.
        Assert.Empty(Pipeline(h, Settings()).RecentOpeners);
        Assert.All(h.Requests.Where(r => r.Model == "big"), r => Assert.DoesNotContain("Your last openings", r.System));
    }

    [Fact]
    public async Task Openers_are_only_remembered_for_relay_answers()
    {
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Q ?") : Stream(new ScriptedStream(Sse(["Il fait beau."])))));
        var p = Pipeline(h, Settings());
        await Run(p, new AnswerRequest(Wav, PipelineMode.Answer, Relay: false));
        Assert.Empty(p.RecentOpeners); // a plain answer is not an opening
    }

    /// <summary>Two answers in a row on one pipeline; returns each answer's stats.</summary>
    private static async Task<List<AnswerStats>> TwoAnswers(AnswerPipeline p)
    {
        var stats = new List<AnswerStats>();
        for (var i = 0; i < 2; i++)
            stats.Add(Stats(await Run(p, new AnswerRequest(Wav, PipelineMode.Answer, Relay: true))));
        return stats;
    }

    private static FakeHandler ContinuingHandler(int firstTokenDelayMs) => RelayHandler(
        Sse(["Avec plaisir."]),
        _ => Stream(new ScriptedStream(
            (Func<Task>)(async () => await Task.Delay(firstTokenDelayMs)), DeltaLine(" Quatre heures."), DoneLine)));

    [Fact]
    public async Task Fast_relay_model_keeps_the_serial_order_in_equilibre()
    {
        // The first answer measures the relay model; once it starts within RELAY_FAST_MS, Équilibré waits for
        // the opener (the model then continues it instead of writing its own introduction).
        var h = ContinuingHandler(0);
        var p = Pipeline(h, Settings(), reactivity: Reactif.Equilibre);
        Assert.True(p.WillSpeculate);
        Assert.Null(p.RelayStartMs);

        var s = await TwoAnswers(p);

        Assert.NotNull(s[0].ContinueOpenMs);
        Assert.Null(s[0].SpeculationSkipped);
        Assert.Null(s[1].ContinueOpenMs);
        Assert.True(s[1].SpeculationSkipped);
        Assert.True(s[1].Continued);
        Assert.NotNull(p.RelayStartMs);
        Assert.False(p.WillSpeculate);
        // The second continuation is the serial one: it sees the opener.
        var second = h.Requests.Where(r => r.Model == "big").Last();
        Assert.Contains("The first sentence of your answer", second.System);
    }

    [Fact]
    public async Task Slow_relay_model_keeps_speculating()
    {
        var p = Pipeline(ContinuingHandler(80), Settings(v => v["RELAY_FAST_MS"] = "20"), reactivity: Reactif.Equilibre);

        var s = await TwoAnswers(p);

        Assert.All(s, x => Assert.NotNull(x.ContinueOpenMs));
        Assert.True(p.RelayStartMs >= 80, $"relayStartMs {p.RelayStartMs}");
        Assert.True(p.WillSpeculate);
    }

    [Theory]
    [InlineData(Reactif.Rapide, "1500", true)]
    [InlineData(Reactif.Equilibre, "0", true)]
    [InlineData(Reactif.Qualite, "1500", false)]
    public async Task Fast_relay_rule_applies_to_equilibre_only(string reactivity, string fastMs, bool speculates)
    {
        var p = Pipeline(ContinuingHandler(0), Settings(v => v["RELAY_FAST_MS"] = fastMs), reactivity: reactivity);

        var s = await TwoAnswers(p);

        Assert.Equal(speculates, s[1].ContinueOpenMs is not null);
        Assert.Null(s[1].SpeculationSkipped);
        Assert.Equal(speculates, p.WillSpeculate);
    }

    [Fact]
    public async Task Rapide_uses_the_fast_route_and_falls_back_when_it_is_down()
    {
        Func<FakeRequest, HttpResponseMessage> fast(bool up) => r => r.Model == "quick"
            ? up ? Stream(new ScriptedStream(Sse([" Vite."]))) : PlainText(HttpStatusCode.ServiceUnavailable, "down")
            : Stream(new ScriptedStream(Sse([" Lent."])));
        foreach (var (up, expected, models) in new[] { (true, "Avec plaisir. Vite.", new[] { "quick" }), (false, "Avec plaisir. Lent.", new[] { "quick", "big" }) })
        {
            var h = new FakeHandler((req, _) => Task.FromResult(
                !req.IsStream ? Completion("Q ?")
                : req.Model is "quick" or "big" ? fast(up)(req)
                : Stream(new ScriptedStream(DeltaLine("Avec plaisir."), DoneLine))));
            var s = Settings(v => v["CONTINUE_MODEL_FAST"] = "quick");
            var events = await Run(Pipeline(h, s, reactivity: Reactif.Rapide), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
            Assert.Equal(expected, Text(events));
            Assert.Equal(models, h.Requests.Where(r => r.Model is "quick" or "big").Select(r => r.Model));
        }
    }

    [Fact]
    public async Task Equilibre_ignores_the_fast_route()
    {
        var h = RelayHandler([DeltaLine("Avec plaisir."), DoneLine], _ => Stream(new ScriptedStream(Sse([" Suite."]))));
        var events = await Run(Pipeline(h, Settings(v => v["CONTINUE_MODEL_FAST"] = "quick"), reactivity: Reactif.Equilibre),
            new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
        Assert.Equal("Avec plaisir. Suite.", Text(events));
        Assert.DoesNotContain(h.Requests, r => r.Model == "quick");
    }

    [Fact]
    public async Task Slow_speculation_open_never_delays_the_opener()
    {
        // The relay route answers its headers only after reading the prompt (seconds on the real model).
        var h = new FakeHandler(async (req, ct) =>
        {
            if (!req.IsStream) return Completion("Q ?");
            if (req.Model == "big")
            {
                await Task.Delay(500, ct);
                return Stream(new ScriptedStream(Sse([" Suite."])));
            }
            return Stream(new ScriptedStream(DeltaLine("Avec plaisir."), DoneLine));
        });
        var events = await Run(Pipeline(h, Settings(), reactivity: Reactif.Equilibre), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Avec plaisir. Suite.", Text(events));
        var s = Stats(events);
        Assert.True(s.FirstTokenMs < 300, $"firstTokenMs {s.FirstTokenMs}"); // the opener did not wait for the speculation
        Assert.True(s.ContinueOpenMs < 300, $"continueOpenMs {s.ContinueOpenMs}");
    }

    [Fact]
    public async Task Reasoning_in_the_continuation_is_not_said_and_a_runaway_stops()
    {
        // A closed block: only the answer after it.
        var h = RelayHandler([DeltaLine("Avec plaisir."), DoneLine],
            _ => Stream(new ScriptedStream(Sse(["<think>Let me think.</think>", "Il est quatre heures."]))));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
        Assert.Equal("Avec plaisir. Il est quatre heures.", Text(events));

        // A runaway block (never closed, endless): reading stops past MaxThinkingChars and the opener stands.
        var chunk = new string('x', 500);
        var endless = new ScriptedStream([DeltaLine("<think>"), .. Enumerable.Repeat<object>(DeltaLine(chunk), 20)]) { HangAtEnd = true };
        h = RelayHandler([DeltaLine("Avec plaisir."), DoneLine], _ => Stream(endless));
        events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
        Assert.Equal("Avec plaisir. ", Text(events)); // the space that releases the final opener to the voice
        Assert.False(Stats(events).Continued);
    }

    [Fact]
    public async Task Opener_stops_after_its_first_sentence()
    {
        // Gemma runs on into the answer in its own words: only the reaction is spoken, the relay answers.
        var opener = new ScriptedStream(DeltaLine("Ah, la tour Eiffel !"), DeltaLine(" C'est un monument de Paris."), DoneLine);
        var cont = new ScriptedStream(DeltaLine(" Elle date de 1889."), DoneLine);
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Parle-moi de la tour Eiffel.")
            : req.Model == "big" ? Stream(cont)
            : Stream(opener)));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Ah, la tour Eiffel ! Elle date de 1889.", Text(events));
        Assert.True(Stats(events).OpenerCut);
        // The final opener ends with a space before the relay model's first word, so the voice speaks it at once.
        Assert.Equal(["Ah, la tour Eiffel !", " ", "Elle date de 1889."], events.OfType<TextDelta>().Select(d => d.Text));
    }

    [Theory]
    [InlineData("Le Louvre, je vois !", "je vois")]
    [InlineData("Vous voulez savoir quoi maintenant ?", "question")]
    public async Task An_opener_that_breaks_its_rules_is_replaced_before_it_is_said(string said, string problem)
    {
        // Gemma E4B still comments on the question or asks one now and then: none of it is shown or spoken.
        var opener = new ScriptedStream(DeltaLine(said[..6]), DeltaLine(said[6..]), DoneLine);
        var cont = new ScriptedStream(DeltaLine(" C'est un musée de Paris."), DoneLine);
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Parle-moi du Louvre.")
            : req.Model == "big" ? Stream(cont)
            : Stream(opener)));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal(["D'accord.", " ", "C'est un musée de Paris."], events.OfType<TextDelta>().Select(d => d.Text));
        Assert.Equal($"{said} ({problem})", Stats(events).OpenerReplaced);
    }

    [Fact]
    public void Opener_guard_keeps_a_reaction_and_varies_its_fallback()
    {
        Assert.Null(OpenerGuard.Problem("Ah, la tour Eiffel !"));
        Assert.Null(OpenerGuard.Problem("Les avions, d'accord."));
        Assert.Equal("bonne question", OpenerGuard.Problem("Bonne question."));
        Assert.Equal("je vois", OpenerGuard.Problem("Je vois."));
        Assert.Equal("Avec plaisir !", OpenerGuard.Fallback(["D'accord."]));
        Assert.Equal("D'accord.", OpenerGuard.Fallback(OpenerGuard.Fallbacks));
    }

    [Fact]
    public async Task Cut_opener_keeps_the_speculation()
    {
        // The cut lands on a sentence end, so the speculation continues it: no second relay request.
        var words = string.Join(' ', Enumerable.Range(1, 27).Select(i => "mot" + i));
        var opener = new ScriptedStream(DeltaLine(words), DeltaLine(". Et encore"), DoneLine);
        var cont = new ScriptedStream(DeltaLine(" La suite."), DoneLine);
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Q ?")
            : req.Model == "big" ? Stream(cont)
            : Stream(opener)));
        var events = await Run(Pipeline(h, Settings(), reactivity: Reactif.Rapide), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal(words + ". La suite.", Text(events));
        var s = Stats(events);
        Assert.True(s.OpenerCut);
        Assert.True(s.Continued);
        Assert.NotNull(s.ContinueOpenMs);
        Assert.Single(h.Requests, r => r.Model == "big");
        Assert.True(cont.Disposed);
    }

    [Fact]
    public async Task Empty_opener_discards_the_speculation()
    {
        var cont = new ScriptedStream(DeltaLine("jamais lu"), DoneLine);
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Q ?")
            : req.Model == "big" ? Stream(cont)
            : Stream(new ScriptedStream(DoneLine))));
        var events = await Run(Pipeline(h, Settings(), reactivity: Reactif.Equilibre), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("", Text(events));
        Assert.True(cont.Disposed);
        Assert.Null(Stats(events).Continued); // no continuation ran
    }

    [Fact]
    public async Task Cancelled_answer_discards_the_speculation()
    {
        using var cts = new CancellationTokenSource();
        // The answer is cancelled mid-opener: the speculation must drain to its end, not hang.
        // The plain opener is held until it is whole, so the cancel comes with the question, while it streams.
        var opener = new ScriptedStream(DeltaLine("Début"), (Func<Task>)(async () => await Task.Delay(200)), DoneLine);
        var cont = new ScriptedStream(DeltaLine("jamais lu"), DoneLine);
        var h = new FakeHandler((req, _) => Task.FromResult(
            !req.IsStream ? Completion("Q ?")
            : req.Model == "big" ? Stream(cont)
            : Stream(opener)));
        var p = Pipeline(h, Settings(), reactivity: Reactif.Equilibre);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var e in p.RunAsync(new AnswerRequest(Wav, PipelineMode.Answer, Relay: true), cts.Token))
            {
                if (e is TextDelta or QuestionReady) cts.Cancel();
            }
        });
        Assert.True(cont.Disposed);
    }

    [Fact]
    public async Task Search_path_never_opens_a_speculation()
    {
        var h = new FakeHandler((req, _) => Task.FromResult(
            req.Uri.AbsolutePath.EndsWith("/search/web-search")
                ? Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"Météo\",\"url\":\"https://a.ex/\",\"snippet\":\"Neige.\"}]}")
                : !req.IsStream ? Completion("oui") // the pending search confirmed: fixedText, searchTask set
                : req.Model == "big" ? Stream(new ScriptedStream(Sse(["Résultats."])))
                : throw new InvalidOperationException("no opener stream on the search path")));
        var pending = new PersonalAssistant.VoiceChat.Core.Search.PendingSearch(
            "Quelle météo ?", "météo", DateTimeOffset.UtcNow.AddMinutes(1), null, null);
        var s = Settings(v => v["WEB_SEARCH_TOOL"] = "web-search");
        var events = await Run(SearchPipeline(h, s),
            new AnswerRequest(Wav, PipelineMode.Answer, Relay: true, WebSearch: true, Pending: pending));

        // (the handler throws if an opener stream opens at all: the test fails if it does)
        Assert.Contains("Résultats.", Text(events));
        // The continuation here is the search one (tool result), not a speculation.
        var cont = h.Requests.Single(r => r.IsStream && r.Model == "big");
        Assert.DoesNotContain("\"partial\"", cont.Body);
    }

    [Fact]
    public async Task Speculative_model_repeating_the_opener_is_deduplicated()
    {
        // A route that ignores the partial turn and restates the opener: ContinuationFilter drops the repeat.
        var h = RelayHandler(Sse(["Les avions, d'accord."]),
            _ => Stream(new ScriptedStream(Sse(["Les avions, d'accord! Elles volent."]))));
        var events = await Run(Pipeline(h, Settings(), reactivity: Reactif.Equilibre), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));

        Assert.Equal("Les avions, d'accord. Elles volent.", Text(events));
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
        var h = RelayHandler(Sse(["Avec plaisir."]), _ => PlainText(HttpStatusCode.InternalServerError, "nope"));
        var events = await Run(Pipeline(h, Settings()), new AnswerRequest(Wav, PipelineMode.Answer, Relay: true));
        Assert.Equal("Avec plaisir. ", Text(events)); // the space that releases the final opener to the voice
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

        var r2 = RelayHandler(Sse(["Avec plaisir."]), _ => Stream(new ScriptedStream(Sse(["Oui."]))));
        await Run(Pipeline(r2, Settings(v => v["EXPRESSIVE_PROMPT"] = "EXPRESSIF")), new AnswerRequest(Wav, PipelineMode.Answer, Expressive: true, Relay: true));
        Assert.Contains("EXPRESSIF The first sentence of your answer", r2.Requests.Single(r => r.Model == "big").System);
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
