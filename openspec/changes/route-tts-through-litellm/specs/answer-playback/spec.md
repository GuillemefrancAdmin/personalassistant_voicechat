# Spec Delta

## MODIFIED Requirements

### Requirement: Synthesis request
Each chunk SHALL be synthesized by POSTing to the LiteLLM endpoint's `/v1/audio/speech` with model, voice, input,
`response_format` `pcm` and `stream_format` `audio`, plus `language`, `num_step` and `seed` when they are configured.
The request SHALL carry the LiteLLM key as its bearer token. The response SHALL be read as 24 kHz 16-bit mono PCM.

#### Scenario: Default payload
- **WHEN** a chunk "Bonjour." is synthesized with the default settings
- **THEN** the request goes to the LiteLLM endpoint with model `voicestudio-tts`, `language` `fr`, `seed` 42,
  `response_format` `pcm`, and no `num_step`

#### Scenario: Proxy key used
- **WHEN** `LITELLM_API_KEY` is set and the answer is read aloud
- **THEN** the synthesis request is authorised with that key

### Requirement: Voice list
The app SHALL load the voices from `/v1/audio/voices` on the voice-list address, which the LiteLLM endpoint does not
serve. Saved profiles SHALL be listed first under "Profils Voice Studio", and the others under "Alias OpenAI", each
group sorted by name, with the language shown when it is known. A refresh button (↻) SHALL reload the list. If loading
fails, the app SHALL show "Voix indisponibles : <reason>" and keep using the saved voice, or `VOICE_STUDIO_VOICE` when
none is saved.

#### Scenario: Profiles first
- **WHEN** Voice Studio returns the alias "alloy" and the profile "Narrateur" (French)
- **THEN** the list shows "Narrateur (French)" under Profils Voice Studio, above "alloy" under Alias OpenAI

#### Scenario: Voice Studio down
- **WHEN** the voice list request fails
- **THEN** the error text is shown and answers are still spoken with the remembered or default voice

### Requirement: Synthesis errors
Speech failures SHALL be shown as "TTS: Voice Studio <status>: <message>" or "TTS: Voice Studio unreachable: <reason>",
whether they come from the proxy or from the synthesis service behind it. The text answer SHALL stay unaffected.

#### Scenario: Voice Studio error
- **WHEN** a synthesis request returns 500 with `{"detail": "model not loaded"}`
- **THEN** the app shows "TTS: Voice Studio 500: model not loaded" and the answer text is still shown

#### Scenario: Proxy error
- **WHEN** a synthesis request returns 400 with `{"error": {"message": "Invalid model name passed in model=x"}}`
- **THEN** the app shows that message as a TTS error and the answer text is still shown

#### Scenario: Synthesis service down behind the proxy
- **WHEN** the proxy cannot reach the synthesis service and answers 500
- **THEN** the app shows a TTS error naming that status and the answer text is still shown
