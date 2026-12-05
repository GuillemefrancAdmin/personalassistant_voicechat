using System.Net;
using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Tests.Fakes;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>The proxy's NotebookLM login: its expiry recognised and the catalog's state.</summary>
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

}
