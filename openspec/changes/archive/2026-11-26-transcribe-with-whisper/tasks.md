## 1. Whisper

- [x] 1.1 `WHISPER_URL`, `WHISPER_API_KEY`, `WHISPER_MODEL`, `WHISPER_LANGUAGE` in `AppSettings`.
- [x] 1.2 `ISpeechToText` / `WhisperClient` (multipart `/audio/transcriptions`, errors as `ModelException`), `WhisperText.Clean` for stock sentences.
- [x] 1.3 `AnswerRequest.Whisper` in `AnswerPipeline`: Transcrire transcript and Répondre question from Whisper; `AnswerStats.Transcriber`.
- [x] 1.4 Warm-up step and « Moteur » stat.

## 2. Window and control

- [x] 2.1 `UserPreferences.Transcriber`, `MainViewModel.UseWhisper`, the checkbox, status and empty-transcript texts, live preview.
- [x] 2.2 `set_options transcription`, `get_state` `transcription` / `whisperAvailable`, adapter, `ControlCoverage` entry.
- [x] 2.3 Core tests (pipeline, client, settings, stats) and a control test against `FakeController`.
- [x] 2.4 Live check through the control MCP: `get_state` reports transcription / whisperAvailable, `set_options transcription` switches both ways (saved in preferences.json) and refuses "vosk", and `ask_audio` with a real recording gave « Arrête. » from Whisper (1.6 s) and « Arrête » from Gemma (0.19 s).

## 3. Deploy and docs

- [x] 3.1 `deploy/whisper` compose (speaches, GPU 0, model in `D:\AIData\Models\whisper`), `start-all.ps1`, `deploy/README.md`.
- [x] 3.2 README and `.env.example`.
