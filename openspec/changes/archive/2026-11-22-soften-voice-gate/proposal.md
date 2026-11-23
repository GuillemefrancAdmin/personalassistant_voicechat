## Why

The hands-free voice gate added in `drop-faint-recordings` (200 ms at -36 dBFS or louder) dropped all of the user's real speech on a quieter evening. The voice came in about 10 dB lower than on the evening the gate was measured: peaks of -32 to -38 dB, with 85 and 171 ms at -36 dB. Nothing was transcribed and the window gave no sign of why.

## What Changes

- The default gate becomes 250 ms at -42 dBFS or louder (`VAD_MIN_VOICE_DB=-42`), 6 dB more forgiving. On the 22 saved recordings, the invented ones reach at most 192 ms at -42 dB and the real ones at least 448 ms, « Oui » included. All 12 invented ones are still dropped and all 10 real ones sent.
- A recording dropped as too quiet is saved as `last-dropped.wav`, next to `last-recording.wav`, and its log line gives its length, RMS and peak. The next tuning can then use real audio.

## Capabilities

### New Capabilities

### Modified Capabilities
- `voice-capture`: the "Faint recordings dropped" requirement now uses 250 ms at -42 dBFS, and the dropped recording is kept for diagnosis.

## Impact

`VoiceActivityDetector` (constants, frames kept on a too-quiet drop), `AppSettings` (default), `MainViewModel` and `AppLog` (`last-dropped.wav`), Core tests, README and `.env.example`.
