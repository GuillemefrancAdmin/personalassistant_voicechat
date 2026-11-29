namespace PersonalAssistant.VoiceChat.App;

/// <summary>Lets only one copy of the app run per Windows session: a named mutex says who is first, and a named event lets a
/// second launch ask the first to show its window (it may be hidden in the notification area) before it ends. Two copies would
/// fight over the microphone and the control point's port.
/// Create it, and dispose it, on the same thread (a mutex is released by the thread that took it): the UI thread.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private readonly CancellationTokenSource _stop = new();
    private Thread? _listener;

    /// <summary>True when no other copy was running: this one owns the name.</summary>
    public bool IsFirst { get; private set; }

    /// <param name="name">Identifies the app; without a prefix it is local to the user's session, which is what Inno Setup's
    /// <c>AppMutex</c> checks too.</param>
    public SingleInstance(string name)
    {
        _mutex = new Mutex(initiallyOwned: true, name, out var first);
        IsFirst = first;
        // Created by whoever comes first, opened by the others: no gap between the mutex and the event.
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
    }

    /// <summary>« Redémarrer »: the copy being replaced is quitting. Waits up to <paramref name="timeout"/> for it to
    /// release the name, then owns it as the first copy. False when it is still running after that.</summary>
    public bool WaitForFirst(TimeSpan timeout)
    {
        if (IsFirst) return true;
        try { IsFirst = _mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { IsFirst = true; } // the old copy ended without releasing it: ours now
        return IsFirst;
    }

    /// <summary>Asks the running copy to show its window (what a second launch does before it ends).</summary>
    public void SignalFirst() => _show.Set();

    /// <summary>Calls <paramref name="onShowRequested"/>, on a background thread, each time another launch asks for the window.
    /// Only the first copy listens.</summary>
    public void Listen(Action onShowRequested)
    {
        if (!IsFirst || _listener is not null) return;
        _listener = new Thread(() =>
        {
            WaitHandle[] handles = [_show, _stop.Token.WaitHandle];
            while (WaitHandle.WaitAny(handles) == 0) onShowRequested();
        })
        { IsBackground = true, Name = "single-instance" };
        _listener.Start();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Join(TimeSpan.FromSeconds(1));
        if (IsFirst)
        {
            try { _mutex.ReleaseMutex(); }
            catch (ApplicationException) { /* disposed from another thread than the one that took it: the OS frees it at exit */ }
        }
        _mutex.Dispose();
        _show.Dispose();
        _stop.Dispose();
    }
}
