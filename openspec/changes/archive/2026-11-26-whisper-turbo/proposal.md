## Why

Whisper large-v3 took 1.9 s per spoken question on the RTX 5060 Ti (Gemma: ~0.2 s), too slow before an answer. Measured on 20 saved spoken French questions: large-v3-turbo in int8 takes 0.59 s with nearly the same accuracy (it even got « Saguenay » right where float16 turbo did not); medium took 1.32 s and small 0.64 s with many errors (« Jean-Claire » for Jonquière).

## What Changes

- `WHISPER_MODEL` defaults to `deepdml/faster-whisper-large-v3-turbo-ct2`, and deploy/whisper runs it in `int8_float16` (~1 GB of VRAM). large-v3 stays selectable through `WHISPER_MODEL`.
- The option and the stats say « Whisper » (the model is a setting); the container is named `whisper`.
- « Sous-titrage FR ? », which turbo invents for a faint « Merci », is dropped like the other stock sentences.

## Capabilities

### New Capabilities

### Modified Capabilities
- `speech-transcription`: "Choice of transcriber" names the option « Transcription Whisper », the default model, and the stats label « Whisper ».
- `local-control`: "Transcription option and state" names the option « Transcription Whisper ».

## Impact

`AppSettings.DefaultWhisperModel`, `WhisperText`, `StatsPresenter`, window and tooltip texts, `ControlTools` description, tests, `deploy/whisper` (model, compute type, container name), `warm-up.ps1`, README and `.env.example`.
