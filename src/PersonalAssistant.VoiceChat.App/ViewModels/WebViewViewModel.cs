using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PersonalAssistant.VoiceChat.Core.Browsing;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The web view panel (under the chat messages, right pane): the page the headless browser is reading, live. The decisions (which page is
/// shown, hide, reset) are the <see cref="WebViewTracker"/>'s; this draws its state. Drawing is coalesced, so a burst of
/// frames costs one decode of the latest picture.</summary>
public sealed partial class WebViewViewModel : ObservableObject
{
    private readonly WebViewTracker _tracker = new();
    private readonly Action<Action> _post;
    private readonly Action<string, object?> _report;
    private int _drawQueued;
    private byte[]? _drawn;

    public WebViewViewModel(Action<Action> post, Action<string, object?> report)
    {
        _post = post;
        _report = report;
        _tracker.Changed += OnChanged;
    }

    [ObservableProperty]
    public partial bool Visible { get; set; }

    /// <summary>Enlarged to fill the window (the ⛶ button); back to its corner when the panel hides.</summary>
    [ObservableProperty]
    public partial bool Expanded { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Caption))]
    public partial string Title { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Caption))]
    public partial string Site { get; set; } = "";

    [ObservableProperty]
    public partial string Url { get; set; } = "";

    /// <summary>Why no page could be read, or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMessage), nameof(HasImage))]
    public partial string? Message { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImage))]
    public partial ImageSource? Image { get; set; }

    public bool HasMessage => Message is not null;
    public bool HasImage => Image is not null && Message is null;
    public string Caption => Site.Length > 0 && !Title.Equals(Site, StringComparison.OrdinalIgnoreCase) ? $"{Title} — {Site}" : Title;

    /// <summary>The picture now shown (JPEG), for the control point; null when nothing is.</summary>
    public byte[]? CurrentJpeg => _tracker.Snapshot.Jpeg;

    public bool Enabled
    {
        get => _tracker.Enabled;
        set => _tracker.Enabled = value;
    }

    public void Started(Uri url) => _tracker.Started(url);
    public void Frame(Uri url, byte[] jpeg) => _tracker.Frame(url, jpeg);
    public void Opened(string title, Uri url, Uri? requested) => _tracker.Opened(title, url, requested);
    public void Failed(Uri url, string reason) => _tracker.Failed(url, reason);

    /// <summary>The × button: hidden for this answer.</summary>
    public void Hide() => _tracker.Hide();

    /// <summary>A new question starts: the panel goes away.</summary>
    public void Reset() => _tracker.Reset();

    private void OnChanged(WebViewSnapshot snapshot, WebViewChange kind)
    {
        if (kind == WebViewChange.Shown) _report("web_view_shown", new { title = snapshot.Title, url = snapshot.Url });
        else if (kind == WebViewChange.Hidden) _report("web_view_hidden", null);
        if (Interlocked.Exchange(ref _drawQueued, 1) == 0) _post(Draw);
    }

    /// <summary>On the UI thread: draws the latest state.</summary>
    private void Draw()
    {
        Interlocked.Exchange(ref _drawQueued, 0);
        var s = _tracker.Snapshot;
        if (!ReferenceEquals(s.Jpeg, _drawn))
        {
            _drawn = s.Jpeg;
            Image = Decode(s.Jpeg);
        }
        Title = s.Title;
        Site = s.Site;
        Url = s.Url;
        Message = s.Message;
        Visible = s.Visible;
        if (!s.Visible) Expanded = false;
    }

    private static ImageSource? Decode(byte[]? jpeg)
    {
        if (jpeg is not { Length: > 0 }) return null;
        try
        {
            using var stream = new MemoryStream(jpeg);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or InvalidOperationException or FileFormatException)
        {
            return null; // a broken frame: the next one replaces it
        }
    }
}
