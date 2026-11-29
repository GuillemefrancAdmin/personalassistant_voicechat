namespace PersonalAssistant.VoiceChat.Core.Audio;

public enum VadEvent { None, SpeechStarted, SpeechEnded, SpeechDropped, PauseStarted }

/// <summary>Result of one frame. For <see cref="VadEvent.SpeechEnded"/>, <see cref="Frames"/>
/// holds the recording (preroll included) and <see cref="SilenceMs"/> the trailing pause. For
/// <see cref="VadEvent.SpeechDropped"/>, <see cref="TooQuiet"/> tells a recording that never reached
/// a voice's level from a burst too short; both give their <see cref="Frames"/> (diagnosis, and a short burst may
/// still be a one-word command); <see cref="VoiceMs"/> is its time at a voice's level. For
/// <see cref="VadEvent.PauseStarted"/>, <see cref="Frames"/> is the recording so far and <see cref="PauseSerial"/>
/// numbers the pause; <see cref="VadEvent.SpeechEnded"/> carries the number of the pause that ended it.</summary>
public readonly record struct VadResult(VadEvent Event, IReadOnlyList<float[]>? Frames = null, double SilenceMs = 0,
    bool TooQuiet = false, double VoiceMs = 0, int PauseSerial = 0);

/// <summary>Hands-free voice activity detection (port of the web UI's state machine). The
/// microphone level is compared with a background noise floor tracked on every frame; speech
/// starts after <see cref="StartMs"/> of loud signal and ends after <see cref="EndSilenceMs"/>
/// of quiet. Create one detector per listening session: the first <see cref="WarmupMs"/> only
/// learn the room. Levels are in dBFS.</summary>
public sealed class VoiceActivityDetector
{
    public const double MinStartDb = -50; // never trigger below this level
    public const double StartAboveFloorDb = 12; // speech = this much above the background noise
    public const double EndAboveFloorDb = 6; // lower threshold to end speech (hysteresis)
    public const double EchoExtraDb = 10; // stricter while the assistant talks (speaker echo)
    public const double StartMs = 200; // loud for this long = speech has started
    public const double EndSilenceMs = 900; // quiet for this long = the question is over
    // A sentence-final ending (the voice's level falls away before the pause, unlike a stop mid-phrase that
    // holds its level) is recognised by the smoothed level at the last voiced frame sitting this far below
    // the speech's own peak. Core has no transcript yet at that point, so this prosody proxy stands in for
    // « the recording ends at sentence punctuation » (design D2).
    public const double FallingEndDb = 8;
    public const double MinSpeechMs = 500; // shorter bursts (a cough, a click) are dropped
    public const double MaxSpeechMs = 30000;
    public const double PrerollMs = 400; // audio kept from just before speech was detected
    // A pause is not broken by a blip shorter than this (a breath or click on a close-talk
    // headset mic): only sound that lasts resets the end-of-speech timer.
    public const double ResumeMs = 100;
    public const double WarmupMs = 500; // learn the background noise before detecting speech
    // The floor moves this share of the gap per frame toward a quieter frame (~0.3 s at 1,024
    // samples), so it sits at the noise's average rather than its dips...
    public const double FloorFallRate = 0.15;
    // ...and rises at most this fast when everything stays louder (a fan, the mic's automatic
    // gain), never during speech, so a loud room cannot pass for endless speech.
    public const double FloorRiseDbPerS = 4;
    public const double FloorMinDb = -90; // digital silence (mic warming up) does not pin the floor
    public const double EndBelowSpeechDb = 20; // also "quiet": this far below the speech's own peak
    // A recording must spend this long at a voice's level (frames at or above the minimum voice level)
    // to be sent. Faint sounds that only rise above a gated headset's digital silence (a breath, a
    // click, a distant noise) start detection, and Gemma then makes up a sentence for them (« Le temps
    // est magnifique aujourd'hui. »). Measured on such a headset: real phrases, « Oui » included, had
    // 448 ms or more at -42 dB or louder; the invented ones 192 ms at most. (A first gate at -36 dB dropped the
    // same user's voice on a quieter evening: about 10 dB lower, peaks of -32 to -38 dB.)
    public const double MinVoiceMs = 250;
    public const double DefaultMinVoiceDb = -42;

    /// <summary>Level a frame must reach to count as voice (dBFS), see <see cref="MinVoiceMs"/>.
    /// Lower it for a microphone without gain control where a voice stays faint.</summary>
    public double MinVoiceDb { get; }

