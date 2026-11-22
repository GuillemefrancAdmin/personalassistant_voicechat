# Spec Delta

## MODIFIED Requirements

### Requirement: Round button placement and colours
The round button SHALL sit at the bottom of the side bar, under every view; while the side bar is hidden, a smaller copy SHALL sit at the bottom of the activity bar. In hands-free mode, while listening, the round button SHALL be blue and still while waiting for speech, and green and pulsing while speech is detected; the "Je t'écoute…" status SHALL be green and the waiting status blue. Red SHALL be used only for a push-to-record recording.

#### Scenario: Waiting is not red
- **WHEN** hands-free listening is on and nobody is speaking
- **THEN** the round button is blue, not red

#### Scenario: Voice detected
- **WHEN** the user starts speaking while listening
- **THEN** the round button turns green until the end of speech

#### Scenario: Next to the face
- **WHEN** "Visage animé" is on and the side bar is shown
- **THEN** the round button is at the bottom of the side bar, and the record card holds the face alone

#### Scenario: Side bar hidden
- **WHEN** the user hides the side bar
- **THEN** a small round button at the bottom of the activity bar records or listens like the big one
