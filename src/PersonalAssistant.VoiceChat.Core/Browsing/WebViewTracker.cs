namespace PersonalAssistant.VoiceChat.Core.Browsing;

/// <summary>What the web view panel shows now. <see cref="Message"/> says why when no page could be read;
/// <see cref="Jpeg"/> is the page's last picture (null until the first one arrives).</summary>
public sealed record WebViewSnapshot(bool Visible, string Title, string Site, string Url, string? Message, byte[]? Jpeg)
{
    public static readonly WebViewSnapshot Hidden = new(false, "", "", "", null, null);
}

/// <summary>What changed in the panel: it appeared or moved to another page (<see cref="Shown"/>), its picture or title
/// was updated (<see cref="Updated"/>), or it went away (<see cref="Hidden"/>).</summary>
public enum WebViewChange { Shown, Updated, Hidden }

/// <summary>Decides what the web view panel shows while pages are read: the page that started loading most
/// recently, falling back to an earlier one when it fails; kept after browsing until the next question or the ×.
/// Pictures stay in memory and are dropped when the panel hides. Thread-safe; <see cref="Changed"/> is raised on
/// the caller's thread, outside the lock.</summary>
public sealed class WebViewTracker
{
    private sealed class Entry(Uri requested)
    {
        public Uri Requested { get; } = requested;
        public Uri Url { get; set; } = requested;
        public string Title { get; set; } = "";
        public byte[]? Jpeg { get; set; }
        public string? Failure { get; set; }
    }

    private readonly object _lock = new();
    private readonly List<Entry> _entries = [];
    private bool _enabled = true;
    private bool _closed; // the × was clicked for this answer
    private WebViewSnapshot _snapshot = WebViewSnapshot.Hidden;
    private Entry? _shown;

    /// <summary>Raised after every change, with the new state.</summary>
    public event Action<WebViewSnapshot, WebViewChange>? Changed;

    public WebViewSnapshot Snapshot
    {
        get { lock (_lock) return _snapshot; }
    }

    /// <summary>« Afficher la page web »: off, the panel is never shown (and goes away if it is).</summary>
    public bool Enabled
    {
        get { lock (_lock) return _enabled; }
        set => Apply(() => _enabled = value);
    }

    /// <summary>A page starts loading: it becomes the page shown.</summary>
    public void Started(Uri url) => Apply(() => _entries.Add(new Entry(url)));

    /// <summary>A picture of a page. Kept for that page; drawn only when it is the page shown.</summary>
    public void Frame(Uri url, byte[] jpeg) => Apply(() =>
    {
        if (Find(url) is { } e) e.Jpeg = jpeg;
    });

    /// <summary>A page was read: its title and the address it ended on (after redirects).</summary>
    public void Opened(string title, Uri finalUrl, Uri? requested) => Apply(() =>
    {
        var e = Find(requested ?? finalUrl) ?? _entries.LastOrDefault(x => x.Url == finalUrl);
        if (e is null) return;
        e.Title = title.Trim();
        e.Url = finalUrl;
    });

    /// <summary>A page could not be read. It stops being the page shown, unless no other page loads.</summary>
    public void Failed(Uri url, string reason) => Apply(() =>
    {
        if (Find(url) is { } e) e.Failure = reason;
    });

    /// <summary>The × button: hides the panel until the next question.</summary>
    public void Hide() => Apply(() => _closed = true);

    /// <summary>A new question: forgets the pages and the ×, and hides the panel.</summary>
    public void Reset() => Apply(() =>
    {
        _entries.Clear();
        _closed = false;
    });

    private Entry? Find(Uri url) => _entries.LastOrDefault(e => e.Requested == url);

    private void Apply(Action change)
    {
        WebViewSnapshot snapshot;
        WebViewChange kind;
        lock (_lock)
        {
            var before = _snapshot;
            var beforeShown = _shown;
            change();
            // The page shown: the latest started that did not fail; else (all failed) the latest, with its reason.
            var current = _entries.LastOrDefault(e => e.Failure is null) ?? _entries.LastOrDefault();
            if (!_enabled || _closed || current is null)
            {
                _shown = null;
                if (_closed || !_enabled || _entries.Count == 0) _snapshot = WebViewSnapshot.Hidden;
            }
            else
            {
                _shown = current;
                _snapshot = new WebViewSnapshot(true, current.Title.Length > 0 ? current.Title : current.Url.Host,
                    Site(current.Url), current.Url.ToString(), current.Failure is { } f ? $"Page refusée ({f})" : null,
                    current.Failure is null ? current.Jpeg : null);
            }
            if (_snapshot == before && ReferenceEquals(_shown, beforeShown) && BytesSame(before.Jpeg, _snapshot.Jpeg)) return;
            snapshot = _snapshot;
            kind = !snapshot.Visible ? WebViewChange.Hidden
                : !before.Visible || !ReferenceEquals(_shown, beforeShown) ? WebViewChange.Shown
                : WebViewChange.Updated;
            if (!snapshot.Visible && !before.Visible) return;
        }
        Changed?.Invoke(snapshot, kind);
    }

    private static bool BytesSame(byte[]? a, byte[]? b) => ReferenceEquals(a, b);

    private static string Site(Uri u) =>
        u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
}
