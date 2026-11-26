## Why

Gemma 4 E4B transcribes every recording today. It is a chat model listening to audio, so it sometimes carries out a spoken request instead of writing it down, invents sentences for faint sounds, and makes plain dictation slower than a dedicated speech model. Whisper large-v3 through faster-whisper is built only for this, keeps punctuation, and runs next to Gemma on GPU 0 (~3.5 GB in float16).

## What Changes

- A new « Transcription Whisper large-v3 » option (on by default) sends recordings to an OpenAI-compatible `/audio/transcriptions` server instead of Gemma: the whole transcript in Transcrire (live preview included), and the question in Répondre. Gemma still writes the answers, search decisions and relay openings.
- Unchecked, or with no `WHISPER_URL`, Gemma transcribes exactly as before (the existing path is kept, not replaced).
- New settings: `WHISPER_URL` (empty = Whisper unavailable), `WHISPER_API_KEY`, `WHISPER_MODEL` (default `Systran/faster-whisper-large-v3`), `WHISPER_LANGUAGE` (default `fr`).
- Whisper's stock sentences for silence (« Sous-titres réalisés par la communauté d'Amara.org », « Merci d'avoir regardé »…) are dropped when they are all it heard.
- The stats name the engine (« Moteur »), and the warm-up loads Whisper.
- `deploy/whisper`: speaches (faster-whisper) on `127.0.0.1:8093`, GPU 0, model kept in `D:\AIData\Models\whisper`.
- Local control: `set_options transcription` ("whisper" / "gemma"); `get_state` reports `transcription` and `whisperAvailable`.

## Capabilities

### New Capabilities

### Modified Capabilities
- `speech-transcription`: the transcriber is chosen by the « Transcription » option.
- `local-control`: the `transcription` option and its state.

## Impact

`AppSettings`, new `Core/Stt/WhisperClient`, `AnswerPipeline` (request flag, stats), `ModelWarmUp`, `StatsPresenter`, `UserPreferences.Transcriber`, `MainViewModel` and `MainWindow.xaml`, control contracts, `ControlTools`, `AssistantControlAdapter`, `ControlCoverage`, Core tests, `deploy/whisper`, README and `.env.example`.
