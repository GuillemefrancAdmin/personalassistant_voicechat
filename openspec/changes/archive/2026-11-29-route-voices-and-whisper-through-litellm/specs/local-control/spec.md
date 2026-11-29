# Spec Delta

## MODIFIED Requirements

### Requirement: Transcription option and state
`set_options` SHALL take `transcription`: "whisper" or "gemma" (case and spaces ignored), changing the window's « Transcription Whisper » option on the same code path. Any other value SHALL be refused with nothing changed. `get_state` SHALL report `transcription` and `whisperAvailable` (whether Whisper has an address: the LiteLLM proxy, or `WHISPER_URL` when set).

#### Scenario: Switch to Whisper
- **WHEN** an agent calls `set_options` with `transcription: "whisper"`
- **THEN** the option is checked in the window, remembered, and `get_state` reports `transcription: "whisper"`

#### Scenario: Whisper through the proxy
- **WHEN** `WHISPER_URL` is empty and `LITELLM_BASE_URL` is set
- **THEN** `get_state` reports `whisperAvailable: true`

#### Scenario: Unknown engine
- **WHEN** an agent calls `set_options` with `transcription: "vosk"`
- **THEN** the call fails and no option changes
