# Spec Delta

## MODIFIED Requirements

### Requirement: Arrêter control
An "Arrêter" button SHALL stay centred below the record card's face or waveform. It SHALL be highlighted and enabled whenever the voice is playing or pending, a replay is playing, an answer is being generated, a recording is in progress, or hands-free listening is on. Otherwise it SHALL be dimmed and disabled.

#### Scenario: Idle
- **WHEN** nothing is playing, generating, recording or listening
- **THEN** the Arrêter button is dimmed and disabled

#### Scenario: During a replay
- **WHEN** a replay is playing and nothing else is going on
- **THEN** the Arrêter button is highlighted and enabled
