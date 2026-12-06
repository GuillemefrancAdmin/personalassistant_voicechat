using System.Linq;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>What the window's notebook command (« 📓 Carnet ») and its listening toggle (« Mains libres ») do.
/// A real <see cref="MainViewModel"/> from <see cref="TestWindow"/>: the notebook opener records the process it was
/// asked to start instead of starting it, and the microphone's start is only counted, so no browser, no process, no
/// capture and no model ever loads.</summary>
public sealed class NotebookCommandTests
{
    // The page a notebook id gives, and the line the window shows for it.
    private const string Address = "https://notebooklm.google.com/notebook/chum";
    private static readonly NotebookLine Line = new(NotebookLine.Asked, "Chum", "chum");

    [Fact]
    public void The_notebook_command_opens_the_line_in_Chrome_when_Chrome_is_found()
    {
        using var window = new TestWindow(chromePath: @"C:\fake\chrome.exe");

        window.View.OpenNotebookCommand.Execute(Line);

        Assert.Single(window.NotebookStarts);
        var started = window.NotebookStarts[0];
        Assert.Equal(@"C:\fake\chrome.exe", started.FileName);
        Assert.Equal(Address, Assert.Single(started.ArgumentList)); // the address is the only argument
        Assert.False(started.UseShellExecute);
        Assert.Equal(0, window.MicrophoneStarts); // opening a notebook never opens the microphone
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public void The_notebook_command_falls_back_to_the_default_browser_without_Chrome()
    {
        using var window = new TestWindow(); // the fake finder finds no Chrome

        window.View.OpenNotebookCommand.Execute(Line);

        Assert.Single(window.NotebookStarts);
        Assert.Equal(Address, window.NotebookStarts[0].FileName); // the address itself is what gets opened
        Assert.True(window.NotebookStarts[0].UseShellExecute);
        Assert.Empty(window.NotebookStarts[0].ArgumentList);
    }

    [Fact]
    public void The_notebook_command_opens_nothing_for_a_line_with_no_address()
    {
        using var window = new TestWindow(chromePath: @"C:\fake\chrome.exe");

        window.View.OpenNotebookCommand.Execute(new NotebookLine(NotebookLine.Created, "Sans carnet"));

        Assert.Empty(window.NotebookStarts);
        Assert.False(window.View.IsListeningIdle);
    }

    [Fact]
    public void The_notebook_command_ignores_a_missing_line()
    {
        using var window = new TestWindow(chromePath: @"C:\fake\chrome.exe");

        window.View.OpenNotebookCommand.Execute(null);

        Assert.Empty(window.NotebookStarts);
    }

    [Fact]
    public void The_listening_command_turns_hands_free_listening_on_without_the_microphone()
    {
        using var window = new TestWindow();

        window.View.ToggleListeningCommand.Execute(null);

        Assert.True(window.View.Listening);
        Assert.True(window.View.HandsFree);
        Assert.True(window.View.IsListeningIdle); // the detector waits; nothing has been heard
        Assert.Equal(1, window.MicrophoneStarts); // the window asked once, and the harness answered
        Assert.Equal(48000, window.View.Microphone.SampleRate); // still the unset rate: no capture device was read
        Assert.False(window.View.Microphone.CommunicationsMode);
    }

    [Fact]
    public void The_listening_command_turns_hands_free_listening_off_again()
    {
        using var window = new TestWindow();
        window.View.ToggleListeningCommand.Execute(null);

        window.View.ToggleListeningCommand.Execute(null);

        Assert.False(window.View.Listening);
        Assert.True(window.View.HandsFree); // the menu stops the listening, it does not turn hands-free back off
        Assert.False(window.View.IsListeningIdle);
        Assert.Equal(1, window.MicrophoneStarts); // asked for once, never captured
    }

    [Fact]
    public void A_microphone_that_cannot_start_leaves_the_listening_off_with_the_reason()
    {
        using var window = new TestWindow(microphoneUnavailable: true);

        window.View.ToggleListeningCommand.Execute(null);

        Assert.False(window.View.Listening);
        Assert.True(window.View.HandsFree);
        Assert.False(window.View.IsListeningIdle);
        Assert.Equal(FriendlyError.MicrophoneMissing, window.View.CurrentError?.Kind);
        Assert.StartsWith(window.View.CurrentError!.Title, window.View.Error);
        Assert.Equal(0, window.MicrophoneStarts); // the start failed, so nothing is capturing
    }

    [Fact]
    public void Turning_hands_free_off_stops_the_listening()
    {
        using var window = new TestWindow();
        window.View.ToggleListeningCommand.Execute(null);

        window.View.HandsFree = false;

        Assert.False(window.View.Listening);
        Assert.False(window.View.IsListeningIdle);
        Assert.Equal(1, window.MicrophoneStarts);
    }
}
