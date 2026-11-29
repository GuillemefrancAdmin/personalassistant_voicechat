# local-control delta

## ADDED Requirements

### Requirement: Show, hide and quit the window
An agent SHALL be able to show and activate the window (`show_window`), hide it to the notification area (`hide_window`, even when the setting is off), and quit the app (`quit`), on the same code paths as the notification-area menu. `quit` SHALL be refused unless it is called with `confirm: true`.

#### Scenario: Agent brings the window back
- **WHEN** the window is hidden and an agent calls `show_window`
- **THEN** the window comes back in front and `get_state` reports `"windowVisible": true`

#### Scenario: Quit without confirmation refused
- **WHEN** an agent calls `quit` without `confirm: true`
- **THEN** the call fails naming `confirm`, and the app keeps running

#### Scenario: Quit confirmed
- **WHEN** an agent calls `quit` with `confirm: true`
- **THEN** the call answers first, then the app ends as with « Quitter »

### Requirement: Notification-area option and window state
`get_state` SHALL report `windowVisible` and `minimizeToTray`. `set_options minimize_to_tray` SHALL change « Réduire dans la zone de notification » on the same code path as the window, remembered the same way.

#### Scenario: Agent turns the setting off
- **WHEN** an agent calls `set_options` with `minimize_to_tray: false`
- **THEN** `get_state` reports `"minimizeToTray": false`, the Réglages option is off, and closing the window quits the app
