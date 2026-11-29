# Spec Delta

## MODIFIED Requirements

### Requirement: Settings sources and precedence
The app SHALL read its settings from process environment variables, from a `.env` file in the application directory, and
from the user's overrides file `settings.env` in the app's data folder (`%APPDATA%\PersonalAssistantVoiceChat`).
Values in `.env` SHALL override environment variables, and values in `settings.env` SHALL override both. A missing file
SHALL NOT be an error.

#### Scenario: .env wins
- **WHEN** the environment has `LITELLM_MODEL=a` and `.env` has `LITELLM_MODEL=b`
- **THEN** the app uses model `b`

#### Scenario: The user's override wins
- **WHEN** `.env` has `LITELLM_MODEL=b` and `settings.env` has `LITELLM_MODEL=c`
- **THEN** the app uses model `c`, and still does after a reinstall replaces `.env`

### Requirement: Active configuration shown
The Serveur view of the side bar SHALL list every setting, grouped, with its French label and the value in force, and SHALL
let the user edit it with an editor fitting its kind. API keys and the control token SHALL be masked until the user asks to
show them.

#### Scenario: Keys hidden
- **WHEN** the user opens the Serveur view with `LITELLM_API_KEY` set
- **THEN** the key's value is not displayed until « Afficher » is pressed

## ADDED Requirements

### Requirement: Edit the server settings
« Enregistrer » SHALL check the edited settings with the startup rules and SHALL refuse the save when any is invalid, naming
each problem and writing nothing. A valid save SHALL write the edited values to `settings.env`. « Rétablir » on a setting
SHALL remove its override. The view SHALL say a restart is needed to apply saved changes, and « Redémarrer » SHALL restart
the app.

#### Scenario: Invalid address refused
- **WHEN** the user sets `LITELLM_BASE_URL` to `localhost:4000` and presses « Enregistrer »
- **THEN** the view says `LITELLM_BASE_URL must be an absolute http(s) URL` and `settings.env` is unchanged

#### Scenario: Applied after a restart
- **WHEN** the user saves `CONTINUE_MODEL=other` and presses « Redémarrer »
- **THEN** the app comes back with `other` as its continuation model
