using System.Net;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class NotebookClientTests
{
    internal static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "tests", "PersonalAssistant.VoiceChat.Core.Tests", "Fixtures", "notebooks", name);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException(name);
    }

    private static (NotebookClient Client, FakeHandler Handler) Client(Func<FakeRequest, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        var handler = new FakeHandler(respond);
        var client = new NotebookClient(new HttpClient(handler), "http://proxy:4000/v1", "sk-test", "notebooklm",
            "notebook_list", "notebook_ask", () => "Hélène");
        return (client, handler);
    }

    private static Task<HttpResponseMessage> Ok(string json) => Task.FromResult(Responses.Json(HttpStatusCode.OK, json));

    [Fact]
    public async Task List_reads_the_live_reply_and_calls_the_rest_route()
    {
        var (client, handler) = Client((_, _) => Ok(Fixture("list.json")));
        var result = await client.ListAsync(CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Contains(result.Notebooks!, n => n.Title == "etape de gestion de projet" && n.Id == "ad76b8d8-78f9-44a4-9607-71de93d042ea" && n.SourceCount == 24);
        var request = handler.Requests.Single();
        Assert.Equal("http://proxy:4000/mcp-rest/tools/call", request.Uri.ToString());
        Assert.Equal("Bearer sk-test", request.Authorization);
        Assert.Equal("H%C3%A9l%C3%A8ne", request.Header("X-Assistant-Name"));
        Assert.Equal("notebooklm", request.Json["server_id"]!.GetValue<string>());
        Assert.Equal("notebook_list", request.Json["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Ask_success_gives_the_answer_and_cited_ids_in_order()
    {
        var (client, handler) = Client((_, _) => Ok(Fixture("ask-success.json")));
        var answer = await client.AskAsync("Que dit le carnet sur les risques ?", "etape de gestion de projet", TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(NotebookStatus.Success, answer.Status);
        Assert.Equal("etape de gestion de projet", answer.Notebook);
        Assert.Contains("gestion des risques", answer.Answer);
        Assert.Equal("6877aed9-5ed2-44eb-977e-1d15c5228dd1", answer.CitedSourceIds[0]);
        Assert.Equal(answer.CitedSourceIds.Count, answer.CitedSourceIds.Distinct().Count());
        var args = handler.Requests.Single().Json["arguments"]!;
        Assert.Equal("etape de gestion de projet", args["notebook"]!.GetValue<string>());
        Assert.Equal("Que dit le carnet sur les risques ?", args["question"]!.GetValue<string>());
    }

    [Fact]
    public async Task Ask_not_found_gives_the_titles()
    {
        var (client, _) = Client((_, _) => Ok(Fixture("ask-not-found.json")));
        var answer = await client.AskAsync("test", "cuisine sauces", TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(NotebookStatus.NotFound, answer.Status);
        Assert.Contains("etape de gestion de projet", answer.Notebooks);
        Assert.Contains("No single notebook", answer.Error);
    }

    [Fact]
    public async Task Get_sources_maps_ids_to_titles()
    {
        var (client, handler) = Client((_, _) => Ok(Fixture("get.json")));
        var sources = await client.GetSourcesAsync("ad76b8d8-78f9-44a4-9607-71de93d042ea", CancellationToken.None);

        Assert.Contains(sources, s => s.Id == "6877aed9-5ed2-44eb-977e-1d15c5228dd1" && s.Title == "Free Download: ISO Project Management Plan Template");
        Assert.Equal("notebook_get", handler.Requests.Single().Json["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Http_error_and_invalid_json_are_errors()
    {
        var (failing, _) = Client((_, _) => Task.FromResult(Responses.PlainText(HttpStatusCode.InternalServerError, "boom")));
        var a = await failing.AskAsync("q", "n", TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(NotebookStatus.Error, a.Status);
        Assert.StartsWith("HTTP 500", a.Error);

        var (garbled, _) = Client((_, _) => Ok("{not json"));
        Assert.Equal("invalid JSON", (await garbled.AskAsync("q", "n", TimeSpan.FromSeconds(5), CancellationToken.None)).Error);
        Assert.Null((await garbled.ListAsync(CancellationToken.None)).Notebooks);
        Assert.Empty(await garbled.GetSourcesAsync("x", CancellationToken.None));
    }

    [Fact]
    public async Task Timeout_is_reported_and_caller_cancellation_throws()
    {
        var (client, _) = Client(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; });
        var answer = await client.AskAsync("q", "n", TimeSpan.FromMilliseconds(50), CancellationToken.None);
        Assert.Equal(NotebookStatus.Timeout, answer.Status);

        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.AskAsync("q", "n", TimeSpan.FromSeconds(30), cts.Token));
    }

    [Theory]
    [InlineData("http://proxy:4000/v1", "http://proxy:4000")]
    [InlineData("http://proxy:4000/v1/", "http://proxy:4000")]
    [InlineData("http://proxy:4000", "http://proxy:4000")]
    public void Proxy_root_drops_v1(string baseUrl, string expected) => Assert.Equal(expected, NotebookClient.ProxyRoot(baseUrl));

    [Fact]
    public void Tool_json_read_directly_when_not_wrapped() =>
        Assert.Equal("success", NotebookClient.ParseToolResult("""{"status":"success","notebooks":[]}""")!["status"]!.GetValue<string>());
}
