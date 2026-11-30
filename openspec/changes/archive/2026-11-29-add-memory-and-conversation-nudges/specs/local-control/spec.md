# Spec Delta

## ADDED Requirements

### Requirement: Relances option for an agent
`set_options` SHALL take `nudges` (true or false), changing the « Relances » toggle on the same code path. `get_state` SHALL report `nudges` and the seconds until the next relance (absent when none is planned).

#### Scenario: Agent turns relances off
- **WHEN** an agent calls `set_options` with `nudges: false`
- **THEN** the centre toggle shows off, `get_state` reports `nudges: false` and no next relance, and it is kept after a restart

### Requirement: Relance on demand and reported
A `nudge` tool SHALL say one relance now, on the same path as a timed one, or refuse naming the reason when one cannot be said (for example an answer in progress, or reading aloud off). Each relance SHALL be reported by a `nudged` event with the phrase, why it was said (`startup`, `silence` or `agent`) and whether it came from memory.

#### Scenario: Agent tries a relance
- **WHEN** an agent calls `nudge` while the app is idle with hands-free listening on
- **THEN** a relance is spoken, and a `nudged` event reports its phrase with `reason: "agent"`

#### Scenario: Refused while answering
- **WHEN** an agent calls `nudge` while an answer is being read aloud
- **THEN** the call fails naming the answer in progress, and nothing is said
