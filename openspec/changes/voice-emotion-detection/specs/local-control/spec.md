## ADDED Requirements

### Requirement: Voice emotion detection through the control point
`set_options` SHALL accept `detect_voice_emotion`, the window's option on the same code path, shared by the computer.
`get_state` SHALL report `detectVoiceEmotion`, `voiceEmotionAvailable` and, when unavailable, the reason. The `speaker` event
and the answer stats SHALL give the emotion heard and its score.

#### Scenario: Agent reads the emotion heard
- **WHEN** a spoken question in a sad voice is answered
- **THEN** the `speaker` event and the answer stats carry `voice_emotion` « triste » with its score

#### Scenario: Agent turns detection off
- **WHEN** an agent calls `set_options` with `detect_voice_emotion: false`
- **THEN** the option is off and remembered, and later answers carry no voice hint
