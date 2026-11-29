# Spec Delta

## MODIFIED Requirements

### Requirement: Choice of transcriber
The « Transcription Whisper » option (remembered, on by default) SHALL send each recording to `/audio/transcriptions` instead of Gemma: through `LITELLM_BASE_URL` when `WHISPER_URL` is empty (the default), or at `WHISPER_URL`. It carries `WHISPER_MODEL`, `WHISPER_LANGUAGE` and temperature 0. With no `WHISPER_API_KEY`, the LiteLLM key SHALL go only to the proxy. Gemma SHALL still answer, and SHALL transcribe when the option is off. Whisper's stock silence sentences SHALL count as empty.

#### Scenario: Dictation with Whisper
- **WHEN** the option is on, `WHISPER_URL` is empty and the user records in Transcrire
- **THEN** the transcript comes from Whisper through LiteLLM, Gemma receives no request, and the stats show « Moteur : Whisper »

#### Scenario: LiteLLM key reused
- **WHEN** `WHISPER_URL` is empty or equals `LITELLM_BASE_URL`, and `WHISPER_API_KEY` is empty
- **THEN** the transcription request carries the LiteLLM key

#### Scenario: No key to another server
- **WHEN** `WHISPER_URL` is another server and `WHISPER_API_KEY` is empty
- **THEN** no key is sent

#### Scenario: Question with Whisper
- **WHEN** the option is on and the user asks a question in Répondre
- **THEN** the question shown is Whisper's transcript and Gemma answers it from that text

#### Scenario: Gemma kept
- **WHEN** the option is off
- **THEN** Gemma transcribes the recording, as before

#### Scenario: Invented sentence on silence
- **WHEN** Whisper returns only « Sous-titres réalisés par la communauté d'Amara.org » or « Sous-titrage FR ? »
- **THEN** the transcript is empty

#### Scenario: Whisper down
- **WHEN** the Whisper server cannot be reached
- **THEN** the error names Whisper and the user can switch the option off to use Gemma
