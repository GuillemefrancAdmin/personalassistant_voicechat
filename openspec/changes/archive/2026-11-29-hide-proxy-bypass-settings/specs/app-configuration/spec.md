# Spec Delta

## ADDED Requirements

### Requirement: Proxy bypass settings kept out of the window
The Serveur view and the control point's server settings SHALL NOT offer `WHISPER_URL`, `WHISPER_API_KEY`, `VOICE_STUDIO_VOICES_URL` or `VOICE_STUDIO_VOICES_API_KEY`. The app SHALL still read them from `.env`. Empty, their default, means through the LiteLLM proxy.

#### Scenario: Serveur view
- **WHEN** the user opens the Serveur view
- **THEN** the Connexions group shows only the LiteLLM address and key

#### Scenario: Agent tries to set one
- **WHEN** an agent calls `set_server_settings` with `WHISPER_URL`
- **THEN** the call is refused, naming `WHISPER_URL` as not a setting of the app, and nothing is saved
