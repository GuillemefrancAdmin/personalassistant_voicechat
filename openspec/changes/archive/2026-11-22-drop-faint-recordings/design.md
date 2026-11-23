## Context

On a gated headset the background is digital silence (about -88 dBFS), so any sound above the -50 dBFS minimum starts speech detection. Gemma E4B returns a made-up sentence for such audio.

## Decisions

- **Gate on time at a voice's level, not on the overall level.** The recording's RMS includes the preroll and the 900 ms pause, so it depends on length; the loudest frame alone lets one click through (an invented recording peaked at -30.7 dB). Time spent at or above -36 dBFS separates the user's recordings cleanly: invented 0–107 ms, real 405–3,392 ms. 200 ms sits between.
- **Configurable level, fixed time.** A microphone without gain control can keep a voice near -45 dBFS (the soft-voice barge-in case); `VAD_MIN_VOICE_DB` lowers the level for it.
- **No prompt fix.** Asking Gemma to output nothing or `SILENCE` for non-speech left half the phantoms and degraded real transcription.

## Risks

- A whispered question on the default level is dropped; `app.log` names the reason and the setting fixes it.
