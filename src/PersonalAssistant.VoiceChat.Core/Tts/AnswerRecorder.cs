using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tts;

/// <summary>Keeps each answer's voice as it was scheduled (<see cref="SpeechQueue.ChunkScheduled"/>):
/// the chunks of one message in order, each followed by its pause, at Voice Studio's rate. Only
/// scheduled chunks are kept, so a stopped answer keeps what was synthesised up to the stop.
/// Thread-safe: chunks arrive on the speech queue's threads.</summary>
public sealed class AnswerRecorder
{
    public const int SampleRate = VoiceStudioClient.PcmSampleRate;

    private readonly object _lock = new();
    private readonly Dictionary<string, (List<float> Samples, int LastPause)> _messages = [];

    /// <summary>Adds a scheduled chunk of <paramref name="messageId"/> and the pause after it.</summary>
    public void Add(string messageId, float[] samples, double pauseS)
    {
        // The same loudness and trimmed edges as what was heard.
        var prepared = AudioDsp.PrepareChunk(samples, SampleRate);
        lock (_lock)
        {
            var all = _messages.TryGetValue(messageId, out var m) ? m.Samples : [];
            var pause = (int)Math.Round(pauseS * SampleRate);
            all.AddRange(prepared);
            all.AddRange(new float[pause]);
            _messages[messageId] = (all, pause);
        }
    }

    /// <summary>True when chunks of the message were kept.</summary>
    public bool Has(string messageId)
    {
        lock (_lock) return _messages.ContainsKey(messageId);
    }

    /// <summary>The message's voice as a 24 kHz mono 16-bit WAV (the last pause dropped), and forgets it;
    /// null when nothing of it was scheduled.</summary>
    public byte[]? Finish(string messageId)
    {
        float[] samples;
        lock (_lock)
        {
            if (!_messages.Remove(messageId, out var m)) return null;
            samples = [.. m.Samples.Take(m.Samples.Count - m.LastPause)];
        }
        return samples.Length == 0 ? null : WavEncoder.Encode16BitMono(samples, SampleRate);
    }

    /// <summary>Forgets a message without producing audio.</summary>
    public void Discard(string messageId)
    {
        lock (_lock) _messages.Remove(messageId);
    }
}
