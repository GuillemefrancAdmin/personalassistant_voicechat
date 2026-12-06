using System.Windows;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>One window of its own over the main one (Outils, Réglages): created the first time it is asked for and brought to
/// the front afterwards, closed on request, hidden with its owner when the owner goes to the notification area and shown
/// again with it, and closed when the owner closes. It reports each opening and closing once.</summary>
internal sealed class OwnedWindowHost<T> where T : Window
{
    private readonly Window _owner;
    private readonly Func<T> _create;
    private readonly Action<bool> _opened;
    private bool _hiddenWithOwner;

    /// <param name="create">Makes the window (its owner and data context are set here).</param>
    /// <param name="opened">Told true when the window opens and false when it closes.</param>
    public OwnedWindowHost(Window owner, Func<T> create, Action<bool> opened)
    {
        _owner = owner;
        _create = create;
        _opened = opened;
        owner.IsVisibleChanged += (_, _) =>
        {
            if (Current is not { } window) return;
            if (!owner.IsVisible && window.IsVisible)
            {
                _hiddenWithOwner = true;
                window.Hide();
            }
            else if (owner.IsVisible && _hiddenWithOwner)
            {
                _hiddenWithOwner = false;
                window.Show();
            }
        };
        owner.Closed += (_, _) => Current?.Close();
    }

    /// <summary>The window, while it is open.</summary>
    public T? Current { get; private set; }

    /// <summary>Opens or activates the window (true), or closes it (false). Nothing opens while the owner is hidden: there
    /// is nothing to put it over, and the owner shows it again with its own window.</summary>
    public void Show(bool open)
    {
        if (!open)
        {
            Current?.Close();
            return;
        }
        if (!_owner.IsVisible) return;
        if (Current is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = _create();
        window.Owner = _owner;
        window.DataContext ??= _owner.DataContext;
        Current = window;
        window.Closed += (_, _) =>
        {
            Current = null;
            _hiddenWithOwner = false;
            _opened(false);
        };
        window.Show();
        _opened(true);
        window.Activate();
    }
}
