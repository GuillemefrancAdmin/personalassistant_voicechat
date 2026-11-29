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

### Requirement: Choice of transcriber
The « Transcription Whisper » option (remembered, on by default) SHALL send each recording through the LiteLLM proxy at `WHISPER_URL` (`/audio/transcriptions`, with `WHISPER_MODEL`, default the LiteLLM model `whisper`, `WHISPER_LANGUAGE` and temperature 0), which forwards it to faster-whisper, instead of Gemma: the transcript in Transcrire, live preview included, and the question in Répondre. With no `WHISPER_API_KEY`, the request SHALL carry the LiteLLM key when `WHISPER_URL` is `LITELLM_BASE_URL`, and no key otherwise. Gemma SHALL still write answers. When the option is off, or `WHISPER_URL` is empty, Gemma SHALL transcribe as before. A transcript that is only one of Whisper's stock sentences for silence SHALL be treated as empty. The stats SHALL name the engine that transcribed.

#### Scenario: Dictation with Whisper
- **WHEN** the option is on, `WHISPER_URL` is set and the user records in Transcrire
- **THEN** the transcript comes from Whisper through LiteLLM, Gemma receives no request, and the stats show « Moteur : Whisper »

#### Scenario: LiteLLM key reused
- **WHEN** `WHISPER_URL` equals `LITELLM_BASE_URL` and `WHISPER_API_KEY` is empty
- **THEN** the transcription request carries the LiteLLM key

#### Scenario: No key to another server
- **WHEN** `WHISPER_URL` is another server and `WHISPER_API_KEY` is empty
- **THEN** no key is sent

#### Scenario: Question with Whisper
- **WHEN** the option is on and the user asks a question in Répondre
- **THEN** the question shown is Whisper's transcript and Gemma answers it from that text

#### Scenario: Gemma kept
- **WHEN** the option is off, or `WHISPER_URL` is empty
- **THEN** Gemma transcribes the recording, as before

#### Scenario: Invented sentence on silence
- **WHEN** Whisper returns only « Sous-titres réalisés par la communauté d'Amara.org » or « Sous-titrage FR ? »
- **THEN** the transcript is empty

#### Scenario: Whisper down
- **WHEN** the Whisper server cannot be reached
- **THEN** the error names Whisper and the user can switch the option off to use Gemma

### Requirement: Early transcript reused
When a hands-free recording ends with no speech after its early transcript was started (see voice-capture, Turn ending), the app SHALL use that transcript as the question instead of transcribing the recording again, waiting for it if it is still running. If it failed, the recording SHALL be transcribed as before. Only one early transcription SHALL run at a time per recording.

#### Scenario: Transcript ready at submission
- **WHEN** the early transcript finished 300 ms into a 650 ms pause
- **THEN** the question appears at submission with no further transcription request, and the stats show `question_ms` as the time left to wait (0 here)

#### Scenario: Early transcript failed
- **WHEN** the early transcription request fails
- **THEN** the full recording is transcribed at submission as before

#### Scenario: Several pauses in one question
- **WHEN** the user pauses twice before the end, each time resuming before the pause ends
- **THEN** each pause starts at most one early transcription, and the one used is from the final pause
