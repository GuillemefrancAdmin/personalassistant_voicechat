# local-control delta

## ADDED Requirements

### Requirement: Acknowledgement setting reachable by an agent
« Accusé de réception » SHALL be readable in `get_state` as `acknowledge` (true/false) and changeable with `set_options acknowledge`, on the same code path as the window's toggle, and remembered the same way.

#### Scenario: Agent turns it off
- **WHEN** an agent calls `set_options` with `acknowledge: false`
- **THEN** the window's toggle is off, `get_state` reports `"acknowledge": false`, and the next hands-free question plays no acknowledgement

#### Scenario: Bad value refused
- **WHEN** an agent calls `set_options` with `acknowledge: "souvent"`
- **THEN** the call fails naming `acknowledge`, and the setting is unchanged

### Requirement: Turn-taking reported to an agent
`get_state` SHALL report `echoGainDb` (the learned echo estimate, absent when unknown). The event stream SHALL send `speech_rejected_echo` (with the heard text) when a recording is dropped as echo, `pause_adjusted` (with `reason` `finished` or `continues` and the pause in ms) when an early transcript changes the pause, and `acknowledged` (with the phrase) when an acknowledgement plays.

#### Scenario: Agent follows an echo rejection
- **WHEN** the assistant hears its own voice and drops the recording
- **THEN** an agent following events receives `speech_rejected_echo` with the transcript, and no `question` event

#### Scenario: Agent follows a shortened pause
- **WHEN** an early transcript ends in a finished sentence
- **THEN** an agent receives `pause_adjusted` with `reason: "finished"` before `speech_ended`
