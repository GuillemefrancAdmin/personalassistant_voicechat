using System.Net;
using System.Net.Sockets;
using PersonalAssistant.VoiceChat.Browser;
using PersonalAssistant.VoiceChat.Core.Browsing;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class NetworkGuardTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.8.9.10", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.168.1.10", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("100.128.0.1", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("93.184.215.14", true)]
    [InlineData("::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fd12:3456::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    public void Classifies_addresses(string address, bool isPublic) =>
        Assert.Equal(isPublic, NetworkGuard.IsPublic(IPAddress.Parse(address)));

    private static NetworkGuard Guard(params (string Host, string[] Addresses)[] dns) => new((host, _) =>
    {
        var hit = dns.FirstOrDefault(d => d.Host == host);
        if (hit.Host is null) throw new SocketException((int)SocketError.HostNotFound);
        return Task.FromResult(hit.Addresses.Select(IPAddress.Parse).ToArray());
    });

    [Theory]
    [InlineData("https://cine.ex/horaires", null)]
    [InlineData("http://127.0.0.1:6333/collections", "adresse locale refusée")]
    [InlineData("http://localhost:4000/v1", "adresse locale refusée")]
    [InlineData("http://localaitools:4000/v1", "adresse locale refusée")]
    [InlineData("http://printer.local/", "adresse locale refusée")]
    [InlineData("http://[::1]:8765/mcp", "adresse locale refusée")]
    [InlineData("http://rebind.ex/", "adresse locale refusée")]
    [InlineData("http://mixed.ex/", "adresse locale refusée")]
    [InlineData("http://nowhere.ex/", "adresse locale refusée")]
    [InlineData("file:///C:/Windows/win.ini", "adresse refusée (file)")]
    [InlineData("ftp://cine.ex/", "adresse refusée (ftp)")]
    public async Task Checks_urls(string url, string? expected)
    {
        var guard = Guard(("cine.ex", ["93.184.215.14"]), ("rebind.ex", ["192.168.1.1"]), ("mixed.ex", ["8.8.8.8", "10.0.0.1"]));
        Assert.Equal(expected, await guard.CheckAsync(new Uri(url), default));
    }

    [Fact]
    public void Page_text_is_cleaned_and_capped()
    {
        Assert.Equal("Titre\n\nPara un", PlaywrightPageBrowser.Clean("  Titre \r\n\n\n\t Para\u00A0  un  ", 100));
        Assert.Equal("abc…", PlaywrightPageBrowser.Clean("abcdef", 3));
    }
}

/// <summary>The real headless Edge. Passes without checking when Edge cannot start on this machine (CI); needs the
/// internet for the public page.</summary>
public class PlaywrightBrowserTests
{
    private static readonly PageReadOptions Options = new(6000, 40, true, TimeSpan.FromSeconds(20));

    [Fact]
    public async Task Reads_a_public_page_and_refuses_a_local_one()
    {
        await using var browser = new PlaywrightPageBrowser("msedge");
        if (await browser.CheckAsync(default) is { } reason)
        {
            // PAVC_REQUIRE_BROWSER=1 makes a missing browser a failure (to prove the test really ran).
            Assert.True(Environment.GetEnvironmentVariable("PAVC_REQUIRE_BROWSER") != "1", reason);
            return;
        }
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await using var session = await browser.BeginSessionAsync(default);

        var page = await session.ReadAsync(new Uri("https://example.com/"), Options, default);
        if (page.Error is { } error && error.Contains("ERR_INTERNET_DISCONNECTED")
            && Environment.GetEnvironmentVariable("PAVC_REQUIRE_BROWSER") != "1") return; // offline machine
        Assert.True(page.Ok, page.Error);
        Assert.Contains("Example Domain", page.Title);
        Assert.Contains("documentation", page.Text, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(page.Links);
        Assert.True(page.Screenshot is { Length: > 1000 });

        var local = await session.ReadAsync(new Uri($"http://127.0.0.1:{port}/"), Options, default);
        Assert.Equal("adresse locale refusée", local.Error);
        Assert.False(listener.Pending()); // nothing reached the local port
    }

    [Fact]
    public async Task Frames_of_the_page_reach_the_view_while_it_is_read()
    {
        await using var browser = new PlaywrightPageBrowser("msedge");
        if (await browser.CheckAsync(default) is { } reason)
        {
            Assert.True(Environment.GetEnvironmentVariable("PAVC_REQUIRE_BROWSER") != "1", reason);
            return;
        }
        await using var session = await browser.BeginSessionAsync(default);
        var frames = new List<PageFrame>();
        var url = new Uri("https://example.com/");
        var options = new PageReadOptions(6000, 40, false, TimeSpan.FromSeconds(15), f => { lock (frames) frames.Add(f); });
        var page = await session.ReadAsync(url, options, default);
        if (page.Error is { } error && error.Contains("ERR_INTERNET_DISCONNECTED")
            && Environment.GetEnvironmentVariable("PAVC_REQUIRE_BROWSER") != "1") return; // offline machine
        Assert.True(page.Ok, page.Error);
        Assert.Null(page.Screenshot); // not asked for the model...
        PageFrame[] seen;
        lock (frames) seen = [.. frames];
        Assert.NotEmpty(seen); // ...but the view got the settled page at least
        Assert.All(seen, f =>
        {
            Assert.Equal(url, f.Url);
            Assert.True(f.Jpeg.Length > 500);
            Assert.Equal([(byte)0xFF, (byte)0xD8], f.Jpeg[..2]); // JPEG
        });
    }
}
