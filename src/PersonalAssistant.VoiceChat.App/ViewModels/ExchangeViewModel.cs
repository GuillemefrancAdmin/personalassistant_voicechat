using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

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

/// <summary>Web search lines of an answer: the search Gemma proposed (waiting for « oui » /
/// « non ») and the searches that ran. Shown, never spoken.</summary>
public sealed record SearchLines(string Proposed, IReadOnlyList<string> Searches)
{
    public static readonly SearchLines Empty = new("", []);
    public bool HasProposed => Proposed.Length > 0;
    public bool HasAny => HasProposed || Searches.Count > 0;
}

/// <summary>A question with its label (« Ta question », or « Question de Marie » when the voice is recognised).</summary>
public sealed record QuestionBlock(string Label, string Text);

/// <summary>A recognised voice in the settings list; the name can be edited in place.</summary>
public sealed partial class SpeakerProfileViewModel(string id, string name, MainViewModel owner) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string EditName { get; set; } = name;

    /// <summary>Renommer: shows the name field; pressing again (OK) saves it.</summary>
    [RelayCommand]
    private void Rename()
    {
        if (!IsEditing)
        {
            EditName = Name;
            IsEditing = true;
            return;
        }
        IsEditing = false;
        if (EditName.Trim() != Name) owner.RenameSpeaker(this, EditName);
    }

    [RelayCommand]
    private void CancelRename() => IsEditing = false;

    [RelayCommand]
    private void Delete() => owner.DeleteSpeaker(this);
}

/// <summary>A "Nouvelle conversation" line in the history list.</summary>
public sealed record ConversationSeparator;

/// <summary>A history entry: a transcript, or a question and its answer.</summary>
public sealed partial class ExchangeViewModel : ObservableObject
{
    public ExchangeViewModel(int number, string? text, string? question, string? answer, MessageStatsViewModel stats,
        SearchLines? searches = null, int? turn = null, string? speakerName = null, bool fromControl = false)
    {
        Number = number;
        FromControl = fromControl;
        Turn = turn;
        SpeakerName = speakerName;
        Text = text;
        Question = question;
        Answer = answer;
        Stats = stats;
        Searches = searches ?? SearchLines.Empty;
    }

    public SearchLines Searches { get; }

    public int Number { get; }
    public string? Text { get; }
    public string? Question { get; }
    public string? Answer { get; }
    public MessageStatsViewModel Stats { get; }

    /// <summary>First name of the recognised speaker, or null.</summary>
    public string? SpeakerName { get; }

    /// <summary>Asked through the local control point (an AI agent), not at the microphone.</summary>
    public bool FromControl { get; }

    /// <summary>The question and its label: « TA QUESTION », or the speaker's name when recognised;
    /// « via contrôle IA » when an agent asked it.</summary>
    public QuestionBlock QuestionBlock => new(
        (SpeakerName is { } n ? $"Question de {n}" : "Ta question") + (FromControl ? " · via contrôle IA" : ""), Question ?? "");

    public bool IsQa => Answer is not null;
    public bool HasQuestion => !string.IsNullOrEmpty(Question);
    /// <summary>Turn number in the conversation (Conversation option), or null.</summary>
    public int? Turn { get; }
    public string Header => $"{(IsQa ? "Échange" : "Transcript")} #{Number}" + (Turn is { } t ? $" · tour {t}" : "");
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
