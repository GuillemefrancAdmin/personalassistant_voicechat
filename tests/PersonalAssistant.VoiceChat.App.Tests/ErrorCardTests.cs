using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The error card of the main window (error-reporting): its buttons do what they say, Réessayer repeats the failed
/// action, × closes it.</summary>
public sealed class ErrorCardTests
{
    [Fact]
    public void Retry_starts_the_microphone_once_windows_allows_it_and_clears_the_card()
    {
        using var window = new TestWindow(microphoneUnavailable: true);
        window.View.ToggleListeningCommand.Execute(null);
        Assert.Equal(FriendlyError.MicrophoneMissing, window.View.CurrentError?.Kind);
        Assert.Contains(FriendlyError.Retry, window.View.ErrorActionIds);
        Assert.False(window.View.Listening);

        window.MicrophoneUnavailable = false; // the person plugged a microphone in, or allowed it
        window.View.ErrorActionCommand.Execute(FriendlyError.Retry);

        Assert.True(window.View.Listening);
        Assert.Equal(1, window.MicrophoneStarts);
        Assert.Null(window.View.CurrentError);
        Assert.Null(window.View.Error);
    }

    [Fact]
    public void Retry_that_fails_again_shows_the_card_again()
    {
        using var window = new TestWindow(microphoneUnavailable: true);
        window.View.ToggleListeningCommand.Execute(null);
        window.View.RetryCommand.Execute(null);
        Assert.Equal(FriendlyError.MicrophoneMissing, window.View.CurrentError?.Kind);
    }

    [Fact]
    public void The_microphone_settings_button_opens_the_windows_privacy_page()
    {
        using var window = new TestWindow();
        var opened = new List<string>();
        window.View.OpenUri = opened.Add;
        window.View.ShowError(new Core.Audio.MicrophoneUnavailableException(new UnauthorizedAccessException()), retry: () => { });
        Assert.Equal([FriendlyError.OpenMicSettings, FriendlyError.Retry], window.View.ErrorActionIds);

        window.View.ErrorActionCommand.Execute(FriendlyError.OpenMicSettings);

        Assert.Equal(["ms-settings:privacy-microphone"], opened);
        Assert.NotNull(window.View.CurrentError); // the card stays until Réessayer or ×
    }

    [Fact]
    public void The_server_and_checks_buttons_open_outils_on_that_view()
    {
        using var window = new TestWindow();
        window.View.ShowError(new Core.Llm.ModelException("LiteLLM 401: bad key", statusCode: 401));
        window.View.ErrorActionCommand.Execute(FriendlyError.OpenServer);
        Assert.Equal(MainViewModel.ServerView, window.View.ToolsView);
        window.View.ErrorActionCommand.Execute(FriendlyError.Checks);
        Assert.Equal(MainViewModel.DiagnosticsView, window.View.ToolsView);
        window.View.ErrorActionCommand.Execute(FriendlyError.OpenLog);
        Assert.Equal(MainViewModel.LogView, window.View.ToolsView);
    }

    [Fact]
    public void Close_hides_the_card_and_leaves_the_app_idle()
    {
        using var window = new TestWindow();
        window.View.ShowError(new InvalidOperationException("Sequence contains no elements"));
        Assert.Equal("Une erreur est survenue", window.View.CurrentError?.Title);
        Assert.Equal("Sequence contains no elements", window.View.CurrentError?.Detail);

        window.View.DismissErrorCommand.Execute(null);

        Assert.Null(window.View.CurrentError);
        Assert.False(window.View.HasError);
        Assert.False(window.View.IsProcessing);
        Assert.Equal("There is nothing to retry: no error card is shown.", window.View.TryRetry());
    }

    [Fact]
    public void A_card_without_something_to_repeat_has_no_retry_button()
    {
        using var window = new TestWindow();
        window.View.ShowError(new Core.Llm.ModelException("LiteLLM unreachable: x", failure: Core.Llm.ModelFailure.Unreachable));
        Assert.DoesNotContain(FriendlyError.Retry, window.View.ErrorActionIds);
        Assert.Contains("no « Réessayer »", window.View.TryRetry());
    }

    [Fact]
    public void Every_card_button_has_a_control_route()
    {
        var routes = (ControlCoverage.PerParameter)ControlCoverage.Commands["MainViewModel.ErrorActionCommand"];
        var ids = FriendlyError.Kinds.SelectMany(k => FriendlyError.Of(k, "").Actions).Select(a => a.Id).ToHashSet();
        Assert.True(ids.SetEquals(routes.Routes.Keys), $"Card buttons: {string.Join(", ", ids)}; routes: {string.Join(", ", routes.Routes.Keys)}");
    }
}
