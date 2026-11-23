## 1. Voice detection

- [x] 1.1 Count each recording's time at a voice's level (preroll included) in `VoiceActivityDetector`; drop it as too quiet under 200 ms; require it for `SpeechConfirmed`
- [x] 1.2 `VAD_MIN_VOICE_DB` setting (default -36, from -90 to 0) passed to the detector
- [x] 1.3 Log `vad: too quiet, dropped` and report `speech_dropped` with `reason`; describe it in `ControlTools`
- [x] 1.4 Core tests: faint sound dropped, click in a faint sound, short word sent, lowered level, no barge-in confirmation, setting parsing
- [x] 1.5 Check on the user's 22 saved recordings: 12 invented dropped, 10 real sent
- [x] 1.6 README and `.env.example`
