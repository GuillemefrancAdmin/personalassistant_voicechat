using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.App.Controls;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Browsing;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Face3D;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Replay and answer audio: an entry, or the whole conversation, is played back through <see cref="PlaybackEngine"/>, and the audio an answer already generated is kept so it can be heard again without being produced twice.</summary>
public partial class MainViewModel
{
    // ---- Replay ---------------------------------------------------------------------------

    private ReplayItem ItemFor(ExchangeViewModel e) => new(e.Number,
        e.QuestionAudio is { } q && e.ConversationId is { } id ? _library.AudioPath(id, q) : null,
        e.AnswerAudio is { } a && e.ConversationId is { } id2 ? _library.AudioPath(id2, a) : null);

    /// <summary>An entry's play button: plays it (ending another replay), or stops it while it plays.</summary>
    private void ToggleReplay(ExchangeViewModel entry)
    {
        if (entry.IsPlaying)
        {
            _replay.Stop();
            return;
        }
        if (!CanReplay || !entry.HasAudio) return;
        Error = null;
        _replay.Play([ItemFor(entry)]);
    }

    /// <summary>"Tout lire": every entry with audio, oldest first; pressed again, stops.</summary>
    [RelayCommand]
    private void ReplayAll()
    {
        if (IsReplayingAll)
        {
            _replay.Stop();
            return;
        }
        if (!CanReplay) return;
        var items = Exchanges.Where(e => e.HasAudio).Reverse().Select(ItemFor).ToList();
        if (items.Count == 0) return;
        Error = null;
        _replay.Play(items, all: true);
    }

    /// <summary>The control point's replay of one entry: null, or why it is refused.</summary>
    internal string? PlayEntry(int number)
    {
        var entry = Exchanges.FirstOrDefault(e => e.Number == number);
        if (entry is null) return $"Entry {number} is not in the current conversation.";
        if (!entry.HasAudio) return $"Entry {number} has no saved audio.";
        if (!CanReplay) return "A replay needs no answer being made or read aloud and no recording (as in the window).";
        Error = null;
        _replay.Play([ItemFor(entry)]);
        OnReplayChanged(); // the state an agent reads back is already up to date
        return null;
    }

    /// <summary>The control point's « Tout lire »: null, or why it is refused.</summary>
    internal string? PlayAll()
    {
        if (!CanReplay) return "A replay needs no answer being made or read aloud and no recording (as in the window).";
        var items = Exchanges.Where(e => e.HasAudio).Reverse().Select(ItemFor).ToList();
        if (items.Count == 0) return "No entry of the current conversation has saved audio.";
        Error = null;
        _replay.Play(items, all: true);
        OnReplayChanged();
        return null;
    }

    internal void StopReplay()
    {
        _replay.Stop();
        OnReplayChanged();
    }

    /// <summary>The entry being replayed, or null.</summary>
    internal int? ReplayingEntry => IsReplaying ? _replay.PlayingNumber : null;

    private bool _replayReported;

    private void OnReplayChanged()
    {
        IsReplaying = _replay.IsReplaying;
        if (IsReplaying != _replayReported)
        {
            _replayReported = IsReplaying;
            if (IsReplaying) Report("replay_started", new { all = _replay.IsReplayingAll, entry = _replay.PlayingNumber });
            else Report("replay_stopped");
        }
        IsReplayingAll = IsReplaying && _replay.IsReplayingAll;
        var playing = IsReplaying ? _replay.PlayingNumber : null;
        foreach (var e in Exchanges)
        {
            var now = e.Number == playing;
            if (now && !e.IsPlaying) PlayingEntryChanged?.Invoke(e);
            e.IsPlaying = now;
        }
    }

    // ---- Answer audio -----------------------------------------------------------------------

    /// <summary>The voice has stopped (ended, stopped or replaced): each answer still waiting for its
    /// voice gets what was synthesised, and its final stats.</summary>
    private void FinishAnswerAudio()
    {
        if (_speech.IsSpeaking) return;
        foreach (var (messageId, (conversationId, number)) in _pendingAnswerAudio.ToList())
        {
            _pendingAnswerAudio.Remove(messageId);
            var wav = _recorder.Finish(messageId);
            var stats = _statsById.GetValueOrDefault(messageId)?.Stats;
            var name = $"a{number}.wav";
            _library.UpdateEntry(conversationId, number, e => e with
            {
                AnswerAudio = wav is null ? e.AnswerAudio : name,
                Stats = stats ?? e.Stats,
            }, wav is null ? null : (name, wav));
            if (wav is not null && Exchanges.FirstOrDefault(x => x.ConversationId == conversationId && x.Number == number) is { } shown)
            {
                shown.AnswerAudio = name;
                OnPropertyChanged(nameof(HasReplayableAudio));
            }
        }
    }

    partial void OnRecognizeSpeakersChanged(bool value) => QueueSave();
    partial void OnLiveEnabledChanged(bool value) => QueueSave();

    partial void OnHandsFreeChanged(bool value)
    {
        if (!_initialized) return;
        if (value && IsRecording) StopRecording(); // sends what was recorded
        if (!value) Listening = false;
        QueueSave();
    }

    partial void OnListeningChanged(bool value)
    {
        if (value) StartListening();
        else StopListening();
        if (!value) Asleep = false; // sleep is a state of hands-free listening
    }

}
