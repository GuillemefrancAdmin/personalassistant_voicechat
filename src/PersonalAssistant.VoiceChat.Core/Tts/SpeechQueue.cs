using System.Diagnostics;
using System.Text.RegularExpressions;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tts;

/// <summary>Plays processed audio chunks back to back on a sample-accurate timeline.</summary>
public interface IAudioScheduler
{
    /// <summary>Sample rate of the samples passed to <see cref="Schedule"/>.</summary>
    int SampleRate { get; }

    /// <summary>Schedules a chunk right after what is already scheduled (or now + a small
    /// headroom), followed by <paramref name="pauseAfterS"/> of silence.</summary>
    ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId);

    /// <summary>Silences everything scheduled.</summary>
    void Stop();

    /// <summary>True while scheduled audio remains to be played.</summary>
    bool IsPlaying { get; }

    /// <summary>Raised when the last scheduled chunk has finished playing.</summary>
    event Action? Idle;
}

/// <param name="StartInS">Seconds from now until the chunk starts playing.</param>
/// <param name="StallS">How long the player ran dry waiting for this chunk (same message only).</param>
public readonly record struct ScheduleResult(double StartInS, double StallS);

/// <summary>An answer being read aloud. <paramref name="StopTimestamp"/> is the
/// <see cref="TimeProvider"/> timestamp of the end of the user's speech.</summary>
public sealed record SpeechMessage(string Id, long StopTimestamp);

/// <summary>TTS stats of one answer, as shown in the history.</summary>
public sealed record TtsStats(
    string? Voice, int Count, IReadOnlyList<double> SynthMs, double AudioMs, double? FirstAudioMs, double StallMs)
{
    public static readonly TtsStats Empty = new(null, 0, [], 0, null, 0);
}

/// <summary>Sends answer chunks to Voice Studio and schedules their audio (port of the web
/// UI's TTS queue). At most <see cref="MaxInFlight"/> requests run at once (Voice Studio runs
/// one generation and queues one more); sentences waiting for a slot are merged into one
/// request; chunks play in the order they were written.</summary>
public sealed partial class SpeechQueue
{
    public const int MaxInFlight = 2;
    public const int MaxChunkChars = 400; // cap when merging waiting sentences into one request
    // Pauses measured in Voice Studio's own one-block renders: ~0.45-0.65 s between
    // sentences, ~0.3-0.4 s after a comma.
    public const double ClausePauseS = 0.2;
    public const double SentencePauseS = 0.4;

    private readonly ISpeechSynthesizer _synth;
    private readonly IAudioScheduler _scheduler;
    private readonly Func<string?> _voice;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private readonly List<(string Text, SpeechMessage? Msg)> _pending = [];
    private readonly Dictionary<string, TtsStats> _stats = [];
    // The voice each message started speaking with: a person switch (another profile's voice) never changes the rest of an
    // answer already being made.
    private readonly Dictionary<string, string?> _messageVoices = [];
    // The speaking speed each message started with (its emotion's), by the same rule.
    private readonly Dictionary<string, double> _messageSpeeds = [];
    private readonly List<PlayedChunk> _played = [];
    private int _generation;
    private CancellationTokenSource _cts = new();
    private Task _chain = Task.CompletedTask;
    private int _inFlight;
    private int _outstanding; // chunks requested but not yet scheduled
    private string? _mutedMessageId;
    private bool _errorReported;
    private bool _speaking;

    public SpeechQueue(ISpeechSynthesizer synth, IAudioScheduler scheduler, Func<string?> voice, TimeProvider? time = null)
    {
        _synth = synth;
        _scheduler = scheduler;
        _voice = voice;
        _time = time ?? TimeProvider.System;
        _scheduler.Idle += Refresh;
    }

    /// <summary>Raised with "TTS: …" when a chunk fails (once per generation).</summary>
    public event Action<string>? Error;

    /// <summary>Raised with the message id and its updated TTS stats.</summary>
    public event Action<string, TtsStats>? StatsChanged;

    /// <summary>Raised right after a chunk of a message is scheduled, with the message id, the chunk as
    /// Voice Studio returned it (<see cref="VoiceStudioClient.PcmSampleRate"/>, before resampling) and the
    /// pause scheduled after it. Used to keep each answer's voice.</summary>
    public event Action<string, float[], double>? ChunkScheduled;

    /// <summary>Raised when the voice starts or stops (playing, synthesizing or waiting).</summary>
    public event Action<bool>? SpeakingChanged;

    public bool IsSpeaking { get { lock (_lock) return _speaking; } }

    /// <summary>A chunk handed to the scheduler: its text and when (<see cref="TimeProvider"/> timestamps) its sound
    /// starts and ends.</summary>
    private sealed record PlayedChunk(string? MessageId, string Text, long StartTs, long EndTs);

    private const int MaxPlayedChunks = 200;

