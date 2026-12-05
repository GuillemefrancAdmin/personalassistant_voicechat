# Spec Delta

## ADDED Requirements

### Requirement: Tools window reachable by an agent
`set_options` SHALL accept `tools_window` (true to open or activate Outils, false to close it) on the same path as the window. `get_state` SHALL report `toolsWindowOpen` and `toolsView` (the last selected tool, even when closed); actual opening and closing SHALL produce `tools_window_opened` and `tools_window_closed` events. Repeating an already satisfied request SHALL be safe and SHALL NOT emit a false state-change event.

#### Scenario: Open and close Tools
- **WHEN** an agent sets `tools_window` to true and then false
- **THEN** Outils opens and closes, `get_state` reflects each state, and the corresponding events are available

### Requirement: Tools navigation reachable by an agent
The existing `set_options side_view` values `server`, `diagnostics` and `journal` SHALL open Outils and select the corresponding tool. Other `side_view` values SHALL continue to navigate the main sidebar.

#### Scenario: Agent opens the log
- **WHEN** an agent sets `side_view` to `journal`
- **THEN** Outils shows Journal, `get_state` reports `toolsView` as `journal` and the unchanged main sidebar view, and a `tools_view_changed` event follows

#### Scenario: Main sidebar remains independently navigable
- **WHEN** an agent opens Journal with `side_view` and then selects `assistant` with `side_view`
- **THEN** Journal remains selected in Outils, the main sidebar shows Assistant, and `get_state` reports both views separately

#### Scenario: Existing actions still work
- **WHEN** an agent uses `check_updates`, `run_checks`, `get_log`, `set_server_settings` or `restart`
- **THEN** each action keeps its existing result, confirmation and error behavior

### Requirement: Independent navigation state and events
`get_state` SHALL report the selected tool in `toolsView`, the main sidebar view in `mainSideView`, and preserve `sideView` as the last selected logical view. A change of tool selection SHALL emit `tools_view_changed` with the selected tool and no server setting values.

#### Scenario: Selection state
- **WHEN** an agent selects `server` with `side_view`
- **THEN** `sideView` and `toolsView` both report `server`, `mainSideView` remains unchanged and `tools_view_changed` identifies the selected tool
