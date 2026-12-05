# app-configuration Specification

## Purpose
Defines where the app reads its model, prompt and Voice Studio settings, and how it remembers the user's interface choices between runs, keeping the variable names users already have in their `.env`.

## Requirements

### Requirement: Settings sources and precedence
The app SHALL read its settings from process environment variables, from a `.env` file in the application directory, and
from the user's overrides file `settings.env` in the app's data folder (`%APPDATA%\PersonalAssistantVoiceChat`).
Values in `.env` SHALL override environment variables, and values in `settings.env` SHALL override both. A missing file
SHALL NOT be an error.

#### Scenario: .env wins
- **WHEN** the environment has `LITELLM_MODEL=a` and `.env` has `LITELLM_MODEL=b`
- **THEN** the app uses model `b`

#### Scenario: The user's override wins
- **WHEN** `.env` has `LITELLM_MODEL=b` and `settings.env` has `LITELLM_MODEL=c`
- **THEN** the app uses model `c`, and still does after a reinstall replaces `.env`

### Requirement: Model settings
The app SHALL support `LITELLM_BASE_URL` (default `http://localaitools:4000/v1`, trailing slash removed), `LITELLM_API_KEY` (empty), `LITELLM_MODEL` (`fast-local`), `ANSWER_FROM_TEXT` (on), `TRANSCRIBE_TEMPERATURE` (0; empty = not sent; must be a number of 0 or more), `CONTINUE_MODEL` (`reasoning-local`), `CONTINUE_REASONING_EFFORT` (`low`) and `RELAY_MAX_WORDS` (25).

#### Scenario: Model defaults
- **WHEN** the app starts with no `.env` and no related environment variables
- **THEN** it uses model `fast-local` at `http://localaitools:4000/v1`, relays to `reasoning-local`, and caps the opening at 25 words

#### Scenario: Trailing slash
- **WHEN** `LITELLM_BASE_URL` is `http://host:4000/v1/`
- **THEN** requests go to `http://host:4000/v1/chat/completions`

### Requirement: Prompt settings
The app SHALL support `TRANSCRIBE_PROMPT`, `ANSWER_PROMPT`, `ANSWER_TEXT_PROMPT`, `OPENER_PROMPT`, `CONTINUE_PROMPT` and `EXPRESSIVE_PROMPT`. When one is not set, the app SHALL use the same default text as the current Python server.

#### Scenario: Custom transcription prompt
- **WHEN** `.env` sets `TRANSCRIBE_PROMPT=Transcribe in English.`
- **THEN** transcription requests carry "Transcribe in English." as the text part

### Requirement: Web search settings
The app SHALL support `WEB_SEARCH_TOOL` (empty = web search off), `WEB_SEARCH_MAX_RESULTS` (5), `WEB_SEARCH_MAX_CALLS` (2, accepted but without effect), `WEB_SEARCH_PROMPT`, `OPENER_SEARCH_PROMPT`, `SEARCH_DECIDE_PROMPT`, `SEARCH_REPLY_PROMPT`, `SEARCH_ACCEPTED_TEXT` (« D'accord, je lance la recherche. ») and `SEARCH_DECLINED_TEXT` (« D'accord. »). An unset prompt SHALL use the Python server's default text.

#### Scenario: Web search off by default
- **WHEN** the app starts with no `WEB_SEARCH_TOOL`
- **THEN** relay answers never decide, propose or run a web search

#### Scenario: Search tool configured
- **WHEN** `.env` sets `WEB_SEARCH_TOOL=web-search`
- **THEN** confirmed searches are sent to `<LITELLM_BASE_URL>/search/web-search`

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

### Requirement: Boolean and empty values
`ANSWER_FROM_TEXT` SHALL be off when its value is `0`, `false`, `no` or empty, in any case, and on otherwise. An empty `CONTINUE_MODEL` SHALL disable relay. Empty `CONTINUE_REASONING_EFFORT`, `VOICE_STUDIO_LANGUAGE`, `VOICE_STUDIO_NUM_STEP` or `VOICE_STUDIO_SEED` SHALL leave that field out of requests.

#### Scenario: Answer from audio
- **WHEN** `.env` sets `ANSWER_FROM_TEXT=False`
- **THEN** answers are generated straight from the audio

### Requirement: Invalid settings reported at startup
If a numeric setting (`RELAY_MAX_WORDS`, `VOICE_STUDIO_NUM_STEP`, `VOICE_STUDIO_SEED`, `WEB_SEARCH_MAX_RESULTS`, `WEB_SEARCH_MAX_CALLS`) is not an integer, a URL setting is not an absolute http(s) URL, the app SHALL show an error naming the setting at startup instead of failing later.

