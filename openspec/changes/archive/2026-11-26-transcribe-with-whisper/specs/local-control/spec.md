## ADDED Requirements

### Requirement: Transcription option and state
`set_options` SHALL take `transcription`: "whisper" or "gemma" (case and spaces ignored), changing the window's « Transcription Whisper large-v3 » option on the same code path. Any other value SHALL be refused with nothing changed. `get_state` SHALL report `transcription` and `whisperAvailable` (whether `WHISPER_URL` is set).

#### Scenario: Switch to Whisper
- **WHEN** an agent calls `set_options` with `transcription: "whisper"`
- **THEN** the option is checked in the window, remembered, and `get_state` reports `transcription: "whisper"`

#### Scenario: Unknown engine
- **WHEN** an agent calls `set_options` with `transcription: "vosk"`
- **THEN** the call fails and no option changes
