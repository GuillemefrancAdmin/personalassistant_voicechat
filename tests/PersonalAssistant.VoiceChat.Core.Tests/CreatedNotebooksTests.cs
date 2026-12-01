using System.Diagnostics;
using System.Text.Json;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;
using PersonalAssistant.VoiceChat.Core.Text;
using static PersonalAssistant.VoiceChat.Core.Tests.Fakes.Responses;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Notebooks the proxy created during an answer: reported in a header or a stream chunk, shown, opened in Chrome.</summary>
public class CreatedNotebooksTests
{
    private static string Encoded(string json) => Uri.EscapeDataString(json);

    [Fact]
    public void Header_value_percent_encoded_with_accents()
    {
        var list = CreatedNotebooks.Parse(Encoded("""[{"id":"n1","title":"Plan de rénovation","url":"https://notebooklm.google.com/notebook/n1"}]"""));
        var n = Assert.Single(list);
        Assert.Equal("n1", n.Id);
        Assert.Equal("Plan de rénovation", n.Title);
        Assert.Equal("https://notebooklm.google.com/notebook/n1", n.Url);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("%7Bbroken")]
    [InlineData("""[{"title":"sans id"}]""")]
    [InlineData("""[{"id":"x","title":"  "}]""")]
    [InlineData("")]
    public void Malformed_or_incomplete_reports_give_nothing(string value) => Assert.Empty(CreatedNotebooks.Parse(value));

    [Fact]
    public void Stream_chunk_field_as_array_or_string()
    {
        var array = SseLineParser.Parse("""data: {"choices":[],"notebooklm_created":[{"id":"n1","title":"Plan"}]}""")!.Value;
        Assert.Equal("Plan", Assert.Single(array.Created!).Title);
        var text = SseLineParser.Parse("data: " + JsonSerializer.Serialize(new { choices = Array.Empty<object>(), notebooklm_created = Encoded("""[{"id":"n2","title":"Été"}]""") }))!.Value;
        Assert.Equal("Été", Assert.Single(text.Created!).Title);
        Assert.Null(SseLineParser.Parse(DeltaLine("bonjour").TrimEnd())!.Value.Created);
    }

    [Theory]
    [InlineData("n1", "https://notebooklm.google.com/notebook/n1", "https://notebooklm.google.com/notebook/n1")]
    [InlineData("n1", "https://notebook.google.com/notebook/n1", "https://notebooklm.google.com/notebook/n1")] // the proxy's url today
    [InlineData("n1", "https://exemple.com/x", "https://notebooklm.google.com/notebook/n1")]
    [InlineData("n1", "http://notebooklm.google.com/notebook/n1", "https://notebooklm.google.com/notebook/n1")]
    [InlineData("n1", "https://evil@notebooklm.google.com/x", "https://notebooklm.google.com/notebook/n1")]
    [InlineData("a b", null, "https://notebooklm.google.com/notebook/a%20b")]
    [InlineData("", null, null)]
    public void Only_notebooklm_addresses(string id, string? url, string? expected) => Assert.Equal(expected, NotebookLinks.Address(id, url));

    [Fact]
    public void Opener_uses_chrome_when_found_else_the_default_browser()
    {
        var started = new List<ProcessStartInfo>();
        var chrome = new NotebookOpener(() => @"C:\Chrome\chrome.exe", started.Add).Open("n1", "https://exemple.com/x");
        Assert.Equal(("https://notebooklm.google.com/notebook/n1", true), chrome);
        Assert.Equal(@"C:\Chrome\chrome.exe", started[0].FileName);
        Assert.False(started[0].UseShellExecute);
        Assert.Equal(["https://notebooklm.google.com/notebook/n1"], started[0].ArgumentList);

        var browser = new NotebookOpener(() => null, started.Add).Open("n1", null);
        Assert.Equal(("https://notebooklm.google.com/notebook/n1", false), browser);
        Assert.Equal("https://notebooklm.google.com/notebook/n1", started[1].FileName);
        Assert.True(started[1].UseShellExecute);

        Assert.Null(new NotebookOpener(() => "chrome.exe", started.Add).Open("  ", null));
        Assert.Equal(2, started.Count);
    }

    // --- in the answer pipeline ---

    private static async Task<List<PipelineEvent>> Answer(Func<HttpResponseMessage> continuation)
    {
        var handler = new FakeHandler((req, _) =>
        {
            if (!req.IsStream) return Task.FromResult(Completion("NON"));
            if (req.Model == "big") return Task.FromResult(continuation());
            return Task.FromResult(Stream(new ScriptedStream(Sse(["D'accord. "]))));
        });
        var s = AppSettings.FromValues(new Dictionary<string, string> { ["LITELLM_MODEL"] = "gemma", ["CONTINUE_MODEL"] = "big" });
        var pipeline = new AnswerPipeline(new LiteLlmClient(new HttpClient(handler), s.LiteLlmBaseUrl, ""), s, reactivity: Reactif.Qualite);
        var events = new List<PipelineEvent>();
        await foreach (var e in pipeline.RunAsync(new AnswerRequest([], PipelineMode.Answer, Relay: true, QuestionText: "Crée un carnet pour mon plan de rénovation.")))
            events.Add(e);
        return events;
    }

    private const string Created = """[{"id":"n1","title":"Plan de rénovation","url":"https://notebook.google.com/notebook/n1"}]""";

    [Fact]
    public async Task Created_during_a_streamed_answer_is_reported_once()
    {
        var events = await Answer(() =>
        {
            var r = Stream(new ScriptedStream(
                DeltaLine("C'est fait, le carnet est créé."),
                "data: " + JsonSerializer.Serialize(new { choices = Array.Empty<object>(), notebooklm_created = JsonDocument.Parse(Created).RootElement }) + "\n\n",
                DoneLine));
            r.Headers.TryAddWithoutValidation(CreatedNotebooks.Header, Encoded(Created)); // also in the header: still once
            return r;
        });
        var created = Assert.Single(events.OfType<NotebookCreated>());
        Assert.Equal("Plan de rénovation", created.Title);
        Assert.Equal("https://notebooklm.google.com/notebook/n1", created.Address);
        Assert.Contains("le carnet est créé", string.Concat(events.OfType<TextDelta>().Select(d => d.Text)));
        Assert.DoesNotContain("Plan de rénovation", string.Concat(events.OfType<TextDelta>().Select(d => d.Text))); // shown, never spoken
        Assert.True(events.FindIndex(e => e is NotebookCreated) < events.FindIndex(e => e is Completed));
    }

    [Fact]
    public async Task A_malformed_report_leaves_the_answer_intact()
    {
        var events = await Answer(() =>
        {
            var r = Stream(new ScriptedStream(Sse(["Voilà."])));
            r.Headers.TryAddWithoutValidation(CreatedNotebooks.Header, "%7Bpas du json");
            return r;
        });
        Assert.Empty(events.OfType<NotebookCreated>());
        Assert.Contains("Voilà.", string.Concat(events.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Single(events.OfType<Completed>());
    }
}
