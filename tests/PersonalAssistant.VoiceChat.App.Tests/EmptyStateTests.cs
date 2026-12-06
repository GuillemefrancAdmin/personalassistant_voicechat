using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The empty conversation of the history pane: the greeting, the sample questions and what a click does.</summary>
public sealed class EmptyStateTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }

    [Fact]
    public Task A_new_conversation_greets_and_a_sample_is_asked_like_a_typed_question() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1400, Height = 900 };
        try
        {
            main.Show();
            t.View.Mode = PipelineMode.Answer;
            t.View.HistoryOpen = true;
            await Settle();
            var empty = (FrameworkElement)main.FindName("EmptyState");
            Assert.True(empty.IsVisible);
            var buttons = FindAll<Button>((DependencyObject)main.FindName("SuggestionList")).ToList();
            Assert.Equal(4, buttons.Count);
            Assert.Equal(t.View.VisibleSuggestions, buttons.Select(AutomationProperties.GetName));
            Assert.Contains(t.View.AssistantName, t.View.CurrentSuggestions.Greeting);

            var asked = new TaskCompletionSource<string>();
            var shownWhileAsking = true;
            t.View.Activity += (type, data) =>
            {
                if (type != "question") return;
                shownWhileAsking = t.View.ShowEmptyState;
                asked.TrySetResult(JsonSerializer.SerializeToElement(data).GetProperty("text").GetString()!);
            };
            var story = buttons.First(b => AutomationProperties.GetName(b) == Suggestions.Story);
            ((IInvokeProvider)new ButtonAutomationPeer(story).GetPattern(PatternInterface.Invoke)).Invoke();
            Assert.Equal(Suggestions.Story, await asked.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.False(shownWhileAsking); // the question being answered replaces the samples
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task Transcrire_shows_how_to_dictate_without_samples() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        t.View.Mode = PipelineMode.Transcribe;
        Assert.True(t.View.ShowEmptyState);
        Assert.Empty(t.View.CurrentSuggestions.Questions);
        Assert.Empty(t.View.VisibleSuggestions);
        Assert.Contains("écrira ici", t.View.CurrentSuggestions.Hint);
        await Settle();
    });
}
