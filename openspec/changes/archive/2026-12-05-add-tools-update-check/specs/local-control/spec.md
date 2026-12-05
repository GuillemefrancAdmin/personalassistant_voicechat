# Spec Delta

## ADDED Requirements

### Requirement: Tools update check reachable by an agent
An agent SHALL be able to perform the Outils update check with the existing `check_updates` tool on the same update-checking path. The result SHALL report the outcome or reason for failure, and the update state and events SHALL remain available to the agent.

#### Scenario: Agent checks for an update
- **WHEN** an agent calls `check_updates` and a newer release is verified
- **THEN** the tool reports the ready version, the update state and event reflect it, and the window offers installation for approval

#### Scenario: Agent checks without a token
- **WHEN** an agent calls `check_updates` without a configured update token
- **THEN** the tool reports that checks are not configured and does not claim that the app is up to date
