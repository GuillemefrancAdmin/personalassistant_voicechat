## Why

Every model the app uses goes through the LiteLLM proxy (one address, one key, logs and spend in one place) except Whisper, which the app called directly, with its own key and its own port exposed on the tailnet for installed apps.

## What Changes

- LiteLLM gets a `whisper` model (`audio_transcription`) that forwards to the speaches container on the shared `inference-net` network, with Whisper's key in LiteLLM's `.env`.
- The app's `WHISPER_URL` is the LiteLLM address and `WHISPER_MODEL` defaults to `whisper`. With no `WHISPER_API_KEY`, the LiteLLM key is used when `WHISPER_URL` is LiteLLM's, and no key is sent anywhere else.
- Whisper's port goes back to loopback only (the tailnet override is removed); installed apps reach it through LiteLLM's Tailscale address.
- Measured through the app: ~0.7 s per question, about 0.1 s more than direct.

## Capabilities

### New Capabilities

### Modified Capabilities
- `speech-transcription`: "Choice of transcriber" sends Whisper requests through LiteLLM.

## Impact

`AppSettings` (key fallback, default model), Core tests, `deploy/whisper` (inference-net, no Tailscale port), `warm-up.ps1`, README, `.env.example`, deploy/README. Outside the repo: `D:\Github\memory\mem0\litellm` `config.yaml`, `docker-compose.yml`, `.env` (backups `*.bak-before-whisper-20261126`).
