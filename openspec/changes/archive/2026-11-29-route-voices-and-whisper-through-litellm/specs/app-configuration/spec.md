# Spec Delta

## MODIFIED Requirements

### Requirement: Voice list address
The app SHALL read the list of voices through the LiteLLM proxy (`GET /v1/audio/voices` at the root of `LITELLM_BASE_URL`, with the LiteLLM key) when `VOICE_STUDIO_VOICES_URL` is empty, its default. When that setting names another address (trailing slash removed), the list SHALL be read there with `VOICE_STUDIO_VOICES_API_KEY` (empty = none), never the LiteLLM key. A failed voice list SHALL NOT stop synthesis: the app SHALL speak with `VOICE_STUDIO_VOICE`.

#### Scenario: Voice list through the proxy
- **WHEN** `VOICE_STUDIO_VOICES_URL` is empty and `LITELLM_BASE_URL` is `http://localaitools:4000/v1`
- **THEN** the voices are read from `http://localaitools:4000/v1/audio/voices` with the LiteLLM key

#### Scenario: Voice list down, speech works
- **WHEN** the voice list request fails and the proxy answers speech requests
- **THEN** the voice picker shows `VOICE_STUDIO_VOICE`, and answering aloud still works

#### Scenario: Voice list key
- **WHEN** `VOICE_STUDIO_VOICES_URL` is `http://100.105.126.85:3900` and `VOICE_STUDIO_VOICES_API_KEY` is set
- **THEN** the voice list request goes there carrying that key, and speech still carries the LiteLLM key

#### Scenario: Voice list from another port
- **WHEN** `.env` sets `VOICE_STUDIO_VOICES_URL=http://100.105.126.85:3900`
- **THEN** the voices are read from that address
