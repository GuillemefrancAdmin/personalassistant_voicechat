# Spec Delta

## MODIFIED Requirements

### Requirement: Voice Studio settings
The app SHALL request speech synthesis from the LiteLLM endpoint (`LITELLM_URL`) with the LiteLLM key
(`LITELLM_API_KEY`), not from a separate Voice Studio address or key. It SHALL support `VOICE_STUDIO_MODEL`
(`voicestudio-tts`, the name the proxy routes to speech synthesis), `VOICE_STUDIO_VOICE` (`default`),
`VOICE_STUDIO_LANGUAGE` (`fr`), `VOICE_STUDIO_NUM_STEP` (empty), `VOICE_STUDIO_SEED` (42) and `VOICE_STUDIO_VOICES`
(empty = every voice; otherwise a comma-separated list of voice names or ids the user may pick).

#### Scenario: Voice Studio defaults
- **WHEN** the app starts with no `.env` and no related environment variables
- **THEN** speech is requested from the LiteLLM endpoint with model `voicestudio-tts`, voice `default`, language `fr`
  and seed 42

#### Scenario: Old settings ignored
- **WHEN** `.env` still sets `VOICE_STUDIO_URL` or `VOICE_STUDIO_API_KEY`
- **THEN** speech is still requested from the LiteLLM endpoint with the LiteLLM key, and neither value is used

### Requirement: Active configuration shown
The Serveur view of the side bar SHALL show the LiteLLM URL, the model, the continuation model, the web search tool
(or that web search is off), and the address speech synthesis is requested from. It SHALL never show API keys.

#### Scenario: Keys hidden
- **WHEN** the user opens the Serveur view with `LITELLM_API_KEY` set
- **THEN** the key's value is not displayed

## ADDED Requirements

### Requirement: Voice list address
The app SHALL read the list of voices from `VOICE_STUDIO_VOICES_URL` (default `http://localaitools:3900`, trailing
slash removed), which the proxy does not serve, sending `VOICE_STUDIO_VOICES_API_KEY` (empty = none; Voice Studio's
`OMNIVOICE_API_KEY`) as the bearer token of that request only. An unreachable voice-list address SHALL NOT stop synthesis: the app
SHALL speak with `VOICE_STUDIO_VOICE`.

#### Scenario: Voice list down, speech works
- **WHEN** the voice-list address refuses connections and the proxy answers
- **THEN** the voice picker shows `VOICE_STUDIO_VOICE`, and answering aloud still works

#### Scenario: Voice list key
- **WHEN** `VOICE_STUDIO_VOICES_API_KEY` is set
- **THEN** the voice list request carries it as its bearer token, and speech still carries the LiteLLM key

#### Scenario: Voice list from another port
- **WHEN** `.env` sets `VOICE_STUDIO_VOICES_URL=http://100.105.126.85:3900`
- **THEN** the voices are read from that address
