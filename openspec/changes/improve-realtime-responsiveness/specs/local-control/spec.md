# local-control delta

## ADDED Requirements

### Requirement: Reactivity setting reachable by an agent
The « Réactivité » choice SHALL be a remembered setting readable in `get_state` and changeable with `set_options` (values `rapide`, `equilibre`, `qualite`). An unknown or empty value SHALL be refused, naming the option. The window's control SHALL change on the same code path as the agent's.

#### Scenario: Agent sets Rapide
- **WHEN** an agent calls `set_options` with `reactivity: "rapide"`
- **THEN** the window's « Réactivité » shows Rapide, `get_state` reports `"reactivity": "rapide"`, and the next answer uses the fast pause and speculative continuation

#### Scenario: Agent sees whether the relay speculates
- **WHEN** an agent calls `get_state`
- **THEN** it reports `relayStartMs` (the relay model's recent median time to first token, null before its first answer) and `speculating` (whether the next relay answer opens its continuation early)

#### Scenario: Bad value refused
- **WHEN** an agent calls `set_options` with `reactivity: "turbo"`
- **THEN** the call fails naming `reactivity`, and the setting is unchanged
