# Spec Delta

## MODIFIED Requirements

### Requirement: Hands-free mode selection
A "Mains libres (détection de la voix)" option SHALL choose hands-free mode. It SHALL be on by default and remembered. Turning it on relabels the round button "Écouter". When the app starts with hands-free mode on, listening SHALL start at once; a missing microphone SHALL show its error and leave listening off. Pressing "Écouter" SHALL start listening, and pressing it again (now labelled "Arrêter") SHALL stop listening. Turning the option on during a push-to-record recording SHALL stop and submit that recording.

#### Scenario: First start on a new PC
- **WHEN** the app starts for the first time, with no saved preferences
- **THEN** hands-free mode is on and the app is listening, without pressing "Écouter"

#### Scenario: App starts with hands-free remembered
- **WHEN** the app starts with hands-free mode on from a previous run
- **THEN** listening starts at once

#### Scenario: Hands-free turned off is remembered
- **WHEN** the user turns hands-free off and restarts the app
- **THEN** the round button reads "Enregistrer" and the microphone stays closed

#### Scenario: Toggle listening
- **WHEN** the user presses "Écouter" and later presses the button again
- **THEN** listening starts and then stops, and the hands-free option stays on
