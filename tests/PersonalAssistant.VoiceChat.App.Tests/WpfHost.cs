using System.Windows;
using System.Windows.Threading;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>One WPF <see cref="Application"/> for every test of the process (WPF allows a single one per AppDomain), on its
/// own STA thread with its dispatcher running. A test hands its body to <see cref="RunAsync"/> and awaits it.</summary>
internal static class WpfHost
{
    private static readonly Lazy<Dispatcher> Host = new(Start);

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (var name in new[] { "Tokens.Dark.xaml", "Styles.xaml" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"/PersonalAssistant.VoiceChat.App;component/Themes/{name}", UriKind.Relative),
                });
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF test host" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    public static async Task RunAsync(Func<Task> body)
    {
        var task = await Host.Value.InvokeAsync(body); // the body runs on the WPF thread
        await task.WaitAsync(TimeSpan.FromSeconds(60));
    }
}
