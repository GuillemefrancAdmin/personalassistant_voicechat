# speech-transcription Specification

## Purpose
Turns speech into the words that were spoken (Transcrire mode). Gemma 4 is the only speech-to-text engine: it transcribes the recording when it ends, in push-to-record and hands-free mode alike.

## Requirements

### Requirement: Transcription request
In Transcrire mode, the app SHALL send the 16 kHz WAV recording to the configured LiteLLM model as an `input_audio` content part, along with the transcription prompt (`TRANSCRIBE_PROMPT`). It SHALL use `stream=true`, `max_tokens` 500 and `temperature` = `TRANSCRIBE_TEMPERATURE` (default 0; left out when empty), and include usage in the stream.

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
When live transcription is on (the default) and the mode is Transcrire, the app SHALL transcribe the audio recorded so far every 5 seconds during recording and show the result in a "Live Preview" card. Only one preview request SHALL be in flight at a time. Preview errors SHALL be ignored, and preview requests SHALL stop when the recording stops. Live preview SHALL NOT run in Répondre mode.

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
