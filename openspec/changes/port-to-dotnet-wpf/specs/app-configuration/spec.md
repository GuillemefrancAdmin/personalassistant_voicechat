# Spec Delta

## Purpose

Defines where the app reads its model, prompt and Voice Studio settings, and how it remembers the user's interface choices between runs, keeping the variable names users already have in their `.env`.

## ADDED Requirements

### Requirement: Settings sources and precedence
The app SHALL read its settings from a `.env` file in the application directory and from process environment variables. Values in `.env` SHALL override environment variables. A missing `.env` SHALL NOT be an error.

#### Scenario: .env wins
- **WHEN** the environment has `LITELLM_MODEL=a` and `.env` has `LITELLM_MODEL=b`
- **THEN** the app uses model `b`

### Requirement: Model settings
The app SHALL support `LITELLM_BASE_URL` (default `http://localaitools:4000/v1`, trailing slash removed), `LITELLM_API_KEY` (empty), `LITELLM_MODEL` (`fast-local`), `ANSWER_FROM_TEXT` (on), `TRANSCRIBE_TEMPERATURE` (0; empty = not sent; must be a number of 0 or more), `CONTINUE_MODEL` (`reasoning-local`), `CONTINUE_REASONING_EFFORT` (`low`) and `RELAY_MAX_WORDS` (25).

#### Scenario: Model defaults
- **WHEN** the app starts with no `.env` and no related environment variables
- **THEN** it uses model `fast-local` at `http://localaitools:4000/v1`, relays to `reasoning-local`, and caps the opening at 25 words

#### Scenario: Trailing slash
- **WHEN** `LITELLM_BASE_URL` is `http://host:4000/v1/`
- **THEN** requests go to `http://host:4000/v1/chat/completions`

### Requirement: Speech-to-text settings
The app SHALL support `STT_ENGINE` (default `gemma`, the push-to-record engine), `STT_ENGINE_HANDS_FREE` (default `kyutai`, the hands-free engine) and `KYUTAI_STT_URL` (default `ws://localaitools:8093/ws`; empty = Kyutai off). An engine value other than `gemma` or `kyutai` SHALL fall back to that setting's default.

#### Scenario: Kyutai off
- **WHEN** `.env` sets `KYUTAI_STT_URL=`
- **THEN** the Kyutai engine is shown as unavailable and Gemma transcribes in both modes

### Requirement: Prompt settings
The app SHALL support `TRANSCRIBE_PROMPT`, `ANSWER_PROMPT`, `ANSWER_TEXT_PROMPT`, `OPENER_PROMPT`, `CONTINUE_PROMPT` and `EXPRESSIVE_PROMPT`. When one is not set, the app SHALL use the same default text as the current Python server.

#### Scenario: Custom transcription prompt
- **WHEN** `.env` sets `TRANSCRIBE_PROMPT=Transcribe in English.`
- **THEN** transcription requests carry "Transcribe in English." as the text part

### Requirement: Voice Studio settings
The app SHALL support `VOICE_STUDIO_URL` (default `http://localaitools:3900`, trailing slash removed), `VOICE_STUDIO_API_KEY` (empty), `VOICE_STUDIO_MODEL` (`omnivoice`), `VOICE_STUDIO_VOICE` (`default`), `VOICE_STUDIO_LANGUAGE` (`fr`), `VOICE_STUDIO_NUM_STEP` (empty) and `VOICE_STUDIO_SEED` (42).

#### Scenario: Voice Studio defaults
- **WHEN** the app starts with no `.env` and no related environment variables
- **THEN** speech is requested from `http://localaitools:3900` with model `omnivoice`, voice `default`, language `fr` and seed 42

### Requirement: Boolean and empty values
`ANSWER_FROM_TEXT` SHALL be off when its value is `0`, `false`, `no` or empty, in any case, and on otherwise. An empty `CONTINUE_MODEL` SHALL disable relay. Empty `CONTINUE_REASONING_EFFORT`, `VOICE_STUDIO_LANGUAGE`, `VOICE_STUDIO_NUM_STEP` or `VOICE_STUDIO_SEED` SHALL leave that field out of requests.

#### Scenario: Answer from audio
- **WHEN** `.env` sets `ANSWER_FROM_TEXT=False`
- **THEN** answers are generated straight from the audio

### Requirement: Invalid settings reported at startup
If a numeric setting (`RELAY_MAX_WORDS`, `VOICE_STUDIO_NUM_STEP`, `VOICE_STUDIO_SEED`) is not an integer, a URL setting is not an absolute http(s) URL, or a non-empty `KYUTAI_STT_URL` is not an absolute ws(s) URL, the app SHALL show an error naming the setting at startup instead of failing later.

#### Scenario: Bad seed
- **WHEN** `.env` sets `VOICE_STUDIO_SEED=abc`
- **THEN** the app shows an error that mentions `VOICE_STUDIO_SEED`

### Requirement: Active configuration shown
The settings panel ("▸ Server Settings") SHALL show the LiteLLM URL, the model, the continuation model, the Voice Studio URL and the Kyutai STT URL in use. It SHALL never show API keys.

#### Scenario: Keys hidden
- **WHEN** the user opens the settings panel with `LITELLM_API_KEY` set
- **THEN** the key's value is not displayed

### Requirement: Remembered preferences
The app SHALL save the selected voice, the Découpage choice, the expressions option (default on), the relay option (default off), the hands-free option (default off) and the speech-to-text engine chosen for each mode (unset = the setting's default) in a per-user settings file, and restore them at the next start. A saved Découpage value that is not recognized SHALL fall back to "Phrase par phrase". A missing or unreadable preferences file SHALL fall back to the defaults.

#### Scenario: Restart keeps choices
- **WHEN** the user picks voice "Narrateur" and "Tout d'un coup", closes the app and opens it again
- **THEN** "Narrateur" and "Tout d'un coup" are selected

#### Scenario: Corrupt preferences
- **WHEN** the preferences file contains invalid JSON
- **THEN** the app starts with the default preferences
