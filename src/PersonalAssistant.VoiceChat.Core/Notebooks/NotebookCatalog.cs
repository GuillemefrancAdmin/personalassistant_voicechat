using System.Diagnostics;

namespace PersonalAssistant.VoiceChat.Core.Notebooks;

/// <summary>The user's notebook titles, from <c>notebook_list</c>, kept for <paramref name="maxAge"/>. Past that age,
/// reading returns the old list and starts one background refresh; a failed refresh keeps the old list. Titles are
/// never hard-coded: a renamed notebook shows under its new title after the next refresh.</summary>
public sealed class NotebookCatalog(Func<CancellationToken, Task<NotebookListResult>> fetch, TimeSpan maxAge, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private IReadOnlyList<NotebookInfo> _notebooks = [];
    private DateTimeOffset? _fetchedAt;
    private Task? _refresh;
    private string? _reason = "liste des carnets pas encore lue";
    private bool _authExpired;

    /// <summary>The last refresh failed because the proxy's NotebookLM login expired (cleared by a successful one).</summary>
    public bool AuthExpired { get { lock (_lock) return _authExpired; } }

    /// <summary>Raised after each refresh (success or failure).</summary>
    public event Action? Changed;

    /// <summary>Why notebook answers are unavailable (null when the list holds notebooks).</summary>
    public string? UnavailableReason { get { lock (_lock) return _notebooks.Count > 0 ? null : _reason; } }

    public bool Available { get { lock (_lock) return _notebooks.Count > 0; } }

    /// <summary>The list as known now, without waiting; starts a background refresh when it is stale.</summary>
    public IReadOnlyList<NotebookInfo> Current
    {
        get
        {
            lock (_lock)
            {
                if (IsStale()) StartRefresh();
                return _notebooks;
            }
        }
    }

    /// <summary>Refreshes now (warm-up), or joins the refresh already running.</summary>
    public Task RefreshAsync()
    {
        lock (_lock) return StartRefresh();
    }

    /// <summary>Marks the list stale (a notebook was created): the next read refreshes it.</summary>
    public void Invalidate()
    {
        lock (_lock) _fetchedAt = null;
    }

    /// <summary>The notebook with this id, else this exact title, else this title ignoring case and accents.</summary>
    public NotebookInfo? Find(string idOrTitle)
    {
        var key = idOrTitle.Trim();
        if (key.Length == 0) return null;
        var list = Current;
        return list.FirstOrDefault(n => n.Id == key)
            ?? list.FirstOrDefault(n => n.Title == key)
            ?? list.FirstOrDefault(n => string.Compare(n.Title, key, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) == 0);
    }

    private bool IsStale() => _fetchedAt is not { } at || _time.GetUtcNow() - at >= maxAge;

    private Task StartRefresh()
    {
        if (_refresh is { IsCompleted: false } running) return running;
        return _refresh = Task.Run(RefreshCoreAsync);
    }

    private async Task RefreshCoreAsync()
    {
        NotebookListResult result;
        try
        {
            result = await fetch(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            result = new NotebookListResult(null, e.Message);
        }
        lock (_lock)
        {
            if (result.Notebooks is { } list)
            {
                _notebooks = list;
                _fetchedAt = _time.GetUtcNow();
                _reason = list.Count > 0 ? null : "aucun carnet NotebookLM";
                _authExpired = false;
            }
            else if (result.AuthExpired)
            {
                // The notebooks cannot be asked until the user signs in again: drop the list, retry at the next read after a minute.
                _notebooks = [];
                _authExpired = true;
                _fetchedAt = _time.GetUtcNow() - maxAge + TimeSpan.FromSeconds(60);
                _reason = NotebookAuth.ExpiredReason;
                Trace.WriteLine($"[Notebooks] list failed: {result.Error}");
            }
            else
            {
                // Keep the old list; try again at the next read after a short pause.
                _fetchedAt = _notebooks.Count > 0 ? _time.GetUtcNow() - maxAge + TimeSpan.FromSeconds(30) : _time.GetUtcNow() - maxAge + TimeSpan.FromSeconds(60);
                _reason = $"le proxy ne donne pas les carnets ({result.Error})";
                _authExpired = false; // another failure says nothing about the login
                Trace.WriteLine($"[Notebooks] list failed: {result.Error}");
            }
        }
        Changed?.Invoke();
    }
}
