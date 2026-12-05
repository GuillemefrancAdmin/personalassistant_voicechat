# Spec Delta

## ADDED Requirements

### Requirement: Google sign-in for notebooks reachable by an agent
An agent SHALL be able to start the notebook Google sign-in with `google_sign_in`, which needs `confirm: true` and follows the same path as « Se connecter à Google ». It SHALL return the outcome: `restored`, `tool_missing`, `cancelled`, `timeout`, `proxy_refused` or `failed`, with a French message.

#### Scenario: Agent restores the login
- **WHEN** `get_state` reports `notebooks_auth: "expired"` and an agent calls `google_sign_in` with `confirm: true`, and the user signs in
- **THEN** the result is `restored`, `notebooks_auth` becomes `ok`, and `notebooks_sign_in_ended` reports `restored`

#### Scenario: Confirmation required
- **WHEN** an agent calls `google_sign_in` without `confirm: true`
- **THEN** the call is refused and no browser opens

#### Scenario: Sign-in already running
- **WHEN** an agent calls `google_sign_in` while a sign-in is in progress
- **THEN** it joins that sign-in and returns its outcome, without opening a second browser

### Requirement: Notebook sign-in state and events
`get_state` SHALL report `notebooks_auth` (`ok`, `expired` or `signing_in`). The app SHALL emit `notebooks_auth_expired` when the login becomes expired, and `notebooks_sign_in_started` and `notebooks_sign_in_ended` (with the outcome) around a sign-in. No event or result SHALL contain cookie values.

#### Scenario: Expiry observed
- **WHEN** the notebook list starts failing with an expired login
- **THEN** `notebooks_auth_expired` is emitted once and `get_state` reports `notebooks_auth: "expired"`
