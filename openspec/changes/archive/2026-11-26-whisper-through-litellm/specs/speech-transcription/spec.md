## MODIFIED Requirements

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
