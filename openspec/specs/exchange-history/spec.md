# exchange-history Specification

## Purpose
Keeps the transcripts and question/answer exchanges of the current session on screen, newest first. Each one can be copied and shows the timing and token figures used to judge latency.

## Requirements

### Requirement: Session history
Each completed transcription or answer SHALL be added at the top of the selected conversation's entries, under a "Transcriptions (N)" heading counting that conversation's entries. Transcribe entries are labelled "Transcript #n" and answer entries "Échange #n", n counting from the conversation's oldest entry. The entries, with their text, search lines, turn, speaker and stats, SHALL be saved with their conversation and shown again when it is reopened, including after a restart.

#### Scenario: Newest first
- **WHEN** the user makes a transcription and then an answer in the same conversation
- **THEN** the list shows "Échange #2" above "Transcript #1"

#### Scenario: Numbering per conversation
- **WHEN** the user starts a new conversation after three exchanges and asks a question
- **THEN** the new entry is labelled "Échange #1"

#### Scenario: Stats after a restart
- **WHEN** the user reopens yesterday's conversation
- **THEN** each entry shows the same text, search lines and stat chips as when it was made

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

### Requirement: Web search stats shown
When web search was offered for an answer, its entry SHALL show, each only when it has a value: the decision time, the search proposed to the user ("Recherche proposée"), how the reply was understood (« oui, recherche lancée », « non, arrêt » or « autre question »), the queries run with their result counts ("Recherche web"), the total search time ("Temps recherche") and the last search error ("Erreur recherche"), each with a French tooltip.

#### Scenario: Confirmed search
- **WHEN** an answer used one confirmed search that returned 5 results in 900 ms
- **THEN** the entry shows « oui, recherche lancée », the query with 5 results, and "Temps recherche 900 ms"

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

### Requirement: Empty conversation
While the selected conversation has no entry, the history pane SHALL show a greeting with the assistant's name and, in
Répondre mode, four sample questions as buttons; in Transcrire mode, one sentence on how to dictate. A sample that
needs an option (web search, notebooks) SHALL be shown only when that option is on. Clicking a sample SHALL ask it as a
typed question: answered, spoken and saved like any question. The empty state SHALL disappear with the first entry.

#### Scenario: Sample question
- **WHEN** a new conversation is empty in Répondre mode and the user clicks « Raconte-moi une histoire courte »
- **THEN** that question is answered and read aloud, it becomes the conversation's first entry, and the samples disappear

#### Scenario: Transcrire mode
- **WHEN** the conversation is empty in Transcrire mode
- **THEN** the pane explains that what the user says will be written here, and shows no sample questions

#### Scenario: Notebook sample hidden
- **WHEN** « Carnets NotebookLM » is off
- **THEN** no sample question mentions notebooks
