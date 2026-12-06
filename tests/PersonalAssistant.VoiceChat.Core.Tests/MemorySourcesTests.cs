using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Long-term memories reported by the proxy's Mem0 hook: headers, tags and the pipeline.</summary>
public class MemorySourcesTests
{
    internal static string Encode(params (string Tag, string Memory)[] items) => Convert.ToBase64String(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(items.Select(i => new { tag = i.Tag, memory = i.Memory }))));

    private static HttpResponseMessage WithMemories(HttpResponseMessage response, string? encoded)
    {
        if (encoded is not null)
        {
            response.Headers.TryAddWithoutValidation(MemoryHeaders.Memories, encoded);
            response.Headers.TryAddWithoutValidation(MemoryHeaders.Count, "2");
        }
        return response;
    }

    private static string Decoded(string base64) => Encoding.UTF8.GetString(Convert.FromBase64String(base64));

    [Fact]
    public void An_answer_names_its_question_and_only_what_was_asked_for()
    {
        var plain = MemoryHeaders.ForAnswer("Bonjour", cite: false);
        Assert.Equal("Bonjour", Decoded(plain[MemoryHeaders.Query]));
        Assert.False(plain.ContainsKey(MemoryHeaders.Context));
        Assert.False(plain.ContainsKey(MemoryHeaders.Profile));
        Assert.False(plain.ContainsKey(MemoryHeaders.Cite));

        var all = MemoryHeaders.ForAnswer("Oui, deux filles.", cite: true, context: "  Tu as des enfants ?  ", profile: true);
        Assert.Equal("Oui, deux filles.", Decoded(all[MemoryHeaders.Query]));
        Assert.Equal("Tu as des enfants ?", Decoded(all[MemoryHeaders.Context]));
        Assert.Equal("1", all[MemoryHeaders.Profile]);
        Assert.Equal("1", all[MemoryHeaders.Cite]);
        Assert.False(MemoryHeaders.ForAnswer("x", false, context: "   ").ContainsKey(MemoryHeaders.Context)); // blank: none
        Assert.False(plain.ContainsKey(MemoryHeaders.Speaker));
    }

    [Theory]
    [InlineData("a4054874b7404ca18128a30cce1bac08", true)]
    [InlineData("lea_01-x", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("../autre", false)]
    [InlineData("a b", false)]
    [InlineData("Hélène", false)]
    public void The_speaker_is_named_only_with_a_plain_profile_id(string? id, bool sent)
    {
        var h = MemoryHeaders.ForAnswer("Bonjour", cite: false, speakerId: id);
        Assert.Equal(sent, h.ContainsKey(MemoryHeaders.Speaker));
        if (sent) Assert.Equal(id, h[MemoryHeaders.Speaker]);
        Assert.False(MemoryHeaders.IsSpeakerId(new string('a', 65)));
    }

    [Fact]
    public void The_context_is_cut_to_its_last_300_characters()
    {
        var long_ = string.Concat(Enumerable.Repeat("mot ", 200)) + "FIN";
        var cut = Decoded(MemoryHeaders.EncodeContext(long_)!);
        Assert.True(cut.Length <= MemoryHeaders.ContextMaxChars);
        Assert.EndsWith("FIN", cut);
        Assert.Null(MemoryHeaders.EncodeContext(null));
        Assert.Null(MemoryHeaders.EncodeContext(""));
    }

    [Theory]
    [InlineData("Ah, la mécanique ! Tu as des enfants ?", "Tu as des enfants ?")]
    [InlineData("C'est super. Tu fais ça depuis longtemps ? Moi j'adore ça.", "Tu fais ça depuis longtemps ?")]
    [InlineData("Il faut régler les paramètres. Bon courage.", "Bon courage.")]
    [InlineData("Oui, je t'entends très bien. [sigh] Et toi ça va ?", "Et toi ça va ?")]
    [InlineData("Bonne idée [M1]. Voilà.", "Voilà.")]
    [InlineData("Une seule phrase", "Une seule phrase")]
    [InlineData("Première. Deuxième. Troisième. Quatrième.", "Quatrième.")]
    // a question further back than the last three sentences is not what the user is answering
    [InlineData("Tu as des enfants ? Un. Deux. Trois.", "Trois.")]
    public void The_last_thing_the_assistant_said_is_its_question_or_its_last_sentence(string answer, string expected) =>
        Assert.Equal(expected, MemoryHeaders.LastSentence(answer));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[sigh]")]
    public void Nothing_said_gives_no_context(string? answer) => Assert.Null(MemoryHeaders.LastSentence(answer));

    [Fact]
    public void Decodes_the_memories_header()
    {
        var m = MemoryHeaders.Decode(Encode(("M1", "Habite au Saguenay"), ("M2", "Aime le café noir")));
        Assert.Equal([new UsedMemory("M1", "Habite au Saguenay"), new UsedMemory("M2", "Aime le café noir")], m);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pas du base64 !")]
    [InlineData("eyJ0YWciOiJNMSJ9")] // {"tag":"M1"}: not a list
    [InlineData("W3sidGFnIjoiTTEifV0=")] // [{"tag":"M1"}]: no text
    public void A_malformed_header_gives_no_memories(string? value) => Assert.Empty(MemoryHeaders.Decode(value));

    [Theory]
    [InlineData("Il fait beau [M1].", new[] { "M1" })]
    [InlineData("Café [M1, M2] noir.", new[] { "M1", "M2" })]
    [InlineData("Café [M2][M1] noir [m2].", new[] { "M2", "M1" })]
    [InlineData("Rien [à] voir [M].", new string[0])]
    public void Finds_the_cited_tags(string text, string[] expected) => Assert.Equal(expected, MemoryTags.Cited(text));

    [Fact]
    public void Strips_the_tags_with_the_space_before()
    {
        Assert.Equal("Le 3 septembre. Café noir.", MemoryTags.Strip("Le 3 septembre [M1]. Café [M1, M2] noir [M2][M1]."));
        Assert.Equal("Rien [à] voir.", MemoryTags.Strip("Rien [à] voir."));
    }

    [Fact]
    public void Marks_which_memories_the_answer_cites()
    {
        var marked = MemoryTags.Mark([new UsedMemory("M1", "a"), new UsedMemory("M2", "b")], "Oui [M1].");
        Assert.Equal([new CitedMemory("M1", "a", true), new CitedMemory("M2", "b", false)], marked);
    }

    [Fact]
    public void Merges_lists_by_tag()
    {
        var merged = MemoryHeaders.Merge([new UsedMemory("M1", "a"), new UsedMemory("M2", "b")], [new UsedMemory("M2", "b2"), new UsedMemory("M3", "c")]);
        Assert.Equal([new UsedMemory("M1", "a"), new UsedMemory("M2", "b2"), new UsedMemory("M3", "c")], merged);
    }

    [Fact]
    public async Task The_stream_sends_extra_headers_and_reads_the_memories()
    {
        var encoded = Encode(("M1", "Habite au Saguenay"));
        var h = new FakeHandler((_, _) => Task.FromResult(WithMemories(Stream(new ScriptedStream(Sse(["Oui."]))), encoded)));
        var client = new LiteLlmClient(new HttpClient(h), "http://llm:4000/v1", "sk");
        await using var s = await client.OpenStreamAsync(ChatPayloads.Text("m", "s", "q", true), default,
            new Dictionary<string, string> { [MemoryHeaders.Cite] = "1" });
        Assert.Equal("1", h.Requests[0].Header(MemoryHeaders.Cite));
        Assert.Equal([new UsedMemory("M1", "Habite au Saguenay")], s.Memories);
    }

    private static readonly string Encoded = Encode(("M1", "Habite au Saguenay"), ("M2", "Aime le café noir"));

    private static async Task<(FakeHandler Handler, List<PipelineEvent> Events)> Run(AnswerRequest req, bool openerMemories = false)
    {
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big" });
        var h = new FakeHandler((r, _) =>
        {
            if (!r.IsStream) return Task.FromResult(Completion("Où est-ce que j'habite ?"));
            var big = r.Model == "big";
            var body = Stream(new ScriptedStream(Sse([big ? "Au Saguenay [M1]." : "Avec plaisir."])));
            return Task.FromResult(WithMemories(body, big || openerMemories ? Encoded : null));
        });
        var pipeline = new AnswerPipeline(new LiteLlmClient(new HttpClient(h), s.LiteLlmBaseUrl, ""), s, new FakeTimeProvider());
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(req)) events.Add(e);
        return (h, events);
    }

    private static AnswerRequest Typed(bool relay, bool cite) =>
        new([], PipelineMode.Answer, Relay: relay, QuestionText: "Où est-ce que j'habite ?", CiteMemory: cite);

    [Fact]
    public async Task Relay_reports_the_continuations_memories_before_its_text()
    {
        var (h, events) = await Run(Typed(relay: true, cite: true));
        var used = Assert.Single(events.OfType<MemoriesUsed>());
        Assert.Equal(2, used.Memories.Count);
        var i = events.IndexOf(used);
        var text = string.Concat(events.Skip(i + 1).OfType<TextDelta>().Select(d => d.Text));
        Assert.Contains("Saguenay [M1]", text);
        Assert.All(h.Requests.Where(r => r.IsStream), r => Assert.Equal("1", r.Header(MemoryHeaders.Cite)));
    }

    [Fact]
    public async Task Without_the_option_no_citation_is_asked_and_memories_are_still_reported()
    {
        var (h, events) = await Run(Typed(relay: true, cite: false));
        Assert.Single(events.OfType<MemoriesUsed>());
        Assert.All(h.Requests, r => Assert.Null(r.Header(MemoryHeaders.Cite)));
    }

    [Fact]
    public async Task The_opener_reports_its_memories_too()
    {
        var (_, events) = await Run(Typed(relay: false, cite: true), openerMemories: true);
        Assert.Single(events.OfType<MemoriesUsed>());
        Assert.True(events.FindIndex(e => e is MemoriesUsed) < events.FindIndex(e => e is TextDelta));
    }

    private static string? DecodedQuery(FakeRequest r) =>
        r.Header(MemoryHeaders.Query) is { } v ? Encoding.UTF8.GetString(Convert.FromBase64String(v)) : null;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_answer_stream_names_the_question_whatever_the_citation_option(bool cite)
    {
        var (h, _) = await Run(Typed(relay: true, cite: cite));
        var streams = h.Requests.Where(r => r.IsStream).ToList();
        Assert.Equal(2, streams.Count); // opener and continuation
        Assert.All(streams, r => Assert.Equal("Où est-ce que j'habite ?", DecodedQuery(r)));
    }

    [Fact]
    public async Task The_search_continuation_names_the_original_question_without_the_hint()
    {
        var s = AppSettings.FromValues(new Dictionary<string, string>
            { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big", ["WEB_SEARCH_TOOL"] = "web-search" });
        var h = new FakeHandler((r, _) =>
        {
            if (r.Uri.AbsolutePath.EndsWith("/search/web-search"))
                return Task.FromResult(Json(System.Net.HttpStatusCode.OK, "{\"results\":[{\"title\":\"Météo\",\"url\":\"https://a.ex/\",\"snippet\":\"Neige.\"}]}"));
            if (!r.IsStream) return Task.FromResult(Completion("OUI"));
            return Task.FromResult(Stream(new ScriptedStream(Sse(["Il neige."]))));
        });
        var http = new HttpClient(h);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 15, 0, 0, TimeSpan.Zero));
        var pipeline = new AnswerPipeline(new LiteLlmClient(http, s.LiteLlmBaseUrl, ""), s, time,
            new Search.WebSearchClient(http, s.LiteLlmBaseUrl, "", s.WebSearchTool, 5), reactivity: Reactif.Qualite);
        var pending = new Search.PendingSearch("Quel temps à Jonquière ?", "météo Jonquière", time.GetUtcNow().AddMinutes(1), null, null);
        await foreach (var _ in pipeline.RunAsync(new AnswerRequest([], PipelineMode.Answer, Relay: true, WebSearch: true,
            Pending: pending, QuestionText: "oui"))) { }
        var continuation = h.Requests.Single(r => r.IsStream && r.Model == "big");
        Assert.Equal("Quel temps à Jonquière ?", DecodedQuery(continuation));
    }

    [Fact]
    public async Task Transcription_and_audio_requests_never_ask_for_citations()
    {
        var (h, _) = await Run(new AnswerRequest([1, 2, 3], PipelineMode.Answer, Relay: true, CiteMemory: true));
        Assert.All(h.Requests.Where(r => r.HasAudio), r => Assert.Null(r.Header(MemoryHeaders.Cite)));
        Assert.All(h.Requests.Where(r => r.HasAudio), r => Assert.Null(r.Header(MemoryHeaders.Query)));
        var (t, events) = await Run(new AnswerRequest([1, 2, 3], PipelineMode.Transcribe, CiteMemory: true));
        Assert.All(t.Requests, r => Assert.Null(r.Header(MemoryHeaders.Cite)));
        Assert.All(t.Requests, r => Assert.Null(r.Header(MemoryHeaders.Query)));
        Assert.Empty(events.OfType<MemoriesUsed>());
    }
}
