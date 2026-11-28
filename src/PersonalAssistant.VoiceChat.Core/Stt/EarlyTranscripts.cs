using PersonalAssistant.VoiceChat.Core.Llm;

namespace PersonalAssistant.VoiceChat.Core.Stt;

/// <summary>Keeps the one early transcription of a hands-free recording: started when a pause begins (numbered by the
/// voice detector), dropped when the speech resumes, and handed to the answer when the pause ends without new speech,
/// so the question does not wait for a transcription that could already have been running.
/// Thread-safe: pauses start on the capture thread, transcripts finish on the thread pool.</summary>
public sealed class EarlyTranscripts
{
    private sealed record Running(int Serial, CancellationTokenSource Cts, Task<CompletionResult> Task);

    private readonly object _lock = new();
    private Running? _current;

    /// <summary>Starts transcribing for the pause numbered <paramref name="serial"/>; the transcription before it, if
    /// any, is cancelled (the speech resumed). The same serial twice is ignored: one transcription per pause.
    /// <paramref name="completed"/> gets the transcript when it finishes, unless it was cancelled or failed;
    /// <paramref name="settled"/> is called when the transcription ends however it ended.</summary>
    public void Start(int serial, Func<CancellationToken, Task<CompletionResult>> transcribe,
        Action<int, CompletionResult>? completed = null, Action<int>? settled = null)
    {
        Running running;
        lock (_lock)
        {
            if (_current?.Serial == serial) return;
            _current?.Cts.Cancel();
            var cts = new CancellationTokenSource();
            running = new Running(serial, cts, transcribe(cts.Token));
            _current = running;
        }
        _ = running.Task.ContinueWith(t =>
        {
            try
            {
                if (t.IsCompletedSuccessfully && !running.Cts.IsCancellationRequested) completed?.Invoke(running.Serial, t.Result);
            }
            finally
            {
                settled?.Invoke(running.Serial);
            }
        }, TaskScheduler.Default);
    }

    /// <summary>The transcription for the pause numbered <paramref name="serial"/> when it is the one that ended the
    /// recording (no speech followed it), as a task that gives its transcript, or, when it fails, the one
    /// <paramref name="fallback"/> makes from the whole recording; null when there is none to use.</summary>
    public Task<CompletionResult>? Take(int serial, Func<Task<CompletionResult>> fallback)
    {
        Running? taken;
        lock (_lock)
        {
            if (_current is not { } c || c.Serial != serial || c.Task.IsCanceled) return null;
            taken = c;
            _current = null;
        }
        return Use(taken.Task, fallback);
    }

    private static async Task<CompletionResult> Use(Task<CompletionResult> early, Func<Task<CompletionResult>> fallback)
    {
        try { return await early.ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { return await fallback().ConfigureAwait(false); }
    }

    /// <summary>Drops the transcription in progress (listening stopped, or the recording was used another way).</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            _current?.Cts.Cancel();
            _current = null;
        }
    }
}
