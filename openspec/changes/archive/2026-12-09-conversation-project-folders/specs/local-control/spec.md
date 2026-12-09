# Spec Delta

## ADDED Requirements

### Requirement: Projects root through the control point
`set_options` SHALL accept `projects_root` as an absolute existing directory, or an empty string to unset it, on the same path as the window setting. `get_state` SHALL report the current root. Invalid paths SHALL be refused without changing the setting.

#### Scenario: Set root
- **WHEN** an agent sets `projects_root` to an existing absolute directory
- **THEN** the setting is remembered and `get_state` reports it

#### Scenario: Invalid root
- **WHEN** an agent sets `projects_root` to a relative or nonexistent path
- **THEN** the call is refused and the previous root remains set

### Requirement: Manage conversation projects through the control point
An agent SHALL be able to list known projects, create a named project for the current conversation and add the current conversation to a known project, using arguments instead of dialogs. These routes SHALL use the same validation, persistence and refusals as the spoken flow.

#### Scenario: Create a project
- **WHEN** an agent creates project « Jardin » with a configured root
- **THEN** the result gives the project identity and location and the current conversation is documented there

#### Scenario: Existing folder
- **WHEN** an agent requests a project whose folder already exists
- **THEN** the call is refused and the folder remains unchanged

### Requirement: Follow conversation projects
`get_state` SHALL report the current conversation's project, if any, and whether a project-name prompt is pending. Events SHALL report project creation, association and save failures with the relevant conversation and project identifiers.

#### Scenario: Follow a project creation
- **WHEN** the user names a project after the assistant's prompt
- **THEN** an agent observing events sees its creation and association, and `get_state` reports the project
