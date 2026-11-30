# Proposal

## Why

Whisper and the voice list now go through the LiteLLM proxy. The Serveur view still showed two addresses, `WHISPER_URL` and `VOICE_STUDIO_VOICES_URL`, with their keys. They invite pointing the app around the proxy, and the user asked to remove them from the window.

## What Changes

- The Serveur view no longer shows `WHISPER_URL`, `WHISPER_API_KEY`, `VOICE_STUDIO_VOICES_URL` or `VOICE_STUDIO_VOICES_API_KEY`. `get_server_settings` and `set_server_settings` no longer offer them.
- The app still reads them from `.env`, where they stay empty (through the proxy).

## Capabilities

### New Capabilities

### Modified Capabilities
- `app-configuration`: four connection settings are read from `.env` only.

## Impact

- **Core:** `SettingsCatalog` (a new `EnvOnly` list) and `SettingsHelp`.
- **Tests:** `ServerSettingsTests`.
- **README.**
