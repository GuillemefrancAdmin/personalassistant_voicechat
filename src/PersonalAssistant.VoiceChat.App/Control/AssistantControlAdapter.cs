using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.App.Control;

/// <summary>The local control point's view of the app. Every call runs on the UI thread and goes through
/// the same properties and commands as the window, so options persist and refusals match.</summary>
public sealed class AssistantControlAdapter : IAssistantController
{
    private readonly MainViewModel _vm;
    private readonly Dispatcher _dispatcher;
    private int _nextId;

    public AssistantControlAdapter(MainViewModel vm, Dispatcher dispatcher, ControlEventLog events)
    {
        _vm = vm;
        _dispatcher = dispatcher;
        vm.Activity += (type, data) => events.Append(type, data);
    }

    private Task<T> OnUi<T>(Func<T> action) => _dispatcher.InvokeAsync(action).Task;

    public Task<ControlState> GetStateAsync(CancellationToken ct) => OnUi(State);

    public Task<ControlState> SetOptionsAsync(ControlOptions o, CancellationToken ct) => OnUi(() =>
    {
        // Check everything first: on a refusal nothing changes.
        if (o.Mode is { } mode && mode != _vm.Mode && !_vm.ModeEnabled)
            throw new ControlException("mode cannot change while a recording or an answer is in progress (as in the window).");
        if (o.Chunking is { } chunking && TtsChunking.All.All(c => c.Id != chunking))
            throw new ControlException($"chunking \"{chunking}\" is not valid: use one of {string.Join(", ", TtsChunking.All.Select(c => c.Id))}.");
        VoiceOption? voice = null;
        if (o.Voice is { } wanted)
        {
            voice = _vm.Voices.FirstOrDefault(v => v.Id == wanted)
                ?? _vm.Voices.FirstOrDefault(v => string.Equals(Name(v), wanted, StringComparison.OrdinalIgnoreCase))
                ?? throw new ControlException($"voice \"{wanted}\" is not offered: use one of {string.Join(", ", _vm.Voices.Select(Name))}.");
        }
        var handsFree = o.HandsFree ?? _vm.HandsFree;
        if (o.Listening == true && !handsFree)
            throw new ControlException("listening needs hands_free on.");

        if (o.Mode is { } m) _vm.Mode = m;
        if (o.Speak is { } speak) _vm.SpeakAnswers = speak;
        if (o.Relay is { } relay) _vm.Relay = relay;
        if (o.WebSearch is { } search) _vm.WebSearch = search;
        if (o.Conversation is { } conversation) _vm.ConversationEnabled = conversation;
        if (o.RecognizeSpeakers is { } recognize) _vm.RecognizeSpeakers = recognize;
        if (o.Expressive is { } expressive) _vm.Expressive = expressive;
        if (o.Chunking is { } c) _vm.TtsChunkingId = c;
        if (voice is not null) _vm.Voice = voice.Id;
        if (o.Live is { } live) _vm.LiveEnabled = live;
        if (o.HandsFree is { } hf) _vm.HandsFree = hf;
        if (o.Face is { } face) _vm.FaceEnabled = face;
        if (o.Listening is { } listening) _vm.Listening = listening;
        return State();
    });

    public Task<QuestionTicket> AskTextAsync(string question, CancellationToken ct) => OnUi(() =>
    {
        if (_vm.Mode != PipelineMode.Answer)
            throw new ControlException("Text questions need Répondre mode: set_options mode=\"answer\" first.");
        var control = NewQuestion();
        _ = _vm.ProcessTextAsync(question, control);
        return new QuestionTicket(control.Id, control.Done.Task);
    });

