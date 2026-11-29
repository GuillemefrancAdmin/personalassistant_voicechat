# speech-transcription delta

## ADDED Requirements

### Requirement: Early transcript reused
When a hands-free recording ends with no speech after its early transcript was started (see voice-capture, Turn ending), the app SHALL use that transcript as the question instead of transcribing the recording again, waiting for it if it is still running. If it failed, the recording SHALL be transcribed as before. Only one early transcription SHALL run at a time per recording.

#### Scenario: Transcript ready at submission
- **WHEN** the early transcript finished 300 ms into a 650 ms pause
- **THEN** the question appears at submission with no further transcription request, and the stats show `question_ms` as the time left to wait (0 here)

#### Scenario: Early transcript failed
- **WHEN** the early transcription request fails
- **THEN** the full recording is transcribed at submission as before

#### Scenario: Several pauses in one question
- **WHEN** the user pauses twice before the end, each time resuming before the pause ends
- **THEN** each pause starts at most one early transcription, and the one used is from the final pause