#### Scenario: Bad seed
- **WHEN** `.env` sets `VOICE_STUDIO_SEED=abc`
- **THEN** the app shows an error that mentions `VOICE_STUDIO_SEED`

### Requirement: Active configuration shown
The Serveur view in the Tools window SHALL list every setting, grouped, with its French label and the value in force, and SHALL
let the user edit it with an editor fitting its kind. API keys and the control token SHALL be masked until the user asks to
show them.

#### Scenario: Keys hidden
- **WHEN** the user opens the Serveur view with `LITELLM_API_KEY` set
- **THEN** the key's value is not displayed until « Afficher » is pressed

### Requirement: Models loaded at startup
At startup the app SHALL load, in the background with small requests whose results are discarded: the relay model (when
`CONTINUE_MODEL` is set), then Gemma with text and with a short silent recording, and alongside them Whisper (when it is
configured), the web search (when `WEB_SEARCH_TOOL` is set) and each allowed voice, or the selected voice. The window SHALL be
usable at once, and failures SHALL only be logged. Each step's result SHALL also be kept as the result of a check run, so the
« Vérifications » view can show what startup found without running the checks again.

#### Scenario: Startup
- **WHEN** the app starts with LiteLLM, the relay model, the search tool and Voice Studio available
- **THEN** each step and its duration are written to the app log, and the first question does not pay the model loading

#### Scenario: Service down
- **WHEN** the app starts while Voice Studio is stopped
- **THEN** the voice step is logged as failed, no error banner is shown, and the app stays usable

#### Scenario: Startup result kept
- **WHEN** the user opens the « Vérifications » view after a startup where one step failed
- **THEN** that step is shown as failed with the reason startup recorded, next to its date

### Requirement: Remembered preferences
The app SHALL save the selected voice, the Découpage choice, the expressions option (default on), the relay option (default on), the "Recherche web" option (default on), and the hands-free option (default off) in a per-user settings file, and restore them at the next start. A saved Découpage value that is not recognized SHALL fall back to "Phrase par phrase". A missing or unreadable preferences file SHALL fall back to the defaults.

#### Scenario: Restart keeps choices
- **WHEN** the user picks voice "Narrateur" and "Tout d'un coup", closes the app and opens it again
- **THEN** "Narrateur" and "Tout d'un coup" are selected

#### Scenario: Corrupt preferences
- **WHEN** the preferences file contains invalid JSON
- **THEN** the app starts with the default preferences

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

### Requirement: Edit the server settings
« Enregistrer » SHALL check the edited settings with the startup rules and SHALL refuse the save when any is invalid, naming
each problem and writing nothing. A valid save SHALL write the edited values to `settings.env`. « Rétablir » on a setting
SHALL remove its override. The view SHALL say a restart is needed to apply saved changes, and « Redémarrer » SHALL restart
the app.

#### Scenario: Invalid address refused
- **WHEN** the user sets `LITELLM_BASE_URL` to `localhost:4000` and presses « Enregistrer »
- **THEN** the view says `LITELLM_BASE_URL must be an absolute http(s) URL` and `settings.env` is unchanged

#### Scenario: Applied after a restart
- **WHEN** the user saves `CONTINUE_MODEL=other` and presses « Redémarrer »
- **THEN** the app comes back with `other` as its continuation model

### Requirement: Proxy bypass settings kept out of the window
The Serveur view and the control point's server settings SHALL NOT offer `WHISPER_URL`, `WHISPER_API_KEY`, `VOICE_STUDIO_VOICES_URL` or `VOICE_STUDIO_VOICES_API_KEY`. The app SHALL still read them from `.env`. Empty, their default, means through the LiteLLM proxy.

#### Scenario: Serveur view
- **WHEN** the user opens the Serveur view
- **THEN** the Connexions group shows only the LiteLLM address and key

#### Scenario: Agent tries to set one
- **WHEN** an agent calls `set_server_settings` with `WHISPER_URL`
- **THEN** the call is refused, naming `WHISPER_URL` as not a setting of the app, and nothing is saved

### Requirement: Keep pending server edits while navigating Tools
Switching tools or closing and reopening the Tools window SHALL retain unsaved server edits for the running app. The existing « Enregistrer » and « Annuler » actions SHALL remain responsible for saving and discarding them.

#### Scenario: Return to an unsaved edit
- **WHEN** the user edits a server setting, selects Journal, closes Outils and reopens Serveur
- **THEN** the edit is still present and has not been saved until the user presses « Enregistrer »