    public async Task<QuestionTicket> AskAudioAsync(byte[] wav, AudioInjection injection, CancellationToken ct)
    {
        float[] mono;
        int rate;
        try
        {
            (mono, rate) = await Task.Run(() => WavDecoder.Decode(wav), ct).ConfigureAwait(false);
        }
        catch (WavFormatException e)
        {
            throw new ControlException(e.Message);
        }
        return await OnUi(() =>
        {
            var control = NewQuestion();
            if (injection == AudioInjection.Recording)
            {
                if (_vm.IsRecording) throw new ControlException("A recording is in progress: stop it first.");
                _ = _vm.ProcessRecordingAsync(mono, rate, control);
            }
            else
            {
                if (_vm.VadState == VadState.Off)
                    throw new ControlException("Microphone audio needs hands-free listening on: set_options hands_free=true listening=true first.");
                _ = Task.Run(() => _vm.InjectMicrophoneAsync(mono, rate, control), CancellationToken.None);
            }
            return new QuestionTicket(control.Id, control.Done.Task);
        }).ConfigureAwait(false);
    }

    public Task<ControlState> StopAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.StopAllCommand.Execute(null);
        return State();
    });

    public Task<ControlState> NewConversationAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.NewConversationCommand.Execute(null);
        return State();
    });

    public Task<HistoryPage> GetHistoryAsync(int limit, CancellationToken ct) => OnUi(() => new HistoryPage
    {
        ConversationId = _vm.CurrentConversationId,
        Title = _vm.CurrentConversationTitle,
        Entries = [.. _vm.Exchanges.Take(limit).Select(e => new HistoryItem
        {
            Kind = e.IsQa ? "exchange" : "transcript", Number = e.Number, Question = e.Question, Answer = e.Answer,
            Text = e.Text, Searches = e.Searches.Searches, Turn = e.Turn, Speaker = e.SpeakerName,
            FromControl = e.FromControl, Stats = e.Stats.Stats.Server,
            HasQuestionAudio = e.QuestionAudio is not null, HasAnswerAudio = e.AnswerAudio is not null,
        })],
    });

    public Task<IReadOnlyList<ConversationInfo>> ListConversationsAsync(CancellationToken ct) => OnUi(() =>
    {
        IReadOnlyList<ConversationInfo> list = [.. _vm.ConversationSummaries.Select(c => new ConversationInfo
        {
            Id = c.Id, Title = c.Title, LastUsed = c.LastUsed, Exchanges = c.ExchangeCount, Current = c.Id == _vm.CurrentConversationId,
        })];
        return list;
    });

    private ControlQuestion NewQuestion() => new($"c{Interlocked.Increment(ref _nextId)}");

    /// <summary>A voice's name without the "(Auto)" / engine suffix shown in the list.</summary>
    private static string Name(VoiceOption v)
    {
        var cut = v.Display.LastIndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? v.Display[..cut] : v.Display;
    }

    private ControlState State() => new()
    {
        Mode = _vm.Mode == PipelineMode.Answer ? "answer" : "transcribe",
        Speak = _vm.SpeakAnswers,
        Relay = _vm.Relay,
        WebSearch = _vm.WebSearch,
        Conversation = _vm.ConversationEnabled,
        RecognizeSpeakers = _vm.RecognizeSpeakers,
        Expressive = _vm.Expressive,
        Chunking = _vm.TtsChunkingId,
        ChunkingOptions = [.. TtsChunking.All.Select(c => c.Id)],
        Voice = string.IsNullOrEmpty(_vm.Voice) ? null : _vm.Voice,
        Voices = [.. _vm.Voices.Select(v => new ControlVoice(v.Id, Name(v)))],
        Live = _vm.LiveEnabled,
        HandsFree = _vm.HandsFree,
        Face = _vm.FaceEnabled,
        Listening = _vm.VadState switch { VadState.Speech => "speech", VadState.Listening => "listening", _ => "off" },
        Recording = _vm.IsRecording,
        Generating = _vm.IsProcessing,
        Speaking = _vm.IsSpeaking,
        PendingSearch = _vm.PendingSearchQuery,
        ConversationTurns = _vm.ConversationTurns,
        ConversationId = _vm.CurrentConversationId,
        Error = string.IsNullOrEmpty(_vm.Error) ? null : _vm.Error,
    };
}
