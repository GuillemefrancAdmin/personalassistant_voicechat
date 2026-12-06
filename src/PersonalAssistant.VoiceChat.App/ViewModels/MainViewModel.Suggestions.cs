using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The empty conversation: a greeting and, in Répondre mode, sample questions to click (<see cref="Suggestions"/>).</summary>
public sealed partial class MainViewModel
{
    private static readonly HashSet<string> SuggestionInputs =
    [
        nameof(Mode), nameof(WebSearch), nameof(Notebooks), nameof(NotebooksAvailable), nameof(Relay), nameof(AssistantName),
        nameof(IsProcessing), nameof(IsRecording),
    ];

    /// <summary>The greeting, the hint and the samples for the current mode and options.</summary>
    public Suggestions CurrentSuggestions => Suggestions.For(Mode, ShowWebSearchOption && WebSearch,
        ShowWebSearchOption && Notebooks && NotebooksAvailable, AssistantName);

    /// <summary>The conversation has no entry yet and nothing is being recorded or answered: the empty state shows.</summary>
    public bool ShowEmptyState => Exchanges.Count == 0 && !IsProcessing && !IsRecording;

    /// <summary>The samples the empty state shows now (none when it is hidden or in Transcrire mode): get_state's suggestions.</summary>
    public IReadOnlyList<string> VisibleSuggestions => ShowEmptyState ? CurrentSuggestions.Questions : [];

    private void InitSuggestions()
    {
        Exchanges.CollectionChanged += (_, _) => RaiseSuggestions();
        PropertyChanged += (_, e) => { if (e.PropertyName is { } n && SuggestionInputs.Contains(n)) RaiseSuggestions(); };
    }

    private void RaiseSuggestions()
    {
        OnPropertyChanged(nameof(CurrentSuggestions));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(VisibleSuggestions));
        AskSuggestionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A sample of the empty conversation: asked as a typed question, the same path as <c>ask_text</c>.</summary>
    [RelayCommand(CanExecute = nameof(CanAskSuggestion))]
    private void AskSuggestion(string? question)
    {
        if (string.IsNullOrWhiteSpace(question) || !CanAskSuggestion(question)) return;
        _ = ProcessAsync(null, 0, question, _time.GetTimestamp(), null);
    }

    private bool CanAskSuggestion(string? question) => Mode == PipelineMode.Answer && !IsProcessing && !IsRecording;
}
