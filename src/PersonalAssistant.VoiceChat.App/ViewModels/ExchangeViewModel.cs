using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.App.Properties;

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

/// <summary>Web search and notebook lines of an answer: the search Gemma proposed (waiting for « oui » /
/// « non »), the searches that ran, the pages read, and the notebook lines. Shown, never spoken.</summary>
public sealed record SearchLines(string Proposed, IReadOnlyList<string> Searches, IReadOnlyList<Core.Browsing.PageVisit>? Pages = null,
    IReadOnlyList<Core.Notebooks.NotebookLine>? Notebooks = null)
{
    public static readonly SearchLines Empty = new("", []);
    /// <summary>Pages read (« 🌐 Page lue : title — site »).</summary>
    public IReadOnlyList<Core.Browsing.PageVisit> PagesRead => Pages ?? [];
    /// <summary>« 📓 Carnet : … », « 📄 Source : … », « 📓 Carnet créé : … ».</summary>
    public IReadOnlyList<Core.Notebooks.NotebookLine> NotebookLines => Notebooks ?? [];
    public bool HasProposed => Proposed.Length > 0;
    public bool HasAny => HasProposed || Searches.Count > 0 || PagesRead.Count > 0 || NotebookLines.Count > 0;
}

/// <summary>A memory under an answer: « M1 · text », with « · cité » when the answer cites it.</summary>
public sealed record MemoryLine(CitedMemory Memory)
{
    public string Tag => Memory.Tag;
    public string Text => Memory.Text;
    public bool Cited => Memory.Cited;
    public string CitedLabel => Cited ? Strings.Exchange_Cite : "";
}

/// <summary>A question with its label (« Ta question », or « Question de Marie » when the voice is recognised).</summary>
public sealed record QuestionBlock(string Label, string Text);

/// <summary>A recognised voice in the settings list; the name can be edited in place.</summary>
public sealed partial class SpeakerProfileViewModel(string id, string name, MainViewModel owner) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;

    /// <summary>What a screen reader says for its row (an item's name is its text).</summary>
    public override string ToString() => Name;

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

    /// <summary>The card (« À propos »): what this person said about themselves, edited in place.</summary>
    public string About
    {
        get => owner.AboutOf(Id);
        set { if (value != About) owner.SetSpeakerDetails(Id, value, null); }
    }

    /// <summary>« Homme », « Femme » or neither (not said).</summary>
    public bool IsMan
    {
        get => owner.SexOf(Id) == "homme";
        set { if (value) owner.SetSpeakerDetails(Id, null, "homme"); }
    }

    public bool IsWoman
    {
        get => owner.SexOf(Id) == "femme";
        set { if (value) owner.SetSpeakerDetails(Id, null, "femme"); }
    }

    public bool IsSexNotSaid
    {
        get => owner.SexOf(Id).Length == 0;
        set { if (value) owner.SetSpeakerDetails(Id, null, ""); }
    }

    /// <summary>« Au service depuis le 30 novembre 2026 »: the day this voice was enrolled.</summary>
    public string SinceText => owner.SinceTextOf(Id);

    /// <summary>The details changed from elsewhere (the control point): the window shows them again.</summary>
    public void RefreshDetails()
    {
        OnPropertyChanged(nameof(About));
        OnPropertyChanged(nameof(IsMan));
        OnPropertyChanged(nameof(IsWoman));
        OnPropertyChanged(nameof(IsSexNotSaid));
        OnPropertyChanged(nameof(SinceText));
    }

    [RelayCommand]
    private void Delete() => owner.DeleteSpeaker(this);

    /// <summary>« Faire connaissance »: starts (or finishes) the onboarding for this person.</summary>
    [RelayCommand]
    private Task StartOnboarding() => owner.StartOnboardingFromWindowAsync(Id);
}

/// <summary>A conversation in the left pane.</summary>
public sealed partial class ConversationItemViewModel(ConversationSummary summary, bool isCurrent, MainViewModel owner, bool archived = false, string? projectName = null) : ObservableObject
{
    public string Id { get; } = summary.Id;
    public string Title { get; } = summary.Title;
    public string? ProjectName { get; } = projectName;
    public bool HasProject => !string.IsNullOrWhiteSpace(ProjectName);
    public string ProjectBadgeText { get; } = string.IsNullOrWhiteSpace(projectName)
        ? ""
        : string.Format(Strings.Main_ConversationProjectBadge, projectName);
    public string AccessibleName { get; } = string.IsNullOrWhiteSpace(projectName)
        ? summary.Title
        : string.Format(Strings.Main_ConversationProjectAccessibleName, projectName, summary.Title);

    /// <summary>What a screen reader says for its row.</summary>
    public override string ToString() => AccessibleName;
    public string LastUsedText { get; } = FormatTime(summary.LastUsed.ToLocalTime());
    public string CountText { get; } = summary.ExchangeCount == 1 ? Strings.Exchange_1Echange : string.Format(Strings.Exchange_Echanges, summary.ExchangeCount);
    public bool IsCurrent { get; } = isCurrent;
    /// <summary>In the folded « Archives » group (« Archiver les conversations après 24 h »).</summary>
    public bool Archived { get; } = archived;
    /// <summary>The heading it is listed under in the side bar: « Archives », or its date.</summary>
    public string Group { get; } = archived ? Strings.Exchange_Archives : GroupOf(summary.LastUsed.ToLocalTime());

