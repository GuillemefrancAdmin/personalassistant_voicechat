# Spec Delta

## ADDED Requirements

### Requirement: Read and change the server settings
An agent SHALL be able to list the server settings (key, group, label, value in force, whether the user overrode it) and to
change or reset them with the window's rules: an invalid value SHALL refuse the whole change, naming each problem. Secret
values SHALL never be returned, only whether they are set. The state SHALL report that a restart is needed after a save, and
a save SHALL be an event.

#### Scenario: Agent changes a model
- **WHEN** an agent sets `CONTINUE_MODEL` to `other`
- **THEN** the reply says it is saved and a restart is needed, and `get_state` reports the restart as needed

#### Scenario: Agent sends an invalid value
- **WHEN** an agent sets `RELAY_MAX_WORDS` to `many`
- **THEN** the call is refused with `RELAY_MAX_WORDS must be an integer` and nothing is saved

### Requirement: Restart the app
An agent SHALL be able to restart the app with `confirm: true`, as « Redémarrer » does; the control point goes away and comes
back with the new copy.

#### Scenario: Restart without confirm
- **WHEN** an agent calls restart without `confirm: true`
- **THEN** it is refused and the app keeps running
