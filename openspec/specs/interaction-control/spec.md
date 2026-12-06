# interaction-control Specification

## Purpose
Gives the user a single, always-visible way to stop whatever the assistant is doing (voice, generation, recording, listening), so that it never talks over them or keeps working unwanted.

## Requirements

### Requirement: Arrêter control
An "Arrêter" button SHALL stay centred below the record card's face or waveform. It SHALL be highlighted and enabled whenever the voice is playing or pending, a replay is playing, an answer is being generated, a recording is in progress, or hands-free listening is on. Otherwise it SHALL be dimmed and disabled.

#### Scenario: Idle
- **WHEN** nothing is playing, generating, recording or listening
- **THEN** the Arrêter button is dimmed and disabled

#### Scenario: During a replay
- **WHEN** a replay is playing and nothing else is going on
- **THEN** the Arrêter button is highlighted and enabled

### Requirement: Stop everything
Activating Arrêter, or pressing Escape while the window has focus, SHALL do all of the following:
- stop the voice and drop the rest of the current answer's speech;
- stop a replay in progress;
- cancel the answer being generated, with its streaming card cleared and nothing added to the history;
- discard a recording in progress without submitting it;
- stop hands-free listening while leaving the hands-free option selected.

#### Scenario: Stop during recording
- **WHEN** the user presses Escape while recording
- **THEN** the recording stops and is not submitted

#### Scenario: Stop while answering and listening
- **WHEN** hands-free listening is on and an answer is being generated and spoken, and the user clicks Arrêter
- **THEN** the voice goes quiet, generation is cancelled, listening stops, and the round button reads "Écouter" again

#### Scenario: Stop a replay
- **WHEN** a conversation is being replayed with "Tout lire" and the user presses Escape
- **THEN** the replay stops and the remaining entries are not played

### Requirement: Status line
Below the record button, the app SHALL show one status line, in French and in sentence case, chosen in this order:
1. "Je t'écoute…" (speech detected)
2. a spinner with "Transcription en cours…" (processing)
3. a recording hint
4. "Mains libres — parle quand tu veux" (listening)
5. "Mains libres — appuie sur Écouter pour commencer l'écoute"
6. "Appuie sur Enregistrer, puis de nouveau pour envoyer"

#### Scenario: Listening idle
- **WHEN** hands-free listening is on and nobody is speaking
- **THEN** the status line reads "Mains libres — parle quand tu veux"

#### Scenario: Processing in French
- **WHEN** a recording is being processed
- **THEN** the status line shows the spinner with "Transcription en cours…"

### Requirement: Mode lock while busy
The Transcrire/Répondre mode selector SHALL be disabled while recording or processing.

#### Scenario: Switch blocked
- **WHEN** an answer is being generated
- **THEN** the mode buttons cannot be clicked
