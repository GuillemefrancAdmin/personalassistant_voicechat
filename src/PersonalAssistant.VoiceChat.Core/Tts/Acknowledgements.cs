using System.Diagnostics;

namespace PersonalAssistant.VoiceChat.Core.Tts;

/// <summary>The short spoken reactions (« Mm. », « Alors… ») played the moment a hands-free question is submitted, to
/// fill the silence before the answer's first word. They are synthesized ahead of time with the selected voice and kept
/// in memory, so playing one costs nothing. A phrase never plays twice in a row.</summary>
public sealed class Acknowledgements(ISpeechSynthesizer synth, Func<int, int>? random = null)
{
    /// <summary>Short French reactions with no content: nothing in them can be wrong about the question. They are
    /// chosen for how little sound they make in the voice (measured with OmniVoice, 2026-11-28: « Bien. » 0.4 s, « Oui. »
    /// 0.6 s, « Mm. » and « Hm. » 0.7 s, « D'accord. » 0.7 s; « Voyons. » took a full second): the answer's chunks wait
    /// for the clip, and the gap it fills before the answer is only about 0.6 s long.</summary>
    public static readonly IReadOnlyList<string> Phrases = ["Mm.", "Oui.", "Bien.", "D'accord.", "Hm."];

    private readonly Func<int, int> _random = random ?? Random.Shared.Next;
    private readonly object _lock = new();
    private readonly Dictionary<string, Dictionary<string, float[]>> _clips = [];
    private CancellationTokenSource? _preparing;
    private string? _last;

    private static string Key(string? voice) => voice ?? "";

    /// <summary>Synthesizes every phrase with <paramref name="voice"/> and keeps what succeeds (a failed phrase is left
    /// out, errors are ignored). Clips are usable as they arrive. A newer call, for another voice, stops the one running;
    /// a voice already prepared is not made again.</summary>
    public async Task PrepareAsync(string? voice)
    {
        var key = Key(voice);
        CancellationTokenSource cts;
        lock (_lock)
        {
            if (_clips.TryGetValue(key, out var existing) && existing.Count == Phrases.Count) return;
            _preparing?.Cancel();
            cts = _preparing = new CancellationTokenSource();
        }
        var made = new Dictionary<string, float[]>();
        foreach (var phrase in Phrases)
        {
            if (cts.IsCancellationRequested) return;
            try
            {
                var samples = await synth.SynthesizeAsync(phrase, voice, cts.Token).ConfigureAwait(false);
                if (samples.Length > 0) made[phrase] = samples;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Trace.WriteLine($"[acknowledgement] \"{phrase}\" not made: {e.Message}");
            }
            lock (_lock)
            {
                if (cts.IsCancellationRequested) return;
                _clips[key] = new Dictionary<string, float[]>(made);
            }
        }
    }

    /// <summary>Whether at least one clip is ready for <paramref name="voice"/>.</summary>
    public bool IsReady(string? voice)
    {
        lock (_lock) return _clips.TryGetValue(Key(voice), out var clips) && clips.Count > 0;
    }

    /// <summary>The next reaction for <paramref name="voice"/>, picked at random but never the one played last; null when
    /// none is ready (or the only one ready was just played).</summary>
    public (string Phrase, float[] Samples)? Next(string? voice)
    {
        lock (_lock)
        {
            if (!_clips.TryGetValue(Key(voice), out var clips)) return null;
            var options = clips.Where(c => c.Key != _last).ToList();
            if (options.Count == 0) return null;
            var pick = options[_random(options.Count)];
            _last = pick.Key;
            return (pick.Key, pick.Value);
        }
    }

    /// <summary>Forgets every clip and stops the preparation in progress.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _preparing?.Cancel();
            _clips.Clear();
            _last = null;
        }
    }
}
