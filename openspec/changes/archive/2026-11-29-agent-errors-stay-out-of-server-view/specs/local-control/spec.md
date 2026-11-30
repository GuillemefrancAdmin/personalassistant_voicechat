# Spec Delta

## ADDED Requirements

### Requirement: Agent's refused server settings stay out of the window
When an agent's `set_server_settings` is refused, its problems SHALL be returned to the agent only, and the Serveur view SHALL NOT show them. Problems of a save made in the window SHALL still be shown there.

#### Scenario: Agent sends an unknown setting
- **WHEN** an agent calls `set_server_settings` with a key that is not a setting of the app
- **THEN** the call fails naming it, and the Serveur view shows no error
