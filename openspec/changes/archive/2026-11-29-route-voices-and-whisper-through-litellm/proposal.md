# Proposal

## Why

Two settings send the app around the LiteLLM proxy: `WHISPER_URL` and `VOICE_STUDIO_VOICES_URL`.

- `WHISPER_URL` already held the proxy's own address. A separate field was redundant, and when empty, Whisper was off.
- `VOICE_STUDIO_VOICES_URL` pointed at Voice Studio itself, because the proxy had no voice-list route. That needed a second address, a second key, and a port reachable from every PC.

Everything the app uses should go through the proxy.

## What Changes

- **Proxy:** the LiteLLM proxy serves the voice list. `voicestudio_params_callback.py` adds a read-only `GET /v1/audio/voices`. It checks the LiteLLM key, then forwards to Voice Studio with Voice Studio's key. The app's virtual key gets the route in its `allowed_routes`.
- **Whisper:** when `WHISPER_URL` is empty (now the default), Whisper goes through `LITELLM_BASE_URL` with the LiteLLM key. Choosing Transcription: Gemma still makes Gemma transcribe.
- **Voice list:** when `VOICE_STUDIO_VOICES_URL` is empty (now the default), the list is read from the proxy's root with the LiteLLM key. Voice Studio's key is sent only when the list is read from another address.
- **Overrides:** both settings stay as optional overrides (existing paths kept). The `.env` files of this PC no longer set them.

## Capabilities

### New Capabilities

### Modified Capabilities
- `app-configuration`: the voice list comes through the proxy by default.
- `speech-transcription`: Whisper comes through the proxy by default.
- `local-control`: `whisperAvailable` follows the proxy, and the `voices_url` description changes.

## Impact

- **Core:** `AppSettings` (`WhisperEndpoint`, `VoicesEndpoint`, `LiteLlmRoot`), `WhisperClient`, `VoiceStudioClient`, the catalog and help.
- **App:** the `MainViewModel` default voice-list address.
- **Control:** the `voices_url` description.
- **LiteLLM stack** (`D:\Github\memory\mem0\litellm`, outside this repo): the callback and the key's `allowed_routes`.
- **Docs:** README, `.env.example`, `deploy/litellm/README.md`.
