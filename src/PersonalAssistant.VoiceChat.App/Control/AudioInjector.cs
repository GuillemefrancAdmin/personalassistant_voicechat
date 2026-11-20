using System.Diagnostics;

namespace PersonalAssistant.VoiceChat.App.Control;

/// <summary>Hands prepared microphone-sized frames to a sink at real-time pace, as the microphone would.</summary>
internal static class AudioInjector
{
    public static async Task PlayAsync(IReadOnlyList<float[]> frames, int sampleRate, Action<float[]> sink, CancellationToken ct = default)
    {
        if (frames.Count == 0) return;
        var frameDuration = TimeSpan.FromSeconds(frames[0].Length / (double)sampleRate);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < frames.Count; i++)
        {
            // Frame i is due when the microphone would have delivered it (timer jitter only shifts
            // delivery; the detector counts samples, not wall time).
            var wait = frameDuration * (i + 1) - clock.Elapsed;
            if (wait > TimeSpan.FromMilliseconds(1)) await Task.Delay(wait, ct).ConfigureAwait(false);
            sink(frames[i]);
        }
    }
}
