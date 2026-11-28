using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Conversation mode: the earlier turns in every answer request (design decision 3).</summary>
public class ConversationPipelineTests
{
    private const string Question = "Et une fourmi ?";
    private static readonly byte[] Wav = [1, 2, 3, 4];
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 15, 0, 0, TimeSpan.Zero);

    private static readonly ConversationTurn[] Turns =
    [
        new("Combien de pattes a une araignée ?", "Huit."),
        new("Et un insecte ?", "Six, comme tous les insectes."),
    ];

    private sealed class Router
    {
        public string Transcript { get; init; } = Question;
        public HttpStatusCode TranscriptStatus { get; init; } = HttpStatusCode.OK;
        public string Decision { get; init; } = "NON";
        public List<FakeRequest> Transcriptions { get; } = [];
        public List<FakeRequest> Lines { get; } = [];
        public List<FakeRequest> Gemma { get; } = [];
        public List<FakeRequest> Relay { get; } = [];

        public FakeHandler Handler => new((req, _) =>
        {
            lock (this) return Task.FromResult(Route(req));
        });

        private HttpResponseMessage Route(FakeRequest req)
        {
            if (req.Uri.AbsolutePath.EndsWith("/search/web-search"))
                return Json(HttpStatusCode.OK, "{\"results\":[{\"title\":\"Météo\",\"url\":\"https://a.ex/\",\"snippet\":\"Neige.\"}]}");
            if (!req.IsStream && req.HasAudio)
            {
                Transcriptions.Add(req);
                return TranscriptStatus == HttpStatusCode.OK ? Completion(Transcript) : PlainText(TranscriptStatus, "down");
            }
            if (!req.IsStream)
            {
                Lines.Add(req);
                return Completion(req.System == DefaultPrompts.SearchReply ? "AUTRE" : Decision);
            }
            if (req.Model == "big")
            {
                Relay.Add(req);
                return Stream(new ScriptedStream(Sse(["Elle en a six."])));
            }
            Gemma.Add(req);
            return Stream(new ScriptedStream(Sse(["Une fourmi a six pattes."])));
        }
    }

    private static AppSettings Settings(Action<Dictionary<string, string>>? edit = null)
    {
        var v = new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search" };
        edit?.Invoke(v);
        return AppSettings.FromValues(v);
    }

    private static async Task<List<PipelineEvent>> Run(Router r, AnswerRequest req, AppSettings? settings = null)
    {
        var s = settings ?? Settings();
        var http = new HttpClient(r.Handler);
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider(Now),
            new WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return events;
    }

    private static AnswerRequest Ask(bool relay = false, bool webSearch = false, IReadOnlyList<ConversationTurn>? history = null,
        PendingSearch? pending = null) =>
        new(Wav, PipelineMode.Answer, Relay: relay, WebSearch: webSearch, History: history ?? Turns, Pending: pending);

    /// <summary>"role:content" for text messages, "role:[audio]" or "role:[tool_calls]" otherwise.</summary>
    private static List<string> Messages(FakeRequest r) => r.Json["messages"]!.AsArray().Select(m =>
    {
        var role = m!["role"]!.GetValue<string>();
        var content = m["content"];
        if (m["tool_calls"] is not null) return $"{role}:[tool_calls]";
        if (content is JsonArray) return $"{role}:[audio]";
        return $"{role}:{content?.GetValue<string>()}";
    }).ToList();

    private static readonly string[] TurnMessages =
    [
        "user:Combien de pattes a une araignée ?", "assistant:Huit.",
        "user:Et un insecte ?", "assistant:Six, comme tous les insectes.",
    ];

    [Fact]
    public async Task Direct_answer_carries_the_turns_between_system_and_question()
    {
        var r = new Router();
        await Run(r, Ask());
        var m = Messages(Assert.Single(r.Gemma));
        Assert.StartsWith("system:", m[0]);
        Assert.Equal([.. TurnMessages, $"user:{Question}"], m.Skip(1));
    }

    [Fact]
    public async Task Relay_opener_and_continuation_carry_the_turns()
    {
        var r = new Router();
        await Run(r, Ask(relay: true));
        var opener = Messages(Assert.Single(r.Gemma));
        Assert.Equal([.. TurnMessages, $"user:{Question}"], opener.Skip(1));
        var continuation = Messages(Assert.Single(r.Relay));
        Assert.StartsWith("system:", continuation[0]);
        Assert.Equal([.. TurnMessages, $"user:{Question}"], continuation.Skip(1));
        Assert.Contains("« Une fourmi a six pattes. »", continuation[0]); // the spoken opener, in the system prompt
    }

    [Fact]
    public async Task Answer_from_the_audio_carries_the_turns_before_the_audio()
    {
        var r = new Router { TranscriptStatus = HttpStatusCode.InternalServerError };
        await Run(r, Ask());
        Assert.Equal([.. TurnMessages, "user:[audio]"], Messages(Assert.Single(r.Gemma)));
    }

    [Fact]
    public async Task Answer_after_a_confirmed_search_carries_the_turns()
    {
        var r = new Router { Transcript = "Oui." };
        var pending = new PendingSearch("Quelle est la météo ?", "météo Montréal", Now.AddMinutes(1));
        await Run(r, Ask(relay: true, webSearch: true, pending: pending));
        var m = Messages(Assert.Single(r.Relay));
        Assert.StartsWith("system:", m[0]);
        Assert.Equal(TurnMessages, m.Skip(1).Take(4));
        Assert.StartsWith("user:Quelle est la météo ?", m[5]);
        Assert.Equal(["assistant:[tool_calls]"], m.Skip(6).Take(1));
        Assert.StartsWith("tool:", m[7]);
    }

    [Fact]
    public async Task Window_is_applied()
    {
        var r = new Router();
        // The second turn is 44 characters: a cap of 50 keeps only it.
        await Run(r, Ask(), Settings(v => v["CONVERSATION_MAX_CHARS"] = "50"));
        Assert.Equal(["user:Et un insecte ?", "assistant:Six, comme tous les insectes.", $"user:{Question}"],
            Messages(Assert.Single(r.Gemma)).Skip(1));
    }

    [Fact]
    public async Task Question_transcription_and_transcribe_mode_carry_no_turns()
    {
        var r = new Router();
        await Run(r, Ask());
        Assert.Equal(["user:[audio]"], Messages(Assert.Single(r.Transcriptions)));

        var t = new Router();
        await Run(t, new AnswerRequest(Wav, PipelineMode.Transcribe, History: Turns));
        Assert.Equal(["user:[audio]"], Messages(Assert.Single(t.Gemma)));
    }

    [Fact]
    public async Task Search_decision_gets_the_last_two_turns_as_plain_context()
    {
        var r = new Router { Transcript = "Et demain ?" };
        ConversationTurn[] turns =
        [
            new("Bonjour.", "Bonjour !"),
            new("Quelle est la météo à Montréal aujourd'hui ?", "Je n'ai pas la météo sous la main. Voulez-vous que je cherche ?"),
            new("Oui.", "D'accord, je lance la recherche. " + new string('x', 400)),
        ];
        await Run(r, Ask(relay: true, webSearch: true, history: turns));
        var decision = Assert.Single(r.Lines);
        var messages = decision.Json["messages"]!.AsArray();
        Assert.Equal(2, messages.Count); // system + one user message: no chat turns
        var text = messages[1]!["content"]!.GetValue<string>();
        Assert.StartsWith("Conversation récente :\nQ : Quelle est la météo à Montréal aujourd'hui ?\nR : Je n'ai pas", text);
        Assert.DoesNotContain("Bonjour", text); // only the last 2 turns
        Assert.Contains("\nQ : Oui.\nR : D'accord, je lance la recherche. ", text);
        Assert.DoesNotContain(new string('x', 300), text); // the answer is cut to 300 characters
        Assert.EndsWith("\n\nNouvelle question : Et demain ?", text);
    }

    [Fact]
    public async Task Search_decision_without_history_is_the_question()
    {
        var r = new Router();
        await Run(r, Ask(relay: true, webSearch: true, history: []));
        Assert.Equal(Question, Assert.Single(r.Lines).Json["messages"]![1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Reply_classification_gets_no_context()
    {
        var r = new Router { Transcript = "Hmm, je ne sais pas trop, peut-être plus tard." };
        var pending = new PendingSearch("Quelle est la météo ?", "météo Montréal", Now.AddMinutes(1));
        await Run(r, Ask(relay: true, webSearch: true, pending: pending));
        var classification = r.Lines.Single(l => l.System == DefaultPrompts.SearchReply);
        var messages = classification.Json["messages"]!.AsArray();
        Assert.Equal(2, messages.Count);
        Assert.Equal("Hmm, je ne sais pas trop, peut-être plus tard.", messages[1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task No_history_gives_todays_request()
    {
        var withNone = new Router();
        await Run(withNone, Ask(relay: true, history: []));
        Assert.Equal(2, Messages(Assert.Single(withNone.Gemma)).Count);
        Assert.Equal(2, Messages(Assert.Single(withNone.Relay)).Count); // system (with the spoken opener), question
    }
}
