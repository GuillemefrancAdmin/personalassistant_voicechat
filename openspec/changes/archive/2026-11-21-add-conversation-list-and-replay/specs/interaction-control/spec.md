# Spec Delta

## MODIFIED Requirements

### Requirement: Arrêter control
An "Arrêter" button SHALL stay centred below the waveform and the round button. It SHALL be highlighted and enabled whenever the voice is playing or pending, a replay is playing, an answer is being generated, a recording is in progress, or hands-free listening is on. Otherwise it SHALL be dimmed and disabled.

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
