using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.Controls;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Motion: banners fade and slide in, pulses breathe, and nothing moves when Windows animations are off.</summary>
public sealed class MotionTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static async Task<T> WithAnimations<T>(bool on, Func<Task<T>> run)
    {
        var before = Motion.AnimationsOn;
        Motion.AnimationsOn = () => on;
        try { return await run(); }
        finally { Motion.AnimationsOn = before; }
    }

    private static (Window Window, Border Banner, System.Windows.Shapes.Ellipse Dot) Host()
    {
        var banner = new Border { Width = 100, Height = 20, Visibility = Visibility.Collapsed };
        Motion.SetAppear(banner, true);
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Opacity = 0.85 };
        var panel = new StackPanel();
        panel.Children.Add(banner);
        panel.Children.Add(dot);
        var window = new Window { Content = panel, Width = 300, Height = 200, ShowActivated = false };
        return (window, banner, dot);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_banner_slides_in_and_a_pulse_breathes_only_when_animations_are_on(bool on) => WpfHost.RunAsync(() => WithAnimations(on, async () =>
    {
        var (window, banner, dot) = Host();
        try
        {
            window.Show();
            Motion.SetPulse(dot, true);
            banner.Visibility = Visibility.Visible;
            await Settle();
            Assert.Equal(on, banner.HasAnimatedProperties);
            Assert.Equal(on, banner.RenderTransform is TranslateTransform { HasAnimatedProperties: true });
            Assert.Equal(on, dot.HasAnimatedProperties);
            if (!on)
            {
                Assert.Equal(1.0, banner.Opacity); // shown at once
                Assert.Equal(0.85, dot.Opacity); // the state still shows, still
            }

            Motion.SetPulse(dot, false);
            Assert.False(dot.HasAnimatedProperties);
            Assert.Equal(0.85, dot.Opacity);
        }
        finally { window.Close(); }
        return 0;
    }));

    [Fact]
    public Task Switching_Windows_animations_off_stops_a_running_pulse_and_on_starts_it_again() => WpfHost.RunAsync(async () =>
    {
        var before = Motion.AnimationsOn;
        var on = true;
        Motion.AnimationsOn = () => on;
        var (window, _, dot) = Host();
        try
        {
            window.Show();
            Motion.SetPulse(dot, true);
            await Settle();
            Assert.True(dot.HasAnimatedProperties);
            on = false;
            Motion.RefreshPulses(); // what the Windows setting change does
            Assert.False(dot.HasAnimatedProperties);
            on = true;
            Motion.RefreshPulses();
            Assert.True(dot.HasAnimatedProperties);
        }
        finally
        {
            window.Close();
            Motion.AnimationsOn = before;
        }
    });

    [Fact]
    public Task The_typing_dots_show_between_the_question_and_the_first_words() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        Assert.False(t.View.ShowTypingDots);
        t.View.IsProcessing = true;
        Assert.True(t.View.ShowTypingDots);
        t.View.StreamingText = "Bonjour";
        Assert.False(t.View.ShowTypingDots);
        t.View.IsProcessing = false;
        t.View.StreamingText = "";
        Assert.False(t.View.ShowTypingDots);
        await Task.CompletedTask;
    });
}
