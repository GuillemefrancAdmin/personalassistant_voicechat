using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using PersonalAssistant.VoiceChat.Core.Browsing;

namespace PersonalAssistant.VoiceChat.Browser;

/// <summary>Reads pages with the Edge (or Chrome) installed on the PC, headless, through Playwright. One browser per
/// app run, started on first use and closed after <see cref="IdleClose"/> unused; one private context per answer
/// (no cookies, storage or history kept, downloads and permissions refused), with every request checked by the
/// <see cref="NetworkGuard"/>.</summary>
public sealed partial class PlaywrightPageBrowser(string channel, NetworkGuard? guard = null) : IPageBrowser, IAsyncDisposable
{
    public static readonly TimeSpan IdleClose = TimeSpan.FromMinutes(5);
    private const int ViewportWidth = 1280;
    private const int ViewportHeight = 900;
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(1500);

    private readonly NetworkGuard _guard = guard ?? new NetworkGuard();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private int _sessions;
    private long _lastUsed = Environment.TickCount64;
    private Timer? _idle;

    public string Channel { get; } = channel;

    public async Task<string?> CheckAsync(CancellationToken ct)
    {
        try
        {
            await EnsureAsync(ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception e) when (e is PlaywrightException or InvalidOperationException or IOException)
        {
            var name = Channel == "chrome" ? "Chrome" : "Microsoft Edge";
            return $"{name} n'a pas pu démarrer : {FirstLine(e.Message)}";
        }
    }

    public async Task<IBrowseSession> BeginSessionAsync(CancellationToken ct)
    {
        var browser = await EnsureAsync(ct).ConfigureAwait(false);
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            AcceptDownloads = false,
            ViewportSize = new ViewportSize { Width = ViewportWidth, Height = ViewportHeight },
            Locale = "fr-CA",
            JavaScriptEnabled = true,
            ServiceWorkers = ServiceWorkerPolicy.Block,
            Permissions = [],
        }).ConfigureAwait(false);
        await context.RouteAsync("**/*", route => Route(route)).ConfigureAwait(false);
        Interlocked.Increment(ref _sessions);
        return new Session(this, context);
    }

    /// <summary>Every request: refused unless its address is public; media and fonts dropped. Documents and
    /// script requests are fetched without following redirects, so each redirect target is checked too.</summary>
    private async Task Route(IRoute route)
    {
        var request = route.Request;
        try
        {
            if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var url))
            {
                await route.AbortAsync("blockedbyclient").ConfigureAwait(false);
                return;
            }
            // data: and blob: are the page's own content, not network requests.
            if (url.Scheme is not ("data" or "blob")
                && await _guard.CheckAsync(url, CancellationToken.None).ConfigureAwait(false) is not null)
            {
                await route.AbortAsync("blockedbyclient").ConfigureAwait(false);
                return;
            }
            if (request.ResourceType is "media" or "font" or "websocket" or "eventsource" or "manifest")
            {
                await route.AbortAsync("blockedbyclient").ConfigureAwait(false);
                return;
            }
            if (request.ResourceType is "document" or "xhr" or "fetch" && request.Method == "GET")
            {
                var response = await route.FetchAsync(new RouteFetchOptions { MaxRedirects = 0 }).ConfigureAwait(false);
                if (response.Status is >= 300 and < 400 && response.Headers.TryGetValue("location", out var location))
                {
                    var target = new Uri(url, location);
                    if (await _guard.CheckAsync(target, CancellationToken.None).ConfigureAwait(false) is not null)
                    {
                        await route.AbortAsync("blockedbyclient").ConfigureAwait(false);
                        return;
                    }
                }
                if (response.Headers.TryGetValue("content-disposition", out var disposition)
                    && disposition.StartsWith("attachment", StringComparison.OrdinalIgnoreCase))
                {
                    await route.AbortAsync("blockedbyclient").ConfigureAwait(false);
                    return;
                }
                await route.FulfillAsync(new RouteFulfillOptions { Response = response }).ConfigureAwait(false);
                return;
            }
            await route.ContinueAsync().ConfigureAwait(false);
        }
        catch (PlaywrightException e)
        {
            Trace.WriteLine($"[browse] route {request.Url}: {FirstLine(e.Message)}");
            try { await route.AbortAsync().ConfigureAwait(false); } catch (PlaywrightException) { }
        }
    }

    private async Task<IBrowser> EnsureAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _lastUsed = Environment.TickCount64;
            if (_browser is { IsConnected: true }) return _browser;
            _playwright ??= await Playwright.CreateAsync().ConfigureAwait(false);
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Channel = Channel,
                Headless = true,
                Args = ["--disable-extensions", "--no-first-run", "--no-default-browser-check", "--mute-audio", "--disable-sync"],
            }).ConfigureAwait(false);
            _idle ??= new Timer(_ => _ = CloseIfIdleAsync(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
            return _browser;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task CloseIfIdleAsync()
    {
        if (Volatile.Read(ref _sessions) > 0 || Environment.TickCount64 - _lastUsed < IdleClose.TotalMilliseconds) return;
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_browser is null || Volatile.Read(ref _sessions) > 0) return;
            await _browser.CloseAsync().ConfigureAwait(false);
            _browser = null;
        }
        catch (PlaywrightException) { _browser = null; }
        finally { _lock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _idle?.Dispose();
        try { if (_browser is not null) await _browser.CloseAsync().ConfigureAwait(false); }
        catch (PlaywrightException) { }
        _playwright?.Dispose();
    }

    private static string FirstLine(string message)
    {
        var line = message.Split('\n')[0].Trim();
        return line.Length > 160 ? line[..160] + "…" : line;
    }

    /// <summary>One answer's private context.</summary>
    private sealed class Session(PlaywrightPageBrowser owner, IBrowserContext context) : IBrowseSession
    {
        public async Task<PageRead> ReadAsync(Uri url, PageReadOptions options, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (await owner._guard.CheckAsync(url, ct).ConfigureAwait(false) is { } refused) return PageRead.Failed(url, refused);
            var page = await context.NewPageAsync().ConfigureAwait(false);
            page.Dialog += (_, d) => _ = d.DismissAsync();
            page.Popup += (_, p) => _ = p.CloseAsync();
            await using var onCancel = ct.Register(() => page.CloseAsync()).ConfigureAwait(false);
            // Live pictures for the web view, when asked for; null when not asked or when CDP is not available.
            var screencast = options.OnFrame is { } onFrame ? await Screencast.StartAsync(context, page, url, onFrame).ConfigureAwait(false) : null;
            try
            {
                var response = await page.GotoAsync(url.ToString(), new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = (float)options.Timeout.TotalMilliseconds,
                }).ConfigureAwait(false);
                if (response is { Status: >= 400 }) return PageRead.Failed(url, $"HTTP {response.Status}");
                try
                {
                    await page.WaitForLoadStateAsync(LoadState.NetworkIdle,
                        new PageWaitForLoadStateOptions { Timeout = (float)SettleTime.TotalMilliseconds }).ConfigureAwait(false);
                }
                catch (TimeoutException) { } // busy pages: read what is there
                var final = Uri.TryCreate(page.Url, UriKind.Absolute, out var f) ? f : url;
                var title = (await page.TitleAsync().ConfigureAwait(false)).Trim();
                var text = Clean(await page.EvaluateAsync<string>(TextScript).ConfigureAwait(false) ?? "", options.MaxChars);
                var links = ParseLinks(await page.EvaluateAsync<System.Text.Json.JsonElement>(LinksScript, options.MaxLinks).ConfigureAwait(false));
                if (screencast is not null) await screencast.StopAsync().ConfigureAwait(false);
                // The settled page: for the model, and as the last picture of the view (the only one without CDP).
                byte[]? shot = options.Screenshot || options.OnFrame is not null
                    ? await page.ScreenshotAsync(new PageScreenshotOptions { Type = ScreenshotType.Jpeg, Quality = 60 }).ConfigureAwait(false)
                    : null;
                if (shot is not null) options.OnFrame?.Invoke(new PageFrame(url, shot));
                return new PageRead(url, final, title, text, links, options.Screenshot ? shot : null);
            }
            catch (TimeoutException)
            {
                ct.ThrowIfCancellationRequested();
                return PageRead.Failed(url, "délai dépassé");
            }
            catch (PlaywrightException e)
            {
                ct.ThrowIfCancellationRequested();
                var m = e.Message;
                var reason = m.Contains("Download is starting", StringComparison.OrdinalIgnoreCase) ? "téléchargement refusé"
                    : m.Contains("ERR_BLOCKED_BY_CLIENT", StringComparison.OrdinalIgnoreCase) ? "adresse locale refusée"
                    : FirstLine(m);
                return PageRead.Failed(url, reason);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                Trace.WriteLine($"[browse] {url}: {e}");
                return PageRead.Failed(url, FirstLine(e.Message));
            }
            finally
            {
                if (screencast is not null) await screencast.StopAsync().ConfigureAwait(false);
                try { await page.CloseAsync().ConfigureAwait(false); } catch (PlaywrightException) { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            try { await context.CloseAsync().ConfigureAwait(false); } catch (PlaywrightException) { }
            Interlocked.Decrement(ref owner._sessions);
            owner._lastUsed = Environment.TickCount64;
        }
    }

    /// <summary>Chromium's screencast of one page: JPEG frames at the page's full size (sharp when the view fills the
    /// window), as the page paints, at most one every
    /// <see cref="MinFrameGap"/>, each acknowledged so the browser keeps sending.</summary>
    private sealed class Screencast
    {
        private static readonly TimeSpan MinFrameGap = TimeSpan.FromMilliseconds(200);
        private readonly ICDPSession _cdp;
        private readonly Uri _url;
        private readonly Action<PageFrame> _onFrame;
        private long _last = Environment.TickCount64 - 1000;
        private volatile bool _stopped;

        private Screencast(ICDPSession cdp, Uri url, Action<PageFrame> onFrame) => (_cdp, _url, _onFrame) = (cdp, url, onFrame);

        public static async Task<Screencast?> StartAsync(IBrowserContext context, IPage page, Uri url, Action<PageFrame> onFrame)
        {
            try
            {
                var cdp = await context.NewCDPSessionAsync(page).ConfigureAwait(false);
                var cast = new Screencast(cdp, url, onFrame);
                cdp.Event("Page.screencastFrame").OnEvent += (_, e) => cast.OnFrame(e);
                await cdp.SendAsync("Page.startScreencast", new Dictionary<string, object>
                {
                    ["format"] = "jpeg", ["quality"] = 60, ["maxWidth"] = ViewportWidth, ["maxHeight"] = ViewportHeight, ["everyNthFrame"] = 1,
                }).ConfigureAwait(false);
                return cast;
            }
            catch (PlaywrightException e)
            {
                Trace.WriteLine($"[browse] screencast unavailable: {e.Message}");
                return null; // the settled page is still sent at the end
            }
        }

        private void OnFrame(System.Text.Json.JsonElement? e)
        {
            if (_stopped || e is not { ValueKind: System.Text.Json.JsonValueKind.Object } frame) return;
            try
            {
                if (frame.TryGetProperty("sessionId", out var id) && id.TryGetInt32(out var session))
                    _ = _cdp.SendAsync("Page.screencastFrameAck", new Dictionary<string, object> { ["sessionId"] = session })
                        .ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                var now = Environment.TickCount64;
                if (now - Interlocked.Read(ref _last) < MinFrameGap.TotalMilliseconds) return;
                if (!frame.TryGetProperty("data", out var data) || data.GetString() is not { Length: > 0 } b64) return;
                Interlocked.Exchange(ref _last, now);
                _onFrame(new PageFrame(_url, Convert.FromBase64String(b64)));
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or PlaywrightException)
            {
                Trace.WriteLine($"[browse] screencast frame: {ex.Message}");
            }
        }

        public async Task StopAsync()
        {
            if (_stopped) return;
            _stopped = true;
            try
            {
                await _cdp.SendAsync("Page.stopScreencast").ConfigureAwait(false);
                await _cdp.DetachAsync().ConfigureAwait(false);
            }
            catch (PlaywrightException) { } // the page is already closed
        }
    }

    /// <summary>The links the script returned ([{text, url}]), keeping absolute http(s) ones.</summary>
    private static List<PageLink> ParseLinks(System.Text.Json.JsonElement json)
    {
        var list = new List<PageLink>();
        if (json.ValueKind != System.Text.Json.JsonValueKind.Array) return list;
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
            var text = item.TryGetProperty("text", out var t) ? t.GetString() : null;
            var href = item.TryGetProperty("url", out var h) ? h.GetString() : null;
            if (!string.IsNullOrWhiteSpace(text) && Uri.TryCreate(href, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                list.Add(new PageLink(text.Trim(), u));
        }
        return list;
    }

    /// <summary>Visible text of the main content (the body when main/article is small).</summary>
    private const string TextScript = """
        () => {
          const body = document.body ? document.body.innerText : '';
          const main = document.querySelector('main, article, [role=main]');
          const t = main ? main.innerText : '';
          return t && t.length >= 400 ? t : body;
        }
        """;

    /// <summary>Visible links with text, absolute http(s), deduplicated, at most n.</summary>
    private const string LinksScript = """
        (max) => {
          const out = []; const seen = new Set(); const here = location.href.split('#')[0];
          for (const a of document.querySelectorAll('a[href]')) {
            const href = a.href; if (!/^https?:/i.test(href)) continue;
            const clean = href.split('#')[0]; if (clean === here || seen.has(clean)) continue;
            const s = getComputedStyle(a); if (s.display === 'none' || s.visibility === 'hidden') continue;
            const t = (a.innerText || a.getAttribute('aria-label') || a.title || '').trim().replace(/\s+/g, ' ');
            if (!t) continue;
            seen.add(clean); out.push({ text: t.slice(0, 80), url: clean });
            if (out.length >= max) break;
          }
          return out;
        }
        """;

    [GeneratedRegex(@"[ \t ]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex BlankLines();

    /// <summary>Whitespace collapsed (one blank line at most), capped.</summary>
    internal static string Clean(string text, int maxChars)
    {
        var lines = Spaces().Replace(text.Replace("\r", ""), " ").Split('\n').Select(l => l.Trim());
        var t = BlankLines().Replace(string.Join('\n', lines), "\n\n").Trim();
        return t.Length <= maxChars ? t : t[..maxChars] + "…";
    }
}