    public VoiceActivityDetector(double minVoiceDb = DefaultMinVoiceDb) => MinVoiceDb = minVoiceDb;

    /// <summary>Pause (ms) that ends speech after a falling, sentence-like ending. Today's value by default;
    /// « Réactivité » Rapide sets it lower. May change while listening: it applies from the next pause.</summary>
    public double ShortPauseMs { get; set; } = EndSilenceMs;

    /// <summary>Pause (ms) that ends speech after an ending that held its level (a stop mid-phrase).</summary>
    public double LongPauseMs { get; set; } = EndSilenceMs;

    /// <summary>A pause this long (ms) raises <see cref="VadEvent.PauseStarted"/> once, so the recording so far can be
    /// transcribed while the pause runs. 0 (the default) = never.</summary>
    public double EarlyTranscriptAfterMs { get; set; }

    /// <summary>The longest a pause is held past its required length while the transcript of the recording is awaited
    /// (<see cref="HoldPause"/>): a transcript that never comes must not stop the turn from ending.</summary>
    public const double MaxHoldMs = 500;

    private readonly object _pauseLock = new();
    private double _pauseOverrideMs = double.NaN; // set from outside for the current pause
    private int _pauseSerial; // numbers the pauses that raised PauseStarted
    private int _holdSerial; // the pause whose transcript is awaited (0 = none)

    /// <summary>The pause in force for the current silence: what <see cref="TrySetPauseOverride"/> set for it, else
    /// <see cref="ShortPauseMs"/> after a falling ending, <see cref="LongPauseMs"/> otherwise.</summary>
    public double RequiredPauseMs
    {
        get
        {
            lock (_pauseLock) if (!double.IsNaN(_pauseOverrideMs)) return _pauseOverrideMs;
            return _fallingEnd ? Math.Min(ShortPauseMs, LongPauseMs) : LongPauseMs;
        }
    }

    /// <summary>Sets the pause for the pause numbered <paramref name="serial"/> (from its
    /// <see cref="VadEvent.PauseStarted"/>) when it is still the current one: a transcript that arrives after the
    /// speech resumed must not change the next pause. The override goes away when speech resumes. Safe to call from
    /// another thread than the one feeding frames.</summary>
    public bool TrySetPauseOverride(int serial, double ms)
    {
        lock (_pauseLock)
        {
            if (serial != _pauseSerial || !InSpeech || _silenceMs <= 0) return false;
            _pauseOverrideMs = ms;
            return true;
        }
    }

    /// <summary>Asks the pause numbered <paramref name="serial"/> not to end the turn until
    /// <see cref="ReleasePause"/> is called (for at most <see cref="MaxHoldMs"/> past its required length): the
    /// transcript that can still extend it is on its way, and the question needs it anyway. False when that is not the
    /// current pause.</summary>
    public bool HoldPause(int serial)
    {
        lock (_pauseLock)
        {
            if (serial != _pauseSerial || !InSpeech || _silenceMs <= 0) return false;
            _holdSerial = serial;
            return true;
        }
    }

    /// <summary>Ends the hold of <see cref="HoldPause"/> (the transcript arrived, failed or was dropped).</summary>
    public void ReleasePause(int serial)
    {
        lock (_pauseLock) if (_holdSerial == serial) _holdSerial = 0;
    }

    private bool PauseHeld
    {
        get { lock (_pauseLock) return _holdSerial != 0; }
    }

    private void ClearPauseOverride()
    {
        lock (_pauseLock)
        {
            _pauseOverrideMs = double.NaN;
            _holdSerial = 0;
        }
    }

    private double? _floorDb; // background noise level, set from the first frame
    private double _warmupMs;
    private double _levelDb = FloorMinDb; // short-term smoothed level
    private double _speechPeakDb = FloorMinDb; // loudest smoothed level of the speech in progress
    private readonly LinkedList<float[]> _preroll = new();
    private double _prerollMs;
    private List<float[]> _frames = [];
    private double _loudMs, _startGapMs, _speechMs, _silenceMs, _resumeMs;
    private double _voiceMs; // time of the recording in progress at a voice's level
    private double _lastVoicedDb = FloorMinDb; // smoothed level at the last frame above the end threshold
    private bool _fallingEnd; // the current pause follows a falling level
    private bool _pauseSignaled; // PauseStarted was raised for the current pause

    public bool InSpeech { get; private set; }

    private volatile bool _endRequested;

