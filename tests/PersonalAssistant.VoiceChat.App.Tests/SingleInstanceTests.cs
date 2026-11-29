namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The single running copy: the first launch owns the name, a second one only asks it to show its window.</summary>
public sealed class SingleInstanceTests
{
    // A name of its own, so a running app (or another test) never interferes.
    private static string NewName() => "PersonalAssistantVoiceChat.Tests." + Guid.NewGuid().ToString("N");

    [Fact]
    public void The_first_launch_owns_the_name_and_a_second_does_not()
    {
        var name = NewName();
        using var first = new SingleInstance(name);
        using var second = new SingleInstance(name);

        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
    }

    [Fact]
    public void A_second_launch_asks_the_first_to_show_its_window_each_time()
    {
        var name = NewName();
        using var first = new SingleInstance(name);
        var shown = 0;
        using var asked = new SemaphoreSlim(0);
        first.Listen(() => { Interlocked.Increment(ref shown); asked.Release(); });

        using (var second = new SingleInstance(name)) second.SignalFirst();
        Assert.True(asked.Wait(TimeSpan.FromSeconds(3)), "the first copy was not asked to show its window");
        using (var third = new SingleInstance(name)) third.SignalFirst();
        Assert.True(asked.Wait(TimeSpan.FromSeconds(3)));

        Assert.Equal(2, Volatile.Read(ref shown));
    }

    [Fact]
    public void Only_the_first_copy_listens()
    {
        var name = NewName();
        using var first = new SingleInstance(name);
        using var second = new SingleInstance(name);
        var secondCalled = false;
        second.Listen(() => secondCalled = true); // not the owner: no listener starts
        first.SignalFirst();
        Thread.Sleep(300);
        Assert.False(secondCalled);
    }

    [Fact]
    public void The_name_is_free_again_once_the_first_copy_ended()
    {
        var name = NewName();
        new SingleInstance(name).Dispose();

        using var next = new SingleInstance(name);
        Assert.True(next.IsFirst);
    }

    [Fact]
    public async Task Disposing_stops_the_listener_without_hanging()
    {
        var name = NewName();
        var first = new SingleInstance(name);
        first.Listen(() => { });
        // From another thread than the one that took the mutex: it must still finish (the OS frees the mutex at exit).
        await Task.Run(first.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
    }
}
