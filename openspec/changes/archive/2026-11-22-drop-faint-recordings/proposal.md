## Why

Hands-free listening sent faint sounds to Gemma (a breath, a click, a distant noise on a gated headset whose background is digital silence, so anything above -50 dBFS starts detection). Gemma does not return nothing for such audio: it makes up a sentence, always « Le temps est magnifique aujourd'hui. », which then became a question the assistant answered. In one session, 12 of 22 recordings were invented this way.

## What Changes

- A recording SHALL spend at least 200 ms at a voice's level (frames at or above `VAD_MIN_VOICE_DB`, default -36 dBFS) to be sent; otherwise it is dropped as too quiet, like a burst too short.
- A faint sound SHALL NOT confirm a barge-in, so it does not cut the answer being read.
- `VAD_MIN_VOICE_DB` in `.env` (from -90 to 0) for a microphone without gain control where a voice stays faint.
- `app.log` says `vad: too quiet, dropped` with the time at a voice's level; the control event `speech_dropped` carries `reason` (`too_short` or `too_quiet`).
- Tried and rejected: a transcription prompt that lets Gemma answer nothing or `SILENCE`. Gemma still invented sentences for half the phantom recordings, and transcription of real speech got worse (« 1 2 3 », lost accents).

## Capabilities

### New Capabilities

### Modified Capabilities
- `voice-capture`: recordings that never reach a voice's level are dropped and never confirm a barge-in.
- `local-control`: `speech_dropped` tells why.

## Impact

- `Core/Audio/VoiceActivityDetector.cs`, `Core/Configuration/AppSettings.cs`, `App/ViewModels/MainViewModel.cs`, `Control/ControlTools.cs` (event description), README, `.env.example`, Core tests.
- Measured on the user's 22 saved recordings: all 12 invented ones dropped (at most 107 ms above -36 dB), all 10 real ones sent (at least 405 ms, « Oui » included).
