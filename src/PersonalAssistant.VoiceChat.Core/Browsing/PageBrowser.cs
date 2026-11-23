using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.Core.Browsing;

/// <summary>A page read for an answer, as shown, saved and reported: its title and address.</summary>
public sealed record PageVisit(string Title, string Url)
{
    /// <summary>The site, without "www.".</summary>
    public string Site => Uri.TryCreate(Url, UriKind.Absolute, out var u)
        ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host) : Url;
}

/// <summary>A link on a page: its visible text and absolute http(s) address.</summary>
public sealed record PageLink(string Text, Uri Url);

/// <summary>What reading a page gave: the address asked for and the one reached, the title, the readable text
/// (capped), the page's links, an optional screenshot (JPEG) and, when it failed, why.</summary>
public sealed record PageRead(
    Uri RequestedUrl, Uri? FinalUrl, string Title, string Text, IReadOnlyList<PageLink> Links, byte[]? Screenshot,
    string? Error = null)
{
    public bool Ok => Error is null;
    public Uri Url => FinalUrl ?? RequestedUrl;

    public static PageRead Failed(Uri url, string error) => new(url, null, "", "", [], null, error);
}

/// <summary>A picture (JPEG) of a page being read, as the browser paints it. <see cref="Url"/> is the address asked
/// for, so frames can be told apart when several pages load at once.</summary>
public sealed record PageFrame(Uri Url, byte[] Jpeg);

/// <summary>How one page is read. <see cref="OnFrame"/>, when set, receives live pictures of the page while it
/// loads (called from the browser's threads, at most a few times a second).</summary>
public sealed record PageReadOptions(int MaxChars, int MaxLinks, bool Screenshot, TimeSpan Timeout, Action<PageFrame>? OnFrame = null);

/// <summary>One answer's private browsing session (no cookies or storage kept); disposing it closes it.</summary>
public interface IBrowseSession : IAsyncDisposable
{
    /// <summary>Opens <paramref name="url"/> and reads it. Never throws except on cancellation by
    /// <paramref name="ct"/>: a failure (timeout, blocked address, download, error page) comes back as
    /// <see cref="PageRead.Error"/>.</summary>
    Task<PageRead> ReadAsync(Uri url, PageReadOptions options, CancellationToken ct);
}

/// <summary>The headless browser the assistant reads pages with.</summary>
public interface IPageBrowser
{
    /// <summary>Null when the browser can be started, otherwise why not (shown in the option's tooltip).</summary>
    Task<string?> CheckAsync(CancellationToken ct);

    /// <summary>A new private session for one answer.</summary>
    Task<IBrowseSession> BeginSessionAsync(CancellationToken ct);
}

/// <summary>Browsing limits for one answer, from the settings.</summary>
public sealed record BrowseLimits(
    int InitialPages, int MaxPages, TimeSpan PageTimeout, TimeSpan TotalTimeout, int MaxChars, bool Screenshots)
{
    public const int MaxLinks = 40;
    public const int MaxScreenshots = 2;

    public static BrowseLimits From(AppSettings s) => new(
        s.BrowseInitialPages, s.BrowseMaxPages, TimeSpan.FromMilliseconds(s.BrowsePageTimeoutMs),
        TimeSpan.FromMilliseconds(s.BrowseTotalTimeoutMs), s.BrowseMaxChars, s.BrowseScreenshots);

    public PageReadOptions PageOptions => new(MaxChars, MaxLinks, Screenshots, PageTimeout);
}
