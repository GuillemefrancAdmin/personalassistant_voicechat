## MODIFIED Requirements

### Requirement: Faint recordings dropped
A recording SHALL be submitted only if it spends at least 250 ms at a voice's level: frames at or above `VAD_MIN_VOICE_DB` (default -42 dBFS, from -90 to 0), preroll included. Fainter recordings SHALL be dropped as too quiet, because Gemma makes up a sentence for them, and SHALL never confirm a barge-in. The last one dropped SHALL be saved as `last-dropped.wav` for diagnosis.

#### Scenario: Faint sound dropped
- **WHEN** a gated headset picks up 1.5 s of sound at about -46 dBFS, with at most a 192 ms click at -30 dBFS, and nobody speaks
- **THEN** nothing is submitted, `app.log` says `vad: too quiet, dropped` and the sound is saved as `last-dropped.wav`

#### Scenario: Short word sent
- **WHEN** the user says « Oui » (about 400 ms at -42 dBFS or louder)
- **THEN** the recording is submitted

#### Scenario: Quieter evening
- **WHEN** the user's voice peaks at only -32 to -38 dBFS for 2 s
- **THEN** the recording is submitted

#### Scenario: Faint microphone
- **WHEN** `VAD_MIN_VOICE_DB=-49` and the user's voice stays near -46 dBFS
- **THEN** the recording is submitted

#### Scenario: Faint sound during an answer
- **WHEN** the assistant is reading an answer and a faint sound at about -46 dBFS lasts 1.5 s
- **THEN** the speech is never confirmed and the answer keeps playing
