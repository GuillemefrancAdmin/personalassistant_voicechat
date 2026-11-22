using System.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.History;

/// <summary>An entry to replay: its number and the full paths of its saved audio (null when none).</summary>
public sealed record ReplayItem(int Number, string? QuestionPath, string? AnswerPath)
{
    public bool HasAudio => QuestionPath is not null || AnswerPath is not null;
}

/// <summary>Replays saved dialog through the same scheduler as the assistant's voice: per entry the
/// question, 0.5 s, then the answer; 1 s between entries. A file that cannot be read is skipped with
/// <see cref="MissingAudioError"/>. Tracks which entry is being heard until the last one ends.</summary>
public sealed class ReplayPlayer : IDisposable
{
    public const double QuestionAnswerPauseS = 0.5;
    public const double BetweenEntriesPauseS = 1.0;
    public const string MissingAudioError = "Audio introuvable pour cet échange";
    /// <summary>Message ids of replayed audio: the user's own question, and the assistant's answer.</summary>
    public const string QuestionMessagePrefix = "replay:q:";
    public const string AnswerMessagePrefix = "replay:a:";
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    private readonly IAudioScheduler _scheduler;
    private readonly TimeProvider _time;
    private readonly Func<string, byte[]> _readFile;
    private readonly Action<string> _log;
    private readonly object _lock = new();
    private ITimer? _timer;
    private long _startTimestamp;
    private List<(int Number, double StartS)> _starts = [];
    private double _endS;
    private int _generation;

    public ReplayPlayer(IAudioScheduler scheduler, TimeProvider? time = null, Func<string, byte[]>? readFile = null, Action<string>? log = null)
    {
        _scheduler = scheduler;
        _time = time ?? TimeProvider.System;
        _readFile = readFile ?? File.ReadAllBytes;
        _log = log ?? (m => Trace.WriteLine(m));
    }

    /// <summary>Raised (on any thread) when the replay starts, moves to another entry or ends.</summary>
    public event Action? Changed;

    /// <summary>Raised with <see cref="MissingAudioError"/> when a saved file cannot be read.</summary>
    public event Action<string>? Error;

    public bool IsReplaying { get { lock (_lock) return _timer is not null; } }

    /// <summary>True while the whole conversation ("Tout lire") is replayed.</summary>
    public bool IsReplayingAll { get; private set; }

    /// <summary>Number of the entry being heard, or null.</summary>
    public int? PlayingNumber { get; private set; }

    /// <summary>The entry numbers this replay holds (oldest first).</summary>
    public IReadOnlyList<int> Numbers { get { lock (_lock) return [.. _starts.Select(s => s.Number)]; } }

    /// <summary>Replays the entries in the order given (oldest first), ending any replay in progress.
    /// <paramref name="all"/>: started by "Tout lire".</summary>
    public void Play(IReadOnlyList<ReplayItem> items, bool all = false)
    {
        Stop();
        // Load everything first: a missing file is skipped, the rest still plays.
        var parts = new List<(int Number, float[]? Question, float[]? Answer)>();
        foreach (var item in items)
        {
            var q = Load(item.QuestionPath);
            var a = Load(item.AnswerPath);
            if (q is not null || a is not null) parts.Add((item.Number, q, a));
        }
        if (parts.Count == 0) return;

        var starts = new List<(int, double)>();
        var end = 0.0;
        lock (_lock)
        {
            var generation = ++_generation;
            _startTimestamp = _time.GetTimestamp();
            for (var i = 0; i < parts.Count; i++)
            {
                var (number, q, a) = parts[i];
                var after = i < parts.Count - 1 ? BetweenEntriesPauseS : 0;
                double? entryStart = null;
                if (q is not null)
                {
                    var r = _scheduler.Schedule(q, a is not null ? QuestionAnswerPauseS : after, QuestionMessagePrefix + number);
                    entryStart = Elapsed() + r.StartInS;
                    end = entryStart.Value + Seconds(q);
                }
                if (a is not null)
                {
                    var r = _scheduler.Schedule(a, after, AnswerMessagePrefix + number);
                    var start = Elapsed() + r.StartInS;
                    entryStart ??= start;
                    end = start + Seconds(a);
                }
                starts.Add((number, entryStart!.Value));
            }
            _starts = starts;
            _endS = end;
            IsReplayingAll = all;
            PlayingNumber = parts[0].Number;
            _timer = _time.CreateTimer(_ => OnTick(generation), null, Tick, Tick);
        }
        Changed?.Invoke();
    }

    /// <summary>Ends the replay (silences what is scheduled). Does nothing when not replaying.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (_timer is null) return;
            _scheduler.Stop();
            End();
        }
        Changed?.Invoke();
    }

    // Called under _lock.
    private void End()
    {
        _generation++;
        _timer?.Dispose();
        _timer = null;
        _starts = [];
        PlayingNumber = null;
        IsReplayingAll = false;
    }

    private void OnTick(int generation)
    {
        lock (_lock)
        {
            if (generation != _generation) return;
            var now = Elapsed();
            int? playing = null;
            foreach (var (number, start) in _starts)
                if (now >= start || playing is null) playing = number;
            if (now >= _endS) End();
            else if (playing == PlayingNumber) return;
            else PlayingNumber = playing;
        }
        Changed?.Invoke();
    }

    private double Elapsed() => _time.GetElapsedTime(_startTimestamp).TotalSeconds;

    private double Seconds(float[] samples) => samples.Length / (double)_scheduler.SampleRate;

    private float[]? Load(string? path)
    {
        if (path is null) return null;
        try
        {
            var (mono, rate) = WavDecoder.Decode(_readFile(path), maxSeconds: 3600);
            return Resampler.Resample(mono, rate, _scheduler.SampleRate);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WavFormatException)
        {
            _log($"replay: {path} cannot be read ({e.Message}), skipped");
            Error?.Invoke(MissingAudioError);
            return null;
        }
    }

    public void Dispose()
    {
        lock (_lock) End();
    }
}
