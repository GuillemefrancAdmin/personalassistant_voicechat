# Spec Delta

## Purpose

Keeps the transcripts and question/answer exchanges of the current session on screen, newest first. Each one can be copied and shows the timing and token figures used to judge latency.

## ADDED Requirements

### Requirement: Session history
Each completed transcription or answer SHALL be added at the top of a "Transcriptions (N)" list. Transcribe entries are labelled "Transcript #n" and answer entries "Échange #n", where n counts from the oldest. The history SHALL last for the session only.

#### Scenario: Newest first
- **WHEN** the user makes a transcription and then an answer
- **THEN** the list shows "Échange #2" above "Transcript #1"

### Requirement: Copy to clipboard
Each entry SHALL have a Copy button. It copies the transcript, or `Question : {question}` and `Réponse : {answer}` on two lines for an exchange with a question, or just the answer when there is no question.

#### Scenario: Copy an exchange
- **WHEN** the user clicks Copy on an exchange with question "Q" and answer "A"
- **THEN** the clipboard holds "Question : Q" and "Réponse : A" on two lines

### Requirement: Per-message stats
Each entry SHALL show stat chips grouped as Entrée, STT, LLM, Relais, Tokens, TTS and Latence. A chip SHALL appear only when its value is known, and SHALL show its French definition on hover.

#### Scenario: Transcribe stats
- **WHEN** a transcription completes
- **THEN** its entry shows at least Audio, Conversion, STT Décodage, 1er token, Temps réel and Total chips

### Requirement: Input and model stats
For each request the app SHALL record `audio_ms`, `convert_ms` (resampling time), `question_ms`, `question_tokens`, `answer_from`, `first_token_ms`, `generate_ms`, `prompt_tokens`, `completion_tokens`, and `tokens_per_s`, which is (completion tokens − 1) ÷ the decode time after the first token. It SHALL also record the total processing time and the time from the end of speech to the first word shown.

#### Scenario: Two-step answer timings
- **WHEN** an answer is generated from the transcribed question
- **THEN** the stats hold `question_ms`, `answer_from` = `text`, and a `first_token_ms` measured from the answer request

#### Scenario: Decode speed
- **WHEN** a response has 101 completion tokens and 2 s pass between its first and last token
- **THEN** `tokens_per_s` is 50.0

### Requirement: Kyutai transcription stats
For a recording transcribed by Kyutai, the app SHALL record `stt_engine` = `kyutai`, `audio_ms`, `stt_final_ms` (end of recording → final text), `stt_flush_ms` and `stt_step_ms` (processing time per 80 ms of audio). The STT group SHALL show "Moteur Kyutai (temps réel)", "Finalisation" and "Temps réel" (80 ms ÷ `stt_step_ms`) instead of the Gemma decoding chips, and SHALL omit the upload and conversion chips.

#### Scenario: Kyutai transcript stats
- **WHEN** a Kyutai transcript is final 340 ms after the recording stops, with 11 ms per step
- **THEN** its entry shows "Finalisation 340 ms" and "Temps réel 7.3×"

### Requirement: TTS stats
While an answer is read aloud, its entry SHALL keep updating with: the voice used, the number of chunks, the mean and first synthesis times, the total audio length, the RTF (synthesis time ÷ audio length), the stalls (time the player ran dry waiting for the next chunk), and "Voix → voix" (end of speech to first sound).

#### Scenario: Voice-to-voice latency
- **WHEN** the user stops speaking and the first sound of the answer plays 1.4 s later
- **THEN** the entry shows "Voix → voix 1.40 s"

### Requirement: Value formatting
Durations of 1,000 ms or more SHALL be shown in seconds with two decimals ("1.40 s"). Shorter ones SHALL be shown in whole milliseconds ("350 ms").

#### Scenario: Short duration
- **WHEN** a value is 349.6 ms
- **THEN** it is shown as "350 ms"