    /// <summary>The text of the chunks of <paramref name="messageId"/> whose sound had started by
    /// <paramref name="atTimestamp"/> (a <see cref="TimeProvider.GetTimestamp"/> value), in order: what the user had
    /// heard of the answer by then. A chunk counts from its first sound, so one in progress is whole.</summary>
    public string PlayedText(string messageId, long atTimestamp)
    {
        lock (_lock)
            return string.Join(' ', _played.Where(c => c.MessageId == messageId && c.StartTs <= atTimestamp).Select(c => c.Text));
    }

    /// <summary>The text of every chunk whose sound overlaps the span from <paramref name="fromTimestamp"/> to
    /// <paramref name="toTimestamp"/>: what the assistant was saying then, for telling its own voice from the user's.</summary>
    public string SpokenText(long fromTimestamp, long toTimestamp)
    {
        lock (_lock)
            return string.Join(' ', _played.Where(c => c.StartTs <= toTimestamp && c.EndTs >= fromTimestamp).Select(c => c.Text));
    }

    [GeneratedRegex("[,;:]$")]
    private static partial Regex EndsWithClause();

    /// <summary>Records the voice used for a message's stats.</summary>
    public void BeginMessage(SpeechMessage msg)
    {
        UpdateStats(msg.Id, s => s with { Voice = _voice() });
    }

    /// <summary>Says this message in <paramref name="voice"/> (null: the active voice) at <paramref name="speed"/>: the emotion's variant of the
    /// voice and its pace. It only counts for a message not started yet.</summary>
    public void SetStyle(SpeechMessage msg, string? voice, double speed)
    {
        lock (_lock)
        {
            if (_messageVoices.ContainsKey(msg.Id)) return;
            if (_messageVoices.Count >= 64) { _messageVoices.Clear(); _messageSpeeds.Clear(); }
            var chosen = voice ?? _voice();
            _messageVoices[msg.Id] = chosen;
            _messageSpeeds[msg.Id] = speed;
            UpdateStats(msg.Id, s => s with { Voice = chosen });
        }
    }

    /// <summary>Queues a chunk of a message for synthesis. <paramref name="voice"/>: say this message in that voice instead of the
    /// active one (the voice samples of the onboarding); it only counts for a message not started yet.</summary>
    public void Enqueue(string text, SpeechMessage? msg, string? voice = null)
    {
        lock (_lock)
        {
            if (msg is not null && msg.Id == _mutedMessageId) return; // the user stopped this answer
            if (msg is not null && !_messageVoices.ContainsKey(msg.Id))
            {
                if (_messageVoices.Count >= 64) { _messageVoices.Clear(); _messageSpeeds.Clear(); }
                var chosen = voice ?? _voice();
                _messageVoices[msg.Id] = chosen;
                UpdateStats(msg.Id, s => s with { Voice = chosen });
            }
            _pending.Add((text, msg));
            Pump();
        }
        Refresh();
    }

    /// <summary>Stops the voice and drops the rest of <paramref name="messageId"/>'s speech
    /// (chunks of it enqueued later are ignored).</summary>
    public void StopVoice(string? messageId)
    {
        lock (_lock) _mutedMessageId = messageId;
        Stop();
    }

