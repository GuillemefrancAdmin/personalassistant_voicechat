## MODIFIED Requirements

### Requirement: Live events
The app SHALL keep at least the 1,000 most recent events, numbered in order: question, answer text, searches, speaker identified, answer completed (with stats) or failed, voice started and stopped, hands-free and speech detection changes, replay started and stopped, conversation opened and deleted, recognised voices changed, and errors shown. A dropped recording SHALL tell why: too short, or too quiet (it never reached a voice's level). An agent SHALL be able to read the events after a given number and wait up to a given time for new ones.

#### Scenario: Follow an answer
- **WHEN** an agent reads the events after the last number it saw, with a wait, while an answer streams
- **THEN** it receives the answer text in order as it arrives, then the completion with its stats

#### Scenario: Too old
- **WHEN** an agent asks for events after a number that is no longer kept
- **THEN** it receives the oldest kept events and is told that some were missed

#### Scenario: User opens a conversation
- **WHEN** the user clicks another conversation in the list
- **THEN** a conversation opened event with its id follows

#### Scenario: Faint sound dropped
- **WHEN** hands-free listening picks up a faint sound that never reaches a voice's level
- **THEN** a `speech_dropped` event with reason `too_quiet` follows, and nothing is sent to the model
