# Spec Delta

## ADDED Requirements

### Requirement: Assistant view for an agent
`set_options side_view` SHALL accept "assistant" (case and spaces ignored), which opens the Assistant view. The character and tu / vous settings SHALL be reachable through `get_server_settings` and `set_server_settings`, like the other server settings.

#### Scenario: Agent opens the view
- **WHEN** an agent calls `set_options` with `side_view: "assistant"`
- **THEN** the side bar shows the Assistant view, and `get_state` reports `sideView: "assistant"`

#### Scenario: Agent sets the character
- **WHEN** an agent calls `set_server_settings` with `ASSISTANT_CHARACTER_PROMPT`
- **THEN** the value is saved and applies after a restart
