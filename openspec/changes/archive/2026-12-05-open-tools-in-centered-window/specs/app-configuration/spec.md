# Spec Delta

## MODIFIED Requirements

### Requirement: Active configuration shown
The Serveur view in the Tools window SHALL list every setting, grouped, with its French label and the value in force, and SHALL
let the user edit it with an editor fitting its kind. API keys and the control token SHALL be masked until the user asks to
show them.

#### Scenario: Keys hidden
- **WHEN** the user opens the Serveur view with `LITELLM_API_KEY` set
- **THEN** the key's value is not displayed until « Afficher » is pressed

## ADDED Requirements

### Requirement: Keep pending server edits while navigating Tools
Switching tools or closing and reopening the Tools window SHALL retain unsaved server edits for the running app. The existing « Enregistrer » and « Annuler » actions SHALL remain responsible for saving and discarding them.

#### Scenario: Return to an unsaved edit
- **WHEN** the user edits a server setting, selects Journal, closes Outils and reopens Serveur
- **THEN** the edit is still present and has not been saved until the user presses « Enregistrer »
