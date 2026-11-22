using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.History;

namespace PersonalAssistant.VoiceChat.Core.Face;

/// <summary>What the face shows at one moment of the heard audio.</summary>
/// <param name="AssistantRecent">The assistant's voice (or a replayed answer) was playing within the last
/// <see cref="MouthTrack.AssistantHoldS"/> s, so pauses between sentences still count as speaking.</param>
/// <param name="UserAudio">The user's own recorded question is being replayed (the lips stay still).</param>
public readonly record struct MouthSnapshot(Viseme Shape, float Openness, bool AssistantRecent, bool UserAudio)
{
    public static readonly MouthSnapshot Silent = new(Viseme.Closed, 0, false, false);
}

/// <summary>The mixer's tap for the face: runs <see cref="VisemeAnalyzer"/> over what the mixer renders and keeps
/// the last few seconds of mouth frames with their position on the mixer's clock, so the UI can ask what the mouth
/// looked like at the moment being heard. Replayed questions (<see cref="ReplayPlayer.QuestionMessagePrefix"/>) give
/// closed-mouth frames flagged as the user's audio. Thread-safe; writes are short and allocation-free (the mixer
/// already takes a lock for every block it renders).</summary>
public sealed class MouthTrack : IMixerTap
{
    public const int Capacity = 512;            // about 5 s of 10 ms frames
    public const double StaleS = 0.06;          // no newer frame than this: the mouth is closed
    public const double AssistantHoldS = 0.5;   // pauses between sentences stay "speaking"

    private struct Slot
    {
        public long Start, End;
        public Viseme Shape;
        public float Openness;
        public bool Assistant, User;
    }

    private readonly object _lock = new();
    private readonly Slot[] _ring = new Slot[Capacity];
    private readonly VisemeFrame[] _scratch = new VisemeFrame[64];
    private int _next;     // next slot to write
    private int _count;    // slots written, up to Capacity
    private VisemeAnalyzer? _analyzer;

    public void OnBlock(long startClock, ReadOnlySpan<float> samples, int sampleRate, string? messageId, bool hasEntry)
    {
        if (samples.IsEmpty) return;
        var user = hasEntry && messageId is not null && messageId.StartsWith(ReplayPlayer.QuestionMessagePrefix, StringComparison.Ordinal);
        var assistant = hasEntry && !user;
        lock (_lock)
        {
            if (_analyzer is null || _analyzer.SampleRate != sampleRate) _analyzer = new VisemeAnalyzer(sampleRate);
            if (user)
            {
                // The user's own voice: the face listens, the lips stay still.
                _analyzer.Reset();
                Write(startClock, startClock + samples.Length, Viseme.Closed, 0, assistant: false, user: true);
                return;
            }
            var offset = 0;
            var frameStart = startClock;
            while (offset < samples.Length)
            {
                var n = _analyzer.Process(samples[offset..], _scratch, out var consumed);
                for (var k = 0; k < n; k++)
                {
                    var f = _scratch[k];
                    var end = startClock + offset + f.EndOffset;
                    Write(frameStart, end, f.Shape, f.Openness, assistant, user: false);
                    frameStart = end;
                }
                offset += consumed;
            }
        }
    }

    /// <summary>Forgets every frame (the mixer started a new timeline).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _next = _count = 0;
            _analyzer = null;
        }
    }

    // Called under _lock.
    private void Write(long start, long end, Viseme shape, float openness, bool assistant, bool user)
    {
        _ring[_next] = new Slot { Start = start, End = end, Shape = shape, Openness = openness, Assistant = assistant, User = user };
        _next = (_next + 1) % Capacity;
        if (_count < Capacity) _count++;
    }

    /// <summary>What was being heard at <paramref name="heardClock"/> (the mixer's clock minus the output latency).
    /// A mouth with no frame newer than <see cref="StaleS"/> is closed.</summary>
    public MouthSnapshot Read(long heardClock, int sampleRate)
    {
        lock (_lock)
        {
            var staleSamples = (long)(StaleS * sampleRate);
            var holdSamples = (long)(AssistantHoldS * sampleRate);
            var shape = Viseme.Closed;
            var openness = 0f;
            var user = false;
            var found = false;
            var assistantRecent = false;
            for (var back = 0; back < _count; back++)
            {
                var s = _ring[((_next - 1 - back) % Capacity + Capacity) % Capacity];
                if (s.Start > heardClock) continue; // not heard yet
                if (!found)
                {
                    found = true;
                    if (heardClock - s.End > staleSamples) return MouthSnapshot.Silent;
                    shape = s.Shape;
                    openness = s.Openness;
                    user = s.User;
                }
                if (heardClock - s.End > holdSamples) break;
                if (s.Assistant)
                {
                    assistantRecent = true;
                    break;
                }
            }
            return found ? new MouthSnapshot(shape, openness, assistantRecent, user) : MouthSnapshot.Silent;
        }
    }
}
