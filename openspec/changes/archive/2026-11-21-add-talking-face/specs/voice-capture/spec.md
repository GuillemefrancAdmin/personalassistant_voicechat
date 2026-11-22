# Spec Delta

## MODIFIED Requirements

### Requirement: Round button placement and colours
The round button SHALL sit to the right of the record card's centre (the face, or the level waveform when the face is off), with the Arrêter button centred below them. In hands-free mode, while listening, the round button SHALL be blue and still while waiting for speech, and green and pulsing while speech is detected; the "Je t'écoute…" status SHALL be green and the waiting status blue. Red SHALL be used only for a push-to-record recording.

#### Scenario: Waiting is not red
- **WHEN** hands-free listening is on and nobody is speaking
- **THEN** the round button is blue, not red

#### Scenario: Voice detected
- **WHEN** the user starts speaking while listening
- **THEN** the round button turns green until the end of speech

#### Scenario: Next to the face
- **WHEN** "Visage animé" is on
- **THEN** the round button is on the right of the face

### Requirement: Level waveform
The app SHALL show a 32-bar level visualization that follows the microphone while recording or listening. With "Visage animé" off, it SHALL fill the record card's centre and show an idle gentle wave otherwise. With the face on, it SHALL be shown small under the face only while recording or while speech is detected, and hidden otherwise.

#### Scenario: Waveform follows the mic
- **WHEN** the user is recording and speaks
- **THEN** the bars move with the input level

#### Scenario: Under the face
- **WHEN** "Visage animé" is on and the user records a question
- **THEN** a small waveform under the face follows the microphone, and it disappears when the recording ends
