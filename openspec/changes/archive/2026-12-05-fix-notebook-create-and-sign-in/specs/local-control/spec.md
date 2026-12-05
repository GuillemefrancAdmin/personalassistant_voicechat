# Spec Delta

## ADDED Requirements

### Requirement: Cancel the notebook Google sign-in from an agent
`google_sign_in` with `cancel: true` SHALL stop a running sign-in, as « Annuler » does, without needing `confirm`. It SHALL return `cancelled` when one was running and `none_running` otherwise.

#### Scenario: Agent cancels
- **WHEN** a sign-in is running and an agent calls `google_sign_in` with `cancel: true`
- **THEN** the sign-in stops, the call returns `cancelled`, and `notebooks_sign_in_ended` reports `cancelled`

#### Scenario: Nothing to cancel
- **WHEN** no sign-in is running and an agent calls `google_sign_in` with `cancel: true`
- **THEN** the call returns `none_running` and nothing opens

## MODIFIED Requirements

### Requirement: Google sign-in for notebooks reachable by an agent
An agent SHALL be able to start the notebook Google sign-in with `google_sign_in`, which needs `confirm: true` and follows the same path as « Se connecter à Google ». It SHALL return the outcome: `restored`, `tool_missing`, `cancelled`, `timeout`, `invalid`, `not_shared` or `failed`, with a French message.

#### Scenario: Agent restores the login
- **WHEN** `get_state` reports `notebooks_auth: "expired"` and an agent calls `google_sign_in` with `confirm: true`, and the user signs in
- **THEN** the result is `restored`, `notebooks_auth` becomes `ok`, and `notebooks_sign_in_ended` reports `restored`

#### Scenario: Confirmation required
- **WHEN** an agent calls `google_sign_in` without `confirm: true`
- **THEN** the call is refused and no browser opens

#### Scenario: Sign-in already running
- **WHEN** an agent calls `google_sign_in` while a sign-in is in progress
- **THEN** it joins that sign-in and returns its outcome, without opening a second browser
