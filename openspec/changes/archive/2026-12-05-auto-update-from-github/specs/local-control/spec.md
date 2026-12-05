# Spec Delta

## ADDED Requirements

### Requirement: Updates option and state
An agent SHALL be able to read and change « Vérifier les mises à jour » through the `set_options` option `auto_update`, with the same effect and memory as the checkbox. `get_state` SHALL report the option, the running version, the last check (time and outcome) and the update ready to install (its version), or none.

#### Scenario: Turn checks off
- **WHEN** an agent sets `auto_update` to false
- **THEN** the checkbox is unchecked, no check runs on its own, and it is still off after a restart

#### Scenario: Update in the state
- **WHEN** the 0.1.46 installer has been downloaded and verified
- **THEN** `get_state` reports `update_ready` = "0.1.46" and an `update_available` event was sent with that version

### Requirement: Check and install updates
`check_updates` SHALL run a check at once, as « Vérifier maintenant », and return its outcome. `install_update` SHALL need `confirm: true` and do what « Mettre à jour » does: wait for a quiet moment, start the installer and quit, after an `update_installing` event and an answer. Without an update ready, it SHALL be refused with that reason.

#### Scenario: Install through the agent
- **WHEN** an agent calls `install_update` with `confirm: true` while 0.1.46 is ready
- **THEN** it receives an answer and an `update_installing` event, the app closes, and 0.1.46 starts by itself

#### Scenario: Nothing to install
- **WHEN** an agent calls `install_update` with no update ready
- **THEN** the call is refused with « aucune mise à jour prête »
