using System.Net;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>The proxy's NotebookLM login: its expiry recognised, the catalog's state, the cookie header and the
/// <c>save_auth_tokens</c> call.</summary>
public class NotebookAuthTests
{
    // The server's text today (notebooklm-mcp-cli 0.16.10).
    private const string Expired = "Failed to list notebooks: Authentication expired. Run 'nlm login' in your terminal to re-authenticate. MCP users: the server should auto-detect the new credentials; if not, call the refresh_auth tool.";

    [Fact]
    public void The_current_server_message_is_an_expired_login_and_others_are_not()
    {
        Assert.True(NotebookAuth.IsExpired(Expired));
        Assert.True(new NotebookListResult(null, Expired).AuthExpired);
        Assert.False(NotebookAuth.IsExpired("unreachable: No such host is known."));
        Assert.False(NotebookAuth.IsExpired("HTTP 503: "));
        Assert.False(NotebookAuth.IsExpired(null));
        Assert.False(new NotebookListResult([], Expired).AuthExpired); // a list is never a failure
    }

    [Fact]
    public async Task An_expired_login_empties_the_catalog_and_a_later_list_restores_it()
    {
        var time = new FakeTimeProvider();
        NotebookListResult next = new([new NotebookInfo("a", "Thermoacoustic Stirling Engine")], null);
        var catalog = new NotebookCatalog(_ => Task.FromResult(next), TimeSpan.FromMinutes(5), time);
        await catalog.RefreshAsync();
        Assert.True(catalog.Available);

        next = new(null, Expired);
        await catalog.RefreshAsync();
        Assert.True(catalog.AuthExpired);
        Assert.False(catalog.Available); // the notebooks cannot be asked any more
        Assert.Equal(NotebookAuth.ExpiredReason, catalog.UnavailableReason);

        next = new(null, "unreachable: timeout");
        await catalog.RefreshAsync();
        Assert.False(catalog.AuthExpired); // another failure is reported as before
        Assert.StartsWith("le proxy ne donne pas les carnets", catalog.UnavailableReason);

        next = new(null, Expired);
        await catalog.RefreshAsync();
        next = new([new NotebookInfo("a", "Thermoacoustic Stirling Engine")], null);
        await catalog.RefreshAsync();
        Assert.False(catalog.AuthExpired);
        Assert.True(catalog.Available);
        Assert.Null(catalog.UnavailableReason);
    }

    [Fact]
    public void The_cookie_header_keeps_google_s_cookies_once_each()
    {
        const string json = """
            [
              {"name": "SID", "value": "s1", "domain": ".google.com", "path": "/"},
              {"name": "OSID", "value": "o1", "domain": "notebooklm.google.com"},
              {"name": "SID", "value": "other", "domain": "accounts.google.com"},
              {"name": "tracker", "value": "t", "domain": ".example.com"},
              {"name": "", "value": "x", "domain": ".google.com"},
              {"value": "nameless", "domain": ".google.com"}
            ]
            """;
        Assert.Equal("SID=s1; OSID=o1", NotebookAuth.CookieHeader(json));
        Assert.Null(NotebookAuth.CookieHeader("""[{"name": "a", "value": "b", "domain": "example.com"}]"""));
        Assert.Null(NotebookAuth.CookieHeader("{}"));
    }

    [Theory]
    [InlineData("Qu'est-ce que dit mon carnet sur les risques ?", true)]
    [InlineData("Regarde dans mes CARNETS", true)]
    [InlineData("Ouvre mon notebook Stirling", true)]
    [InlineData("Comment volent les avions ?", false)]
    public void A_question_about_the_notebooks_is_recognised(string question, bool expected) =>
        Assert.Equal(expected, NotebookAuth.MentionsNotebook(question));

    private static (NotebookClient Client, FakeHandler Handler) Client(HttpStatusCode code, string body)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Responses.Json(code, body)));
        return (new NotebookClient(new HttpClient(handler), "http://proxy:4000/v1", "sk-test", "notebooklm", "notebook_list", "notebook_ask"), handler);
    }

    [Fact]
    public async Task Save_tokens_sends_only_the_cookies_to_the_tool()
    {
        var (client, handler) = Client(HttpStatusCode.OK, """{"structuredContent": {"status": "success", "message": "saved"}}""");
        var result = await client.SaveAuthTokensAsync("SID=secret-canary", CancellationToken.None);

        Assert.True(result.Ok);
        var request = handler.Requests.Single();
        Assert.Equal("http://proxy:4000/mcp-rest/tools/call", request.Uri.ToString());
        Assert.Equal("save_auth_tokens", request.Json["name"]!.GetValue<string>());
        var args = request.Json["arguments"]!.AsObject();
        Assert.Equal(["cookies"], args.Select(a => a.Key));
        Assert.Equal("SID=secret-canary", args["cookies"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_tool_the_proxy_does_not_allow_is_a_refusal_and_never_echoes_the_cookies()
    {
        var (client, _) = Client(HttpStatusCode.Forbidden,
            """{"detail":{"error":"Tool save_auth_tokens is not allowed for server notebooklm. Contact proxy admin to allow this tool."}}""");
        var refused = await client.SaveAuthTokensAsync("SID=secret-canary", CancellationToken.None);
        Assert.False(refused.Ok);
        Assert.True(refused.Refused);
        Assert.DoesNotContain("secret-canary", refused.Error);

        var (failing, _) = Client(HttpStatusCode.OK, """{"structuredContent": {"status": "error", "error": "invalid cookies"}}""");
        var failed = await failing.SaveAuthTokensAsync("SID=secret-canary", CancellationToken.None);
        Assert.False(failed.Ok);
        Assert.False(failed.Refused);
        Assert.Equal("invalid cookies", failed.Error);
    }
}
