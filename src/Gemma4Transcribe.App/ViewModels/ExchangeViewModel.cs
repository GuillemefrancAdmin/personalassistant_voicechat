using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gemma4Transcribe.Core.Presentation;

namespace Gemma4Transcribe.App.ViewModels;

/// <summary>Live timing stats of one message; keeps updating while its answer is read aloud.</summary>
public sealed partial class MessageStatsViewModel(Func<string?, string?> voiceName) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Groups))]
    public partial MessageStats Stats { get; set; } = new();

    public IReadOnlyList<StatGroup> Groups => StatsPresenter.Build(Stats, voiceName(Stats.Tts?.Voice));

    public void Update(Func<MessageStats, MessageStats> update) => Stats = update(Stats);

    public void Refresh() => OnPropertyChanged(nameof(Groups));
}

/// <summary>A history entry: a transcript, or a question and its answer.</summary>
public sealed partial class ExchangeViewModel : ObservableObject
{
    public ExchangeViewModel(int number, string? text, string? question, string? answer, MessageStatsViewModel stats)
    {
        Number = number;
        Text = text;
        Question = question;
        Answer = answer;
        Stats = stats;
    }

    public int Number { get; }
    public string? Text { get; }
    public string? Question { get; }
    public string? Answer { get; }
    public MessageStatsViewModel Stats { get; }

    public bool IsQa => Answer is not null;
    public bool HasQuestion => !string.IsNullOrEmpty(Question);
    public string Header => $"{(IsQa ? "Échange" : "Transcript")} #{Number}";
    public string Body => IsQa ? Answer! : Text ?? "";

    /// <summary>What Copy puts on the clipboard.</summary>
    public string CopyText => IsQa
        ? HasQuestion ? $"Question : {Question}\nRéponse : {Answer}" : Answer!
        : Text ?? "";

    [RelayCommand]
    private void Copy()
    {
        try
        {
            Clipboard.SetText(CopyText);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard is momentarily locked by another app; nothing to do.
        }
    }
}