    /// <summary>« Aujourd'hui », « Hier », « 7 derniers jours », « 30 derniers jours », then « Plus ancien ».</summary>
    public static string GroupOf(DateTimeOffset t)
    {
        var days = (DateTime.Today - t.Date).TotalDays;
        return days <= 0 ? Strings.Exchange_AujourdHui : days <= 1 ? Strings.Exchange_Hier : days <= 7 ? Strings.Exchange_7DerniersJours
            : days <= 30 ? Strings.Exchange_30DerniersJours : Strings.Exchange_PlusAncien;
    }

    [RelayCommand]
    private void Open() => owner.OpenConversation(this);

    [RelayCommand]
    private Task Delete() => owner.DeleteConversationAsync(this);

    /// <summary>« 14:05 » today, « hier 14:05 », otherwise « 21 nov. 14:05 ».</summary>
    public static string FormatTime(DateTimeOffset t)
    {
        var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-CA");
        var today = DateTime.Today;
        return t.Date == today ? t.ToString("HH:mm", fr)
            : t.Date == today.AddDays(-1) ? "hier " + t.ToString("HH:mm", fr)
            : t.Year == today.Year ? t.ToString("d MMM HH:mm", fr)
            : t.ToString("d MMM yyyy", fr);
    }
}

/// <summary>A history entry: a transcript, or a question and its answer, in the current conversation.</summary>
public sealed partial class ExchangeViewModel : ObservableObject
{
    private readonly Action<ExchangeViewModel>? _togglePlay;

    public ExchangeViewModel(int number, string? text, string? question, string? answer, MessageStatsViewModel stats,
        SearchLines? searches = null, int? turn = null, string? speakerName = null, bool fromControl = false,
        string? conversationId = null, string? questionAudio = null, string? answerAudio = null,
        Action<ExchangeViewModel>? togglePlay = null, IReadOnlyList<UsedMemory>? memories = null)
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
        ConversationId = conversationId;
        QuestionAudio = questionAudio;
        AnswerAudio = answerAudio;
        _togglePlay = togglePlay;
        Memories = [.. MemoryTags.Mark(memories ?? [], answer).Select(m => new MemoryLine(m))];
    }

    /// <summary>A saved entry, as shown again when its conversation is reopened.</summary>
    public static ExchangeViewModel FromSaved(string conversationId, SavedEntry e, MessageStatsViewModel stats, Action<ExchangeViewModel> togglePlay) =>
        new(e.Number, e.Text, e.Question, e.Answer, stats, new SearchLines(e.SearchProposed, e.Searches, e.Pages, e.Notebooks), e.Turn, e.Speaker, e.FromControl,
            conversationId, e.QuestionAudio, e.AnswerAudio, togglePlay, e.Memories);

    /// <summary>The long-term memories the proxy gave the model for this answer (« Mémoire »), cited ones marked.</summary>
    public IReadOnlyList<MemoryLine> Memories { get; }
    public bool HasMemories => Memories.Count > 0;

    public SearchLines Searches { get; }
    public string? ConversationId { get; }

    /// <summary>File name of the saved question recording, or null.</summary>
    public string? QuestionAudio { get; }

    /// <summary>File name of the saved answer voice, or null (set once the voice has ended).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAudio))]
    public partial string? AnswerAudio { get; set; }

    public bool HasAudio => QuestionAudio is not null || AnswerAudio is not null;

    /// <summary>This entry is being replayed (highlight, play button shows stop).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayLabel), nameof(PlayTooltip))]
    public partial bool IsPlaying { get; set; }

    public string PlayLabel => IsPlaying ? "■" : "▶";
    public string PlayTooltip => IsPlaying ? Strings.Exchange_ArreterLaLecture : Strings.Exchange_ReecouterTaQuestionPuisLa;

    [RelayCommand]
    private void Play() => _togglePlay?.Invoke(this);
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
        (SpeakerName is { } n ? string.Format(Strings.Exchange_QuestionDe, n) : Strings.Main_TaQuestion) + (FromControl ? Strings.Exchange_ViaControleIA : ""), Question ?? "");

    public bool IsQa => Answer is not null;
    public bool HasQuestion => !string.IsNullOrEmpty(Question);
    /// <summary>Turn number in the conversation (Conversation option), or null.</summary>
    public int? Turn { get; }
    public string Header => string.Format(IsQa ? Strings.Exchange_HeaderQa : Strings.Exchange_HeaderTranscript, Number) + (Turn is { } t ? string.Format(Strings.Exchange_Tour, t) : "");
    public string Body => IsQa ? Answer! : Text ?? "";

    /// <summary>What Copy puts on the clipboard.</summary>
    public string CopyText => IsQa
        ? HasQuestion ? string.Format(Strings.Exchange_QuestionReponse, Question, Answer) : Answer!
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