    /// <summary>Ends the speech in progress at the next frame, as if its pause were over (the « Envoyer » button: the
    /// user is done and does not want to wait for the pause). The usual rules still apply: a burst too short or too
    /// quiet is dropped. Safe to call from another thread than the one feeding frames; nothing happens outside speech.</summary>
    public void RequestEnd()
    {
        if (InSpeech) _endRequested = true;
    }

    /// <summary>Length of the current pause while in speech (ms).</summary>
    public double SilenceMs => _silenceMs;

    /// <summary>True once the speech in progress has enough voiced time that it will not be
    /// dropped (the same <see cref="MinSpeechMs"/> and <see cref="MinVoiceMs"/> rules as at the end).
    /// Used to interrupt the assistant only for real speech, not for a knock or a breath.</summary>
    public bool SpeechConfirmed => InSpeech && _speechMs - _silenceMs >= MinSpeechMs && _voiceMs >= MinVoiceMs;

    /// <summary>Current noise floor estimate (dBFS), for the UI meter.</summary>
    public double FloorDb => _floorDb ?? FloorMinDb;

    /// <summary>Short-term smoothed input level (dBFS), for the UI meter.</summary>
    public double CurrentLevelDb => _levelDb;

    /// <summary>Threshold in force for the last frame (dBFS): the start threshold while
    /// waiting, the pause threshold during speech. For the UI meter.</summary>
    public double ThresholdDb { get; private set; } = MinStartDb;

    public static double LevelDb(ReadOnlySpan<float> frame)
    {
        double sum = 0;
        foreach (var v in frame) sum += v * v;
        return 10 * Math.Log10(sum / Math.Max(frame.Length, 1) + 1e-12);
    }

