# Spec Delta

## ADDED Requirements

### Requirement: Voice list address option
An agent SHALL be able to read and change the address the voice list is read from, as an option of `set_options`,
with the same effect as editing that setting in `.env`: it takes effect for the next voice-list load and is remembered.
An empty or malformed address SHALL be rejected with a message naming it, changing nothing.

#### Scenario: Point the voice list somewhere else
- **WHEN** an agent sets the voice-list address to `http://100.105.126.85:3900` and reloads the voices
- **THEN** the voices come from that address, and it is still that address after a restart

#### Scenario: Empty address
- **WHEN** an agent sets the voice-list address to an empty value
- **THEN** the request is rejected with a message naming the option, and the address does not change

### Requirement: Speech failure through the proxy
The « Voix » checks an agent sees SHALL exercise the same path the app speaks with. When speech goes through the
LiteLLM proxy, a failed check SHALL name the proxy's answer, and `get_state` SHALL still report it in
`checksFailed` and `checksFailedNames`.

#### Scenario: Proxy up, synthesis service down
- **WHEN** an agent runs the checks while the proxy answers but cannot reach the synthesis service
- **THEN** the voice check fails with the proxy's message, `checksFailed` counts it, and its name is in
  `checksFailedNames`
