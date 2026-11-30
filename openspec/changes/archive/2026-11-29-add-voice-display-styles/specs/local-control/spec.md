# Spec Delta

## ADDED Requirements

### Requirement: Voice display options
`set_options` SHALL take `voice_display` ("face", "eye", "orb", "ring" or "waveform") and `voice_display_color` ("auto", "red", "amber", "blue", "violet" or "green"), case and spaces ignored, changing the window's choice for the active person on the same code path. Any other value SHALL be refused with nothing changed. `get_state` SHALL report `voiceDisplay`, `voiceDisplayOptions`, `voiceDisplayColor` and `voiceDisplayColorOptions`.

#### Scenario: Agent chooses the orb
- **WHEN** an agent calls `set_options` with `voice_display: "orb"` and `voice_display_color: "violet"`
- **THEN** the window shows a violet orb, `get_state` reports `voiceDisplay: "orb"`, `voiceDisplayColor: "violet"` and `face: false`, and both are kept after a restart

#### Scenario: Unknown style
- **WHEN** an agent calls `set_options` with `voice_display: "hologram"`
- **THEN** the call fails naming `voice_display` and its accepted values, and nothing changes

### Requirement: Face option kept
The `face` option SHALL keep working: true chooses "face", false chooses "waveform". `face` in the state SHALL be true exactly when the style is "face".

#### Scenario: Old face option
- **WHEN** an agent calls `set_options` with `face: true` while the style is "ring"
- **THEN** the style becomes "face"
