using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The error card (error-reporting): every error goes through <see cref="ShowError(FriendlyError, Action?)"/>, which
/// keeps <see cref="Error"/> (the French title and hint, what <c>get_state.error</c> reports) and <see cref="CurrentError"/>
/// (the card: kind, title, hint, details, buttons) in step, and remembers what « Réessayer » repeats.</summary>
public partial class MainViewModel
{
    /// <summary>The Windows page where desktop apps are allowed the microphone.</summary>
    public const string MicrophonePrivacyUri = "ms-settings:privacy-microphone";

    private Action? _retry;
    private bool _settingError;

    /// <summary>The card shown, or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasErrorDetail), nameof(ErrorAnnouncement))]
    public partial FriendlyError? CurrentError { get; set; }

    /// <summary>What a screen reader reads when the card appears: its title and what to do.</summary>
    public string ErrorAnnouncement => CurrentError is { } card
        ? (string.IsNullOrWhiteSpace(card.Hint) ? card.Title : $"{card.Title}. {card.Hint}")
        : Properties.Strings.Main_ErrorCard_Name;

    public bool HasErrorDetail => !string.IsNullOrWhiteSpace(CurrentError?.Detail);

    /// <summary>« Détails » unfolded.</summary>
    [ObservableProperty]
    public partial bool ErrorDetailOpen { get; set; }

    /// <summary>Opens a URI with the shell (the microphone privacy page); replaced in tests.</summary>
    internal Action<string> OpenUri { get; set; } = uri => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();

    private IEnumerable<string> Secrets => LogRedaction.SecretValues(Settings);

    /// <summary>Shows the card. <paramref name="retry"/> is what « Réessayer » repeats; without it the button is left out.</summary>
    internal void ShowError(FriendlyError error, Action? retry = null)
    {
        var card = retry is null ? error.WithoutRetry() : error;
        AppLog.Write($"error [{card.Kind}]: {(card.Detail.Length > 0 ? card.Detail : card.Hint)}");
        _settingError = true;
        try
        {
            _retry = card.CanRetry ? retry : null;
            ErrorDetailOpen = false;
            CurrentError = card;
            Error = card.Text;
        }
        finally
        {
            _settingError = false;
        }
    }

    internal void ShowError(Exception e, Action? retry = null) => ShowError(FriendlyError.From(e, Secrets), retry);

    /// <summary>An error known only by its text (events of the voice, playback and conversation store).</summary>
    internal void ShowError(string message, Action? retry = null) => ShowError(FriendlyError.From(message, Secrets), retry);

    /// <summary>A problem the app explains itself in French: shown as the card's sentence, with the technical text, if
    /// any, under « Détails ».</summary>
    internal void ShowProblem(string message, string detail = "", string kind = FriendlyError.Generic) =>
        ShowError(FriendlyError.Of(kind, detail, Secrets) with { Hint = message });

    /// <summary>Clears the card (a new action started, or it was closed).</summary>
    internal void ClearError() => Error = null;

    partial void OnErrorChanging(string? value)
    {
        if (_settingError) return;
        // Set from elsewhere (a control-point message, a reset): the card follows the text.
        _retry = null;
        CurrentError = string.IsNullOrEmpty(value) ? null : FriendlyError.From(value, Secrets).WithoutRetry();
    }

    /// <summary>The card's buttons, by action id.</summary>
    [RelayCommand]
    private void ErrorAction(string? id)
    {
        switch (id)
        {
            case FriendlyError.OpenMicSettings:
                try { OpenUri(MicrophonePrivacyUri); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { AppLog.Write($"mic settings: {e.Message}"); }
                break;
            case FriendlyError.Retry:
                Retry();
                break;
            case FriendlyError.Checks:
                ShowSideView(DiagnosticsView);
                break;
            case FriendlyError.OpenServer:
                ShowSideView(ServerView);
                break;
            case FriendlyError.OpenLog:
                ShowSideView(LogView);
                break;
        }
    }

    /// <summary>The card's ×.</summary>
    [RelayCommand]
    private void DismissError()
    {
        if (CurrentError is { } card) Report("error_dismissed", new { kind = card.Kind });
        ClearError();
    }

    /// <summary>« Réessayer »: repeats the failed action. Returns why it cannot (no card, or a card without it), else null.</summary>
    internal string? TryRetry()
    {
        if (CurrentError is null) return "There is nothing to retry: no error card is shown.";
        if (_retry is not { } retry) return $"The error card ({CurrentError.Kind}) has no « Réessayer »: there is nothing to repeat.";
        Report("retry", new { kind = CurrentError.Kind });
        ClearError();
        retry();
        return null;
    }

    [RelayCommand]
    private void Retry() => TryRetry();

    /// <summary>What « Réessayer » does after a failed question: ask it again, as text once it was transcribed (no second
    /// transcription), else from the same recording.</summary>
    private Action? RetryQuestion(List<float[]>? frames, int sampleRate, string? question) =>
        question is { Length: > 0 } text ? () => _ = ProcessAsync(null, 0, text, _time.GetTimestamp(), null)
        : frames is { Count: > 0 } ? () => _ = ProcessAsync(frames, sampleRate, null, _time.GetTimestamp(), null)
        : null;

    /// <summary>The ids of the card's buttons, for <c>get_state.errorActions</c>.</summary>
    internal IReadOnlyList<string> ErrorActionIds => CurrentError?.Actions.Select(a => a.Id).ToList() ?? [];
}
