# Tasks

## 1. Proxy

- [x] 1.1 Add the read-only `GET /v1/audio/voices` route to `voicestudio_params_callback.py`. It checks the LiteLLM key and forwards to Voice Studio with its key. Give the app's virtual key the route in `allowed_routes`. Verify: with the key, 200 and the voices; without a key, 401.

## 2. App

- [x] 2.1 Make empty `WHISPER_URL` and `VOICE_STUDIO_VOICES_URL` mean through the proxy (`WhisperEndpoint`, `VoicesEndpoint`). Give the LiteLLM key only to the proxy. Verify: Core tests for the defaults, both keys and the overrides.
- [x] 2.2 Update the catalog labels, the help, the `voices_url` description, README, `.env.example` and `deploy/litellm/README.md`. Remove both addresses from this PC's `.env` files.
- [x] 2.3 Verify live: the installed app lists the voices and transcribes with Whisper, with neither address set (`run_checks`).
