# answer-playback delta

## ADDED Requirements

### Requirement: First audio plays as soon as it arrives
With a chunking strategy that sends the first chunk early ("Phrase par phrase" or "1re phrase + reste"), the app SHALL schedule and start playing the first chunk's audio as soon as it arrives, while later chunks of the same answer are still being synthesized. The app SHALL NOT wait for a second request to complete before starting playback.

#### Scenario: Playback starts on one chunk
- **WHEN** the first sentence's audio has arrived and the second synthesis request is still in flight
- **THEN** the first sentence is already audible, and the second plays after it when its audio arrives

#### Scenario: Relay gap covered by queued audio
- **WHEN** the relay continuation stalls for 2 s while the opener's chunks are still playing
- **THEN** the voice keeps playing the queued opener chunks through the stall without restarting the output
