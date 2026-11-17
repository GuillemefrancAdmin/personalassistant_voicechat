# Spec Delta

## Purpose

Turns speech into the words that were spoken (Transcrire mode), with either of two engines chosen per mode: Gemma transcribes the recording when it ends, and Kyutai STT transcribes it live while the user speaks.

## ADDED Requirements

### Requirement: Speech-to-text engine selection
A "Transcription" list SHALL offer two engines: "Gemma (après l'enregistrement)" and "Kyutai (temps réel)". The choice SHALL be kept separately for push-to-record and for hands-free mode, and the list SHALL show and change the choice of the current mode. Without a saved choice, push-to-record SHALL use `STT_ENGINE` (default `gemma`) and hands-free SHALL use `STT_ENGINE_HANDS_FREE` (default `kyutai`). The list SHALL be disabled while recording or while speech is detected.

#### Scenario: Defaults per mode
- **WHEN** the app starts with no saved engine choice and default settings
- **THEN** push-to-record uses Gemma and hands-free uses Kyutai

#### Scenario: Choice kept per mode
- **WHEN** the user picks Kyutai for push-to-record, switches hands-free on and off, and restarts the app
- **THEN** push-to-record still uses Kyutai and hands-free keeps its own choice

### Requirement: Kyutai availability
The app SHALL check the Kyutai server's `/health` at startup and when Kyutai is picked. When the server is not reachable or not ready, or `KYUTAI_STT_URL` is empty, the Kyutai entry SHALL read "Kyutai (temps réel) — indisponible", a note SHALL show the URL and the reason with a ↻ retry button, and recordings SHALL be transcribed by Gemma meanwhile.

#### Scenario: Kyutai server stopped
- **WHEN** Kyutai is selected and its server does not answer `/health`
- **THEN** the selector shows "— indisponible" and the next recording is transcribed by Gemma

### Requirement: Kyutai live transcription
With the Kyutai engine, the app SHALL stream the microphone to `KYUTAI_STT_URL` while recording or while speech is detected: 16-bit little-endian mono PCM at 24 kHz in binary WebSocket frames, then `{"type":"end"}` when the recording ends. The words received SHALL be appended to the "Live Preview" card as they arrive, in Transcrire and Répondre modes.

#### Scenario: Words appear while speaking
- **WHEN** the user records "Raconte-moi une courte histoire" with Kyutai
- **THEN** the Live Preview shows the words during the recording

### Requirement: Kyutai final text
The Kyutai final text SHALL be used as the transcript: in Transcrire mode it SHALL be added to the history without any LiteLLM request, and in Répondre mode it SHALL be answered (see spoken-answers). An empty final text SHALL add nothing. The app SHALL wait at most 10 s for the final text.

#### Scenario: Transcript kept
- **WHEN** the user stops a Kyutai recording in Transcrire mode
- **THEN** the history gets the final text about 0.3 s later, and no request is sent to LiteLLM

#### Scenario: Nothing understood
- **WHEN** the final text is empty
- **THEN** nothing is added to the history

### Requirement: Kyutai failure falls back to Gemma
If the Kyutai connection fails, closes, reports an error or does not send its final text in time, the app SHALL send the same recording to Gemma and show "<reason> — transcription faite par Gemma à la place.".

#### Scenario: Server stops mid-recording
- **WHEN** the Kyutai server goes away during a recording
- **THEN** the recording is transcribed by Gemma and the notice explains why

### Requirement: Transcription request
With the Gemma engine, in Transcrire mode, the app SHALL send the 16 kHz WAV recording to the configured LiteLLM model as an `input_audio` content part, along with the transcription prompt (`TRANSCRIBE_PROMPT`). It SHALL use `stream=true`, `max_tokens` 500 and `temperature` = `TRANSCRIBE_TEMPERATURE` (default 0; left out when empty), and include usage in the stream.

#### Scenario: Transcribe a recording
- **WHEN** the user submits a recording in Transcrire mode
- **THEN** one streaming chat-completions request with the base64 WAV and the transcription prompt is sent to `LITELLM_BASE_URL/chat/completions` with `Authorization: Bearer LITELLM_API_KEY`

### Requirement: Streamed transcript display
The app SHALL show the transcript in a "Streaming…" card as the tokens arrive. When the stream ends, it SHALL add the full transcript to the history as a "Transcript" entry.

#### Scenario: Tokens appear progressively
- **WHEN** the model streams "Bonjour", " tout", " le monde"
- **THEN** the streaming card shows "Bonjour", then "Bonjour tout", then "Bonjour tout le monde", and the history gets the entry "Bonjour tout le monde" when the stream ends

### Requirement: Line-safe text normalization
The app SHALL replace carriage returns and newlines in streamed model text with spaces. It SHALL also turn non-breaking hyphens (U+2011), narrow no-break spaces (U+202F) and no-break spaces (U+00A0) into plain hyphens and spaces.

#### Scenario: Non-breaking hyphen
- **WHEN** the model streams "Assure‑toi" with U+2011
- **THEN** the text shown and sent to speech is "Assure-toi" with a plain hyphen

### Requirement: Model errors are reported
If LiteLLM cannot be reached, the app SHALL show "LiteLLM unreachable: <reason>". If it answers with a non-200 status, the app SHALL show "LiteLLM <status>: <message>", where the message is taken from the JSON `error.message` when there is one and is the raw body otherwise. Nothing SHALL be added to the history.

#### Scenario: Model rejects audio input
- **WHEN** LiteLLM answers 400 with `{"error": {"message": "audio not supported"}}`
- **THEN** the app shows "LiteLLM 400: audio not supported" and the history is unchanged

### Requirement: Live preview while recording
With the Gemma engine, when live transcription is on (the default) and the mode is Transcrire, the app SHALL transcribe the audio recorded so far every 5 seconds during recording and show the result in a "Live Preview" card. Only one preview request SHALL be in flight at a time. Preview errors SHALL be ignored, and preview requests SHALL stop when the recording stops. Live preview SHALL NOT run in Répondre mode.

#### Scenario: Preview refreshes
- **WHEN** the user has been recording for 10 seconds in Transcrire mode with live transcription on
- **THEN** the Live Preview card has been updated from the recording so far

#### Scenario: No preview in answer mode
- **WHEN** the user records in Répondre mode
- **THEN** no preview request is made

### Requirement: Live transcription toggle
The settings panel SHALL let the user turn live transcription on or off. The toggle SHALL take effect from the next recording.

#### Scenario: Turn preview off
- **WHEN** the user turns live transcription off and starts recording in Transcrire mode
- **THEN** no preview requests are made during that recording
