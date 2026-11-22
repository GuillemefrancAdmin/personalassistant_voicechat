# Spec Delta

## MODIFIED Requirements

### Requirement: Change the options
An agent SHALL be able to change the options a user can change in the window: mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free, the animated face, and start or stop hands-free listening. A change SHALL take effect and be remembered exactly as the same click in the window, and the window SHALL show it. An unknown option or value SHALL be rejected with a message naming it, changing nothing.

#### Scenario: Turn relay off
- **WHEN** an agent turns relay off
- **THEN** the checkbox in the window is unchecked, the next answer is made without relay, and relay is still off after a restart

#### Scenario: Unknown voice
- **WHEN** an agent selects a voice that is not offered
- **THEN** the request is rejected with a message naming the voice, and the selected voice does not change

#### Scenario: Busy
- **WHEN** an agent changes the mode while an answer is being generated
- **THEN** the change is rejected, as the mode selector is locked in the window

#### Scenario: Turn the face off
- **WHEN** an agent turns the animated face off
- **THEN** the window shows the waveform instead of the face, the state reports the face as off, and it is still off after a restart
