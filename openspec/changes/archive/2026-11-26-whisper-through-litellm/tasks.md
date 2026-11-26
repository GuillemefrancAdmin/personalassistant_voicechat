## 1. Through LiteLLM

- [x] 1.1 LiteLLM `whisper` model (audio_transcription → http://whisper:8000/v1), `WHISPER_API_KEY` in its compose and `.env` (backups first).
- [x] 1.2 deploy/whisper on `inference-net`, loopback port only; Tailscale override removed.
- [x] 1.3 `WHISPER_MODEL` default `whisper`; LiteLLM key reused when `WHISPER_URL` is LiteLLM's; tests.
- [x] 1.4 `warm-up.ps1`, README, `.env.example`, deploy/README.
- [x] 1.5 Live check through the control MCP: four questions transcribed by Whisper, each logged by LiteLLM on /v1/audio/transcriptions (~0.7 s).