    /// <param name="echoThresholdDb">While the assistant speaks: the level its own voice is expected to reach the
    /// microphone, plus a margin (<see cref="EchoEstimator.ThresholdDb"/>). Speech must start above it as well as above
    /// the usual threshold; null = no echo estimate.</param>
    public VadResult Process(ReadOnlySpan<float> frame, int sampleRate, bool assistantSpeaking, double? echoThresholdDb = null)
    {
        if (frame.Length == 0) return default;
        var data = frame.ToArray();
        var frameMs = data.Length * 1000.0 / sampleRate;
        var db = LevelDb(data);
        _levelDb = _levelDb * 0.6 + db * 0.4;

        var fDb = Math.Max(db, FloorMinDb);
        if (_floorDb is not { } floor) _floorDb = fDb;
        else if (fDb < floor) _floorDb = floor + (fDb - floor) * FloorFallRate;
        else if (!InSpeech) _floorDb = floor + Math.Min(fDb - floor, FloorRiseDbPerS * frameMs / 1000);
        var floorDb = _floorDb.Value;

        // While the assistant talks, the margin above the noise floor grows by EchoExtraDb (speaker
        // echo raises the level relative to the room). The absolute minimum does not: in a quiet
        // room with headphones, -50 + 10 dB was above a normal voice on a raw (no gain control)
        // microphone, so the user could not interrupt.
        var startThreshold = Math.Max(MinStartDb, floorDb + StartAboveFloorDb + (assistantSpeaking ? EchoExtraDb : 0));
        // A loud speaker returns more than the fixed margin allows for: while the assistant speaks, also stay above
        // the echo its own output predicts (learned by EchoEstimator).
        if (assistantSpeaking && echoThresholdDb is { } echo) startThreshold = Math.Max(startThreshold, echo);
        // Quiet = near the noise floor, or far below the speaker's own level (catches a
        // misjudged floor). Outside speech the peak term is -110 dB: no effect.
        var endThreshold = Math.Max(Math.Max(MinStartDb, floorDb + EndAboveFloorDb), _speechPeakDb - EndBelowSpeechDb);
        ThresholdDb = InSpeech ? endThreshold : startThreshold;

        if (!InSpeech)
        {
            _preroll.AddLast(data);
            _prerollMs += frameMs;
            while (_prerollMs > PrerollMs && _preroll.Count > 1)
            {
                _prerollMs -= _preroll.First!.Value.Length * 1000.0 / sampleRate;
                _preroll.RemoveFirst();
            }
            if (_warmupMs < WarmupMs)
            {
                _warmupMs += frameMs; // still learning the room
                return default;
            }
            // Loud time adds up across the short dips between syllables: only a quiet stretch of
            // ResumeMs or more starts the count again. Without this, a dip of one frame (21 ms)
            // reset it, and with the higher threshold while the assistant speaks, speech that
            // was well above it never stayed above for 200 ms in a row (no barge-in).
            if (db > startThreshold)
            {
                _loudMs += frameMs;
                _startGapMs = 0;
            }
            else if (_loudMs > 0 && (_startGapMs += frameMs) >= ResumeMs)
            {
                _loudMs = 0;
                _startGapMs = 0;
            }
            if (_loudMs >= StartMs)
            {
                InSpeech = true;
                _frames = [.. _preroll];
                _speechMs = _prerollMs;
                _voiceMs = 0;
                foreach (var f in _preroll)
                    if (LevelDb(f) >= MinVoiceDb) _voiceMs += f.Length * 1000.0 / sampleRate;
                _silenceMs = 0;
                _resumeMs = 0;
                _preroll.Clear();
                _prerollMs = 0;
                _loudMs = 0;
                _startGapMs = 0;
                _speechPeakDb = _levelDb;
                _lastVoicedDb = _levelDb;
                _fallingEnd = false;
                _pauseSignaled = false;
                _endRequested = false;
                ClearPauseOverride();
                return new VadResult(VadEvent.SpeechStarted);
            }
            return default;
        }

        _frames.Add(data);
        _speechMs += frameMs;
        if (db >= MinVoiceDb) _voiceMs += frameMs;
        _speechPeakDb = Math.Max(_speechPeakDb, _levelDb);
        if (db < endThreshold)
        {
            _resumeMs = 0;
            if (_silenceMs == 0) _fallingEnd = _lastVoicedDb <= _speechPeakDb - FallingEndDb;
            _silenceMs += frameMs;
        }
        else
        {
            _lastVoicedDb = _levelDb;
            // Speech resumes only once the sound lasts; a short blip keeps the pause running.
            _resumeMs += frameMs;
            if (_resumeMs >= ResumeMs)
            {
                if (_silenceMs > 0) ClearPauseOverride(); // speech resumed: the next pause starts afresh
                _silenceMs = 0;
                _pauseSignaled = false;
            }
            else if (_silenceMs > 0) _silenceMs += frameMs;
        }
        var required = RequiredPauseMs;
        if (_endRequested || (_silenceMs >= required && !(PauseHeld && _silenceMs < required + MaxHoldMs)) || _speechMs >= MaxSpeechMs)
        {
            InSpeech = false;
            _endRequested = false;
            _speechPeakDb = FloorMinDb;
            var frames = _frames;
            _frames = [];
            var spokenMs = _speechMs - _silenceMs;
            // A short burst keeps its frames: a one-word command (« stop ») can be that short.
            if (spokenMs < MinSpeechMs) return new VadResult(VadEvent.SpeechDropped, frames, _silenceMs, VoiceMs: _voiceMs);
            return _voiceMs >= MinVoiceMs
                ? new VadResult(VadEvent.SpeechEnded, frames, _silenceMs, VoiceMs: _voiceMs, PauseSerial: PauseSerialNow())
                : new VadResult(VadEvent.SpeechDropped, frames, TooQuiet: true, VoiceMs: _voiceMs); // kept for diagnosis
        }
        if (EarlyTranscriptAfterMs > 0 && !_pauseSignaled && _silenceMs >= EarlyTranscriptAfterMs && _speechMs - _silenceMs >= MinSpeechMs)
        {
            // The pause is under way and the recording is long enough to be sent: let the caller transcribe it now.
            _pauseSignaled = true;
            int serial;
            lock (_pauseLock) serial = ++_pauseSerial;
            return new VadResult(VadEvent.PauseStarted, [.. _frames], _silenceMs, VoiceMs: _voiceMs, PauseSerial: serial);
        }
        return default;
    }

    private int PauseSerialNow()
    {
        lock (_pauseLock) return _pauseSignaled ? _pauseSerial : 0;
    }

    /// <summary>Forgets any speech in progress and the preroll (keeps the noise floor and
    /// the finished warm-up).</summary>
    public void Reset()
    {
        InSpeech = false;
        _pauseSignaled = false;
        _endRequested = false;
        ClearPauseOverride();
        _preroll.Clear();
        _prerollMs = 0;
        _frames = [];
        _speechPeakDb = FloorMinDb;
        _loudMs = _startGapMs = _speechMs = _silenceMs = _resumeMs = _voiceMs = 0;
        _lastVoicedDb = FloorMinDb;
        _fallingEnd = false;
    }
}
