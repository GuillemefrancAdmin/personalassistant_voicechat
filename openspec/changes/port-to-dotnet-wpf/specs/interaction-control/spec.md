# Spec Delta

## Purpose

Gives the user a single, always-visible way to stop whatever the assistant is doing (voice, generation, recording, listening), so that it never talks over them or keeps working unwanted.

## ADDED Requirements

### Requirement: Arrêter control
An "Arrêter" button SHALL stay centred below the waveform and the round button. It SHALL be highlighted and enabled whenever the voice is playing or pending, an answer is being generated, a recording is in progress, or hands-free listening is on. Otherwise it SHALL be dimmed and disabled.

#### Scenario: Idle
- **WHEN** nothing is playing, generating, recording or listening
- **THEN** the Arrêter button is dimmed and disabled

### Requirement: Stop everything
Activating Arrêter, or pressing Escape while the window has focus, SHALL do all of the following:
- stop the voice and drop the rest of the current answer's speech;
- cancel the answer being generated, with its streaming card cleared and nothing added to the history;
- discard a recording in progress without submitting it, and drop a Kyutai transcription that is still finishing;
- stop hands-free listening while leaving the hands-free option selected.

#### Scenario: Stop during recording
- **WHEN** the user presses Escape while recording
- **THEN** the recording stops and is not submitted

#### Scenario: Stop while answering and listening
- **WHEN** hands-free listening is on and an answer is being generated and spoken, and the user clicks Arrêter
- **THEN** the voice goes quiet, generation is cancelled, listening stops, and the round button reads "Écouter" again

### Requirement: Status line
Below the record button, the app SHALL show one status line chosen in this order:
1. "Je t'écoute…" (speech detected)
2. a spinner with "Transcribing with Gemma 4…" (processing with Gemma), or, with Kyutai, "Kyutai finalise la transcription…" until the final text and then "Réponse en cours…" (processing)
3. a recording hint
4. "Mains libres — parle quand tu veux" (listening)
5. "Mains libres — appuie sur Écouter pour commencer l'écoute"
6. "Appuie sur Enregistrer, puis de nouveau pour envoyer"

#### Scenario: Listening idle
- **WHEN** hands-free listening is on and nobody is speaking
- **THEN** the status line reads "Mains libres — parle quand tu veux"

### Requirement: Mode lock while busy
The Transcrire/Répondre mode selector SHALL be disabled while recording or processing.

#### Scenario: Switch blocked
- **WHEN** an answer is being generated
- **THEN** the mode buttons cannot be clicked
