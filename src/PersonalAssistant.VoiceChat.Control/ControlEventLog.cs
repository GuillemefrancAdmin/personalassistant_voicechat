namespace PersonalAssistant.VoiceChat.Control;

/// <summary>One thing that happened in the app, numbered in order.</summary>
public sealed record ControlEvent(long Seq, DateTimeOffset Time, string Type, object? Data);

/// <summary>Events newer than the number asked for. <see cref="Missed"/>: some events after it were
/// no longer kept.</summary>
public sealed record EventPage(IReadOnlyList<ControlEvent> Events, long LastSeq, bool Missed);

/// <summary>The most recent events, kept in memory for agents to read with a wait (long poll).
/// Safe to append from any thread.</summary>
public sealed class ControlEventLog(int capacity = ControlEventLog.DefaultCapacity, TimeProvider? time = null)
{
    public const int DefaultCapacity = 2000;
    public const int MaxWaitMs = 30000;
    public const int MaxPage = 500;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Queue<ControlEvent> _events = new();
    private readonly object _lock = new();
    private long _lastSeq;
    private TaskCompletionSource _changed = NewSignal();

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public long LastSeq { get { lock (_lock) return _lastSeq; } }

    public ControlEvent Append(string type, object? data = null)
    {
        TaskCompletionSource signal;
        ControlEvent e;
        lock (_lock)
        {
            e = new ControlEvent(++_lastSeq, _time.GetUtcNow(), type, data);
            _events.Enqueue(e);
            while (_events.Count > capacity) _events.Dequeue();
            signal = _changed;
            _changed = NewSignal();
        }
        signal.TrySetResult();
        return e;
    }

    /// <summary>Events after <paramref name="afterSeq"/> (at most <paramref name="max"/>). With none yet,
    /// waits up to <paramref name="waitMs"/> (capped at <see cref="MaxWaitMs"/>) for the next one.</summary>
    public async Task<EventPage> ReadAsync(long afterSeq, int waitMs, int max, CancellationToken ct)
    {
        max = Math.Clamp(max, 1, MaxPage);
        var deadline = TimeSpan.FromMilliseconds(Math.Clamp(waitMs, 0, MaxWaitMs));
        var start = _time.GetTimestamp();
        while (true)
        {
            Task signal;
            lock (_lock)
            {
                var first = _events.Count > 0 ? _events.Peek().Seq : _lastSeq + 1;
                var missed = afterSeq < first - 1 && _lastSeq > 0 && afterSeq < _lastSeq;
                var page = _events.Where(e => e.Seq > afterSeq).Take(max).ToList();
                if (page.Count > 0 || missed) return new EventPage(page, _lastSeq, missed);
                signal = _changed.Task;
            }
            var left = deadline - _time.GetElapsedTime(start);
            if (left <= TimeSpan.Zero) return new EventPage([], LastSeq, false);
            var delay = Task.Delay(left, _time, ct);
            await Task.WhenAny(signal, delay).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
    }
}
