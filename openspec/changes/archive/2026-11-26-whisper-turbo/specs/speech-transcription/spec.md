## MODIFIED Requirements

### Requirement: Choice of transcriber
The « Transcription Whisper » option (remembered, on by default) SHALL send each recording to the Whisper server at `WHISPER_URL` (`/audio/transcriptions`, with `WHISPER_MODEL`, default `deepdml/faster-whisper-large-v3-turbo-ct2`, `WHISPER_LANGUAGE` and temperature 0) instead of Gemma: the transcript in Transcrire, live preview included, and the question in Répondre. Gemma SHALL still write answers. When the option is off, or `WHISPER_URL` is empty, Gemma SHALL transcribe as before. A transcript that is only one of Whisper's stock sentences for silence SHALL be treated as empty. The stats SHALL name the engine that transcribed.

#### Scenario: Dictation with Whisper
- **WHEN** the option is on, `WHISPER_URL` is set and the user records in Transcrire
- **THEN** the transcript comes from Whisper, Gemma receives no request, and the stats show « Moteur : Whisper »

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
