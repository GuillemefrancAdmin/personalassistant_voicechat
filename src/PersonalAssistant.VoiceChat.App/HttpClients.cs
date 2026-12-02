using System.Net.Http;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>The app's three HTTP clients. They stay three separate clients on purpose: the relay, the voice
/// server and the GitHub API are unrelated hosts, and sharing one connection pool across them would buy nothing
/// while making one host's idle behaviour apply to the others. What is centralised here is the shared default
/// (a bounded connect timeout) and the reason each client differs from the next.</summary>
internal static class HttpClients
{
    /// <summary>Builds a client over its own handler and sets the overall request timeout, which
    /// <see cref="HttpClient"/> otherwise defaults to 100 seconds.</summary>
    private static HttpClient Make(SocketsHttpHandler handler, TimeSpan timeout)
    {
        var client = new HttpClient(handler);
        client.Timeout = timeout;
        return client;
    }

    /// <summary>The relay (LLM) client: a streamed answer can take minutes, so the overall timeout is long.</summary>
    public static HttpClient Llm() =>
        Make(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) }, TimeSpan.FromSeconds(300));

    /// <summary>Voice Studio closes idle keep-alive connections after a few seconds, so a connection that has
    /// been idle longer than that is never reused.</summary>
    public static HttpClient Voice() =>
        Make(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(2),
        }, TimeSpan.FromSeconds(120));

    /// <summary>The GitHub update client. Redirects are not followed by the client: the release asset lives behind a
    /// signed URL on another host, and following the redirect would send the token there. The caller follows it
    /// itself, without the credential.</summary>
    public static HttpClient Releases() =>
        Make(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        }, Timeout.InfiniteTimeSpan); // each call sets its own limit
}