    /// <summary>Stops everything: cancels in-flight requests (closing their connections),
    /// clears pending chunks and silences scheduled audio.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _generation++;
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
            _pending.Clear();
            _scheduler.Stop();
            _chain = Task.CompletedTask;
            _outstanding = 0;
            _errorReported = false;
        }
        Refresh();
    }

    /// <summary>Pause (s) after a short clip played with <see cref="PlayClip"/>, before what follows it.</summary>
    public const double ClipPauseS = 0.05;

    /// <summary>Plays a short ready-made clip (24 kHz, as Voice Studio returns) at once, ahead of whatever is scheduled
    /// after it: the answer's chunks follow it, never over it. It belongs to no message, so it is not part of an
    /// answer's audio or stats; <see cref="Stop"/> silences it with the rest.</summary>
    public void PlayClip(float[] samples, double pauseAfterS = ClipPauseS)
    {
        float[] prepared;
        try
        {
            prepared = AudioDsp.PrepareChunk(Resample(samples), _scheduler.SampleRate);
        }
        catch (Exception e)
        {
            Trace.WriteLine($"[TTS clip] {e.Message}");
            return;
        }
        if (prepared.Length == 0) return;
        lock (_lock) _scheduler.Schedule(prepared, pauseAfterS, null);
        Refresh();
    }

    /// <summary>Loads the TTS model and voice before the first answer; the result is discarded.</summary>
    public async Task WarmUpAsync(string? voice)
    {
        try
        {
            await _synth.SynthesizeAsync("Bonjour.", voice, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Trace.WriteLine($"[TTS warm-up] {e.Message}");
        }
    }

    // Called under _lock.
    private void Pump()
    {
        while (_inFlight < MaxInFlight && _pending.Count > 0)
        {
            var (text, msg) = _pending[0];
            _pending.RemoveAt(0);
            while (_pending.Count > 0 && _pending[0].Msg == msg && text.Length + 1 + _pending[0].Text.Length <= MaxChunkChars)
            {
                text += " " + _pending[0].Text;
                _pending.RemoveAt(0);
            }
            var generation = _generation;
            var ct = _cts.Token;
            _inFlight++;
            _outstanding++;
            var audio = SynthesizeAsync(text, msg, msg is not null && _messageVoices.TryGetValue(msg.Id, out var mv) ? mv : _voice(),
                msg is not null && _messageSpeeds.TryGetValue(msg.Id, out var sp) ? sp : 1.0, ct);
            _chain = PlayAfterAsync(_chain, audio, text, msg, generation);
        }
    }

    private async Task<float[]> SynthesizeAsync(string text, SpeechMessage? msg, string? voice, double speed, CancellationToken ct)
    {
        try
        {
            var t0 = _time.GetTimestamp();
            var samples = await Task.Run(() => _synth.SynthesizeAsync(text, voice, speed, ct), ct).ConfigureAwait(false);
            if (msg is not null)
            {
                var ms = _time.GetElapsedTime(t0).TotalMilliseconds;
                UpdateStats(msg.Id, s => s with { Count = s.Count + 1, SynthMs = [.. s.SynthMs, ms] });
            }
            return samples;
        }
        finally
        {
            lock (_lock)
            {
                _inFlight--;
                Pump();
            }
        }
    }

    private async Task PlayAfterAsync(Task previous, Task<float[]> audio, string text, SpeechMessage? msg, int generation)
    {
        try { await previous.ConfigureAwait(false); } catch { /* reported by its own chunk */ }
        try
        {
            await PlayChunkAsync(audio, text, msg, generation).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                if (generation == _generation) _outstanding--;
            }
            Refresh();
        }
    }

    private async Task PlayChunkAsync(Task<float[]> audio, string text, SpeechMessage? msg, int generation)
    {
        float[] samples;
        try
        {
            samples = await audio.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            ReportError(generation, e.Message);
            return;
        }
        if (samples.Length == 0) return;
        float[] prepared;
        try
        {
            prepared = AudioDsp.PrepareChunk(Resample(samples), _scheduler.SampleRate);
        }
        catch (Exception e)
        {
            ReportError(generation, e.Message);
            return;
        }
        var pause = EndsWithClause().IsMatch(text) ? ClausePauseS : SentencePauseS;
        ScheduleResult result;
        lock (_lock)
        {
            if (generation != _generation) return;
            result = _scheduler.Schedule(prepared, pause, msg?.Id);
        }
        var startTs = _time.GetTimestamp() + (long)(result.StartInS * _time.TimestampFrequency);
        var endTs = startTs + (long)(prepared.Length / (double)_scheduler.SampleRate * _time.TimestampFrequency);
        lock (_lock)
        {
            _played.Add(new PlayedChunk(msg?.Id, text, startTs, endTs));
            if (_played.Count > MaxPlayedChunks) _played.RemoveRange(0, _played.Count - MaxPlayedChunks);
        }
        if (msg is null) return;
        ChunkScheduled?.Invoke(msg.Id, samples, pause);
        var firstSoundMs = _time.GetElapsedTime(msg.StopTimestamp).TotalMilliseconds + result.StartInS * 1000;
        var durationMs = prepared.Length * 1000.0 / _scheduler.SampleRate;
        UpdateStats(msg.Id, s => s with
        {
            AudioMs = s.AudioMs + durationMs,
            FirstAudioMs = s.FirstAudioMs ?? firstSoundMs,
            StallMs = s.FirstAudioMs is null ? s.StallMs : s.StallMs + result.StallS * 1000,
        });
    }

    private float[] Resample(float[] samples) =>
        _scheduler.SampleRate == VoiceStudioClient.PcmSampleRate
            ? samples
            : Resampler.Resample(samples, VoiceStudioClient.PcmSampleRate, _scheduler.SampleRate);

    private void ReportError(int generation, string message)
    {
        lock (_lock)
        {
            if (generation != _generation || _errorReported) return;
            _errorReported = true;
        }
        Error?.Invoke($"TTS: {message}");
    }

    private void UpdateStats(string id, Func<TtsStats, TtsStats> update)
    {
        TtsStats updated;
        lock (_lock)
        {
            updated = update(_stats.GetValueOrDefault(id, TtsStats.Empty));
            _stats[id] = updated;
        }
        StatsChanged?.Invoke(id, updated);
    }

    private void Refresh()
    {
        // The event is raised inside the lock on purpose: deciding _speaking and emitting the event must be one
        // atomic step. Doing it outside let two concurrent Refresh() calls (the one at the end of Enqueue and the
        // one at the end of PlayAfterAsync) decide in one order and emit in the other, so a subscriber could see
        // "stopped" before "started" and leave IsSpeaking wrong. Subscribers must not call back into SpeechQueue
        // synchronously; the app's handler defers its work with Post.
        lock (_lock)
        {
            var speaking = _scheduler.IsPlaying || _pending.Count > 0 || _outstanding > 0;
            if (speaking == _speaking) return;
            _speaking = speaking;
            SpeakingChanged?.Invoke(speaking);
        }
    }
}
