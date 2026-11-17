namespace Gemma4Transcribe.Core.Audio;

public enum VadEvent { None, SpeechStarted, SpeechEnded, SpeechDropped }

/// <summary>Result of one frame. For <see cref="VadEvent.SpeechEnded"/>, <see cref="Frames"/>
/// holds the recording (preroll included) and <see cref="SilenceMs"/> the trailing pause.</summary>
public readonly record struct VadResult(VadEvent Event, IReadOnlyList<float[]>? Frames = null, double SilenceMs = 0);

/// <summary>Hands-free voice activity detection (port of the web UI's state machine). The
/// microphone level is compared with a tracked background noise floor; speech starts after
/// <see cref="StartMs"/> of loud signal and ends after <see cref="EndSilenceMs"/> of quiet.
/// Levels are in dBFS.</summary>
public sealed class VoiceActivityDetector
{
    public const double MinStartDb = -50; // never trigger below this level
    public const double StartAboveFloorDb = 12; // speech = this much above the background noise
    public const double EndAboveFloorDb = 6; // lower threshold to end speech (hysteresis)
    public const double EchoExtraDb = 10; // stricter while the assistant talks (speaker echo)
    public const double StartMs = 200; // loud for this long = speech has started
    public const double EndSilenceMs = 900; // quiet for this long = the question is over
    public const double MinSpeechMs = 500; // shorter bursts (a cough, a click) are dropped
    public const double MaxSpeechMs = 30000;
    public const double PrerollMs = 400; // audio kept from just before speech was detected
    // A pause is not broken by a blip shorter than this (a breath or click on a close-talk
    // headset mic): only sound that lasts resets the end-of-speech timer.
    public const double ResumeMs = 100;

    private double _floorDb = -60; // background noise level, tracked while nobody speaks
    private readonly LinkedList<float[]> _preroll = new();
    private double _prerollMs;
    private List<float[]> _frames = [];
    private double _loudMs, _speechMs, _silenceMs, _resumeMs;

    public bool InSpeech { get; private set; }

    /// <summary>Length of the current pause while in speech (ms).</summary>
    public double SilenceMs => _silenceMs;

    /// <summary>Current noise floor estimate (dBFS).</summary>
    public double FloorDb => _floorDb;

    public static double LevelDb(ReadOnlySpan<float> frame)
    {
        double sum = 0;
        foreach (var v in frame) sum += v * v;
        return 10 * Math.Log10(sum / Math.Max(frame.Length, 1) + 1e-12);
    }

    public VadResult Process(ReadOnlySpan<float> frame, int sampleRate, bool assistantSpeaking)
    {
        if (frame.Length == 0) return default;
        var data = frame.ToArray();
        var frameMs = data.Length * 1000.0 / sampleRate;
        var db = LevelDb(data);

        if (!InSpeech)
        {
            _preroll.AddLast(data);
            _prerollMs += frameMs;
            while (_prerollMs > PrerollMs && _preroll.Count > 1)
            {
                _prerollMs -= _preroll.First!.Value.Length * 1000.0 / sampleRate;
                _preroll.RemoveFirst();
            }
            var threshold = Math.Max(MinStartDb, _floorDb + StartAboveFloorDb) + (assistantSpeaking ? EchoExtraDb : 0);
            if (db > threshold)
            {
                _loudMs += frameMs;
            }
            else
            {
                _loudMs = 0;
                // Follow the noise floor: quickly down, slowly up.
                _floorDb = db < _floorDb ? db : _floorDb * 0.98 + db * 0.02;
            }
            if (_loudMs >= StartMs)
            {
                InSpeech = true;
                _frames = [.. _preroll];
                _speechMs = _prerollMs;
                _silenceMs = 0;
                _resumeMs = 0;
                _preroll.Clear();
                _prerollMs = 0;
                _loudMs = 0;
                return new VadResult(VadEvent.SpeechStarted);
            }
            return default;
        }

        _frames.Add(data);
        _speechMs += frameMs;
        if (db < Math.Max(MinStartDb, _floorDb + EndAboveFloorDb))
        {
            _resumeMs = 0;
            _silenceMs += frameMs;
        }
        else
        {
            // Speech resumes only once the sound lasts; a short blip keeps the pause running.
            _resumeMs += frameMs;
            if (_resumeMs >= ResumeMs) _silenceMs = 0;
            else if (_silenceMs > 0) _silenceMs += frameMs;
        }
        if (_silenceMs >= EndSilenceMs || _speechMs >= MaxSpeechMs)
        {
            InSpeech = false;
            var frames = _frames;
            _frames = [];
            var spokenMs = _speechMs - _silenceMs;
            return spokenMs >= MinSpeechMs
                ? new VadResult(VadEvent.SpeechEnded, frames, _silenceMs)
                : new VadResult(VadEvent.SpeechDropped);
        }
        return default;
    }

    /// <summary>Forgets any speech in progress and the preroll (keeps the noise floor).</summary>
    public void Reset()
    {
        InSpeech = false;
        _preroll.Clear();
        _prerollMs = 0;
        _frames = [];
        _loudMs = _speechMs = _silenceMs = _resumeMs = 0;
    }
}
