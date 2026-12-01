using Microsoft.Extensions.Time.Testing;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class NotebookCatalogTests
{
    private sealed class Proxy
    {
        public int Calls;
        public NotebookListResult Next = new([new NotebookInfo("a", "Gestion et gouvernance de projet selon les normes ISO")], null);
        public TaskCompletionSource? Gate;

        public async Task<NotebookListResult> Fetch(CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (Gate is { } g) await g.Task;
            return Next;
        }
    }

    [Fact]
    public async Task Renamed_notebook_offered_after_the_cache_period()
    {
        var time = new FakeTimeProvider();
        var proxy = new Proxy();
        var catalog = new NotebookCatalog(proxy.Fetch, TimeSpan.FromMinutes(5), time);
        await catalog.RefreshAsync();
        Assert.Equal("Gestion et gouvernance de projet selon les normes ISO", catalog.Current.Single().Title);

        proxy.Next = new([new NotebookInfo("a", "etape de gestion de projet")], null);
        time.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal("Gestion et gouvernance de projet selon les normes ISO", catalog.Current.Single().Title);
        Assert.Equal(1, proxy.Calls);

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("Gestion et gouvernance de projet selon les normes ISO", catalog.Current.Single().Title); // stale served, refresh started
        await catalog.RefreshAsync();
        Assert.Equal("etape de gestion de projet", catalog.Current.Single().Title);
    }

    [Fact]
    public async Task One_refresh_at_a_time()
    {
        var proxy = new Proxy { Gate = new() };
        var catalog = new NotebookCatalog(proxy.Fetch, TimeSpan.FromMinutes(5), new FakeTimeProvider());
        _ = catalog.Current;
        _ = catalog.Current;
        var refresh = catalog.RefreshAsync();
        proxy.Gate.SetResult();
        await refresh;
        Assert.Equal(1, proxy.Calls);
        Assert.True(catalog.Available);
    }

    [Fact]
    public async Task Failed_refresh_keeps_the_old_list()
    {
        var time = new FakeTimeProvider();
        var proxy = new Proxy();
        var catalog = new NotebookCatalog(proxy.Fetch, TimeSpan.FromMinutes(5), time);
        await catalog.RefreshAsync();
        proxy.Next = new(null, "HTTP 500");
        time.Advance(TimeSpan.FromMinutes(6));
        _ = catalog.Current;
        await catalog.RefreshAsync();
        Assert.Single(catalog.Current);
        Assert.True(catalog.Available);
    }

    [Fact]
    public async Task Never_loaded_is_unavailable_with_the_reason()
    {
        var proxy = new Proxy { Next = new(null, "HTTP 403") };
        var catalog = new NotebookCatalog(proxy.Fetch, TimeSpan.FromMinutes(5), new FakeTimeProvider());
        await catalog.RefreshAsync();
        Assert.False(catalog.Available);
        Assert.Contains("HTTP 403", catalog.UnavailableReason);
    }

    [Fact]
    public async Task Invalidate_refreshes_on_next_read_and_find_ignores_case_and_accents()
    {
        var time = new FakeTimeProvider();
        var proxy = new Proxy { Next = new([new NotebookInfo("id1", "Plan de rénovation")], null) };
        var catalog = new NotebookCatalog(proxy.Fetch, TimeSpan.FromMinutes(5), time);
        await catalog.RefreshAsync();
        catalog.Invalidate();
        _ = catalog.Current;
        await catalog.RefreshAsync();
        Assert.Equal(2, proxy.Calls);
        Assert.Equal("id1", catalog.Find("plan de renovation")!.Id);
        Assert.Equal("Plan de rénovation", catalog.Find("id1")!.Title);
        Assert.Null(catalog.Find("Cuisine"));
    }
}
