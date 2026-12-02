using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The three HTTP clients of the app. What matters is that the GitHub one never follows a redirect on its
/// own: the release asset sits behind a signed URL on another host, and a client that followed it would carry the
/// token there.</summary>
public sealed class HttpClientsTests
{
    /// <summary>A loopback HTTP server: every path redirects to /signed, and /signed answers 200. It counts the
    /// requests it received, which is how many redirects the client followed.</summary>
    private sealed class RedirectServer : IDisposable
    {
        private readonly HttpListener _listener = new();

        public int Port { get; }
        public int Requests;

        public RedirectServer()
        {
            Port = FreePort();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            new Thread(Serve) { IsBackground = true }.Start();
        }

        // HttpListener cannot bind port 0, so a throwaway socket picks a free number.
        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private void Serve()
        {
            try
            {
                while (true)
                {
                    var context = _listener.GetContext();
                    Interlocked.Increment(ref Requests);
                    if (context.Request.RawUrl == "/signed")
                    {
                        context.Response.StatusCode = 200;
                    }
                    else
                    {
                        context.Response.StatusCode = 302;
                        context.Response.RedirectLocation = "/signed";
                    }
                    context.Response.Close();
                }
            }
            catch (Exception)
            {
                // Dispose stopped the listener: the server's job is over.
            }
        }

        public void Dispose()
        {
            try { _listener.Stop(); } catch (Exception) { }
        }
    }

    private static Uri Url(int port, string path) => new($"http://127.0.0.1:{port}{path}");

    [Fact]
    public async Task The_update_client_refuses_a_redirect_instead_of_following_it()
    {
        using var server = new RedirectServer();
        using var http = HttpClients.Releases();
        // The update client has no overall timeout of its own, so the test bounds the call.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var response = await http.GetAsync(Url(server.Port, "/releases"), cts.Token);
        Assert.Equal(302, (int)response.StatusCode);
        // The signed path was never asked for, so the token would not have travelled to it.
        Assert.Equal(1, Volatile.Read(ref server.Requests));
    }

    [Fact]
    public async Task The_relay_client_follows_the_same_redirect()
    {
        using var server = new RedirectServer();
        using var http = HttpClients.Llm();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var response = await http.GetAsync(Url(server.Port, "/v1"), cts.Token);
        Assert.Equal(200, (int)response.StatusCode);
        // It got to /signed only by following the redirect, so the server saw two requests.
        Assert.Equal(2, Volatile.Read(ref server.Requests));
    }

    [Fact]
    public void Each_client_is_its_own_connection_pool()
    {
        using var llm = HttpClients.Llm();
        using var voice = HttpClients.Voice();
        using var releases = HttpClients.Releases();
        Assert.NotSame(llm, voice);
        Assert.NotSame(voice, releases);
        Assert.NotSame(llm, releases);
    }
}
