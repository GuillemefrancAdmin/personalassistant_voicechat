## ADDED Requirements

### Requirement: Conversation emotion through the control point
`set_options` SHALL accept `voice_emotion` (the window's option, on the same code path, belonging to the active person).
`get_state` SHALL report `voiceEmotion` and `emotion`, the current conversation's emotion. An `emotion_changed` event SHALL
be raised when a conversation's emotion changes. Each `get_history` entry SHALL give the `emotion` its answer was spoken with.

#### Scenario: Agent follows the emotion
- **WHEN** an agent asks a sad question with `ask_text` and then calls `get_state`
- **THEN** `emotion` is the emotion the model chose (for example compatissant), and an `emotion_changed` event was raised

#### Scenario: Agent turns the option off
- **WHEN** an agent calls `set_options` with `voice_emotion: false`
- **THEN** the option is off and remembered for the active person, and the next answers carry no emotion
