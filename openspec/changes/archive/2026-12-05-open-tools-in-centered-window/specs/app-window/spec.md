# Spec Delta

## ADDED Requirements

### Requirement: Separate Tools window
Clicking the main window's wrench SHALL open a separate, non-modal « Outils » window centered over the main window. The main window SHALL remain usable. Only one Tools window SHALL exist; clicking the wrench again SHALL bring it to the front.

#### Scenario: Open and reopen Tools
- **WHEN** the user clicks the wrench and then clicks it again while Outils is open
- **THEN** one Outils window is shown, centered over the main window when first opened, and the second click activates it without creating another

#### Scenario: Close Tools
- **WHEN** the user closes Outils
- **THEN** the main window remains open and the assistant continues its current activity

#### Scenario: Owner hidden or closed
- **WHEN** the main window is hidden to the notification area or the application quits
- **THEN** Outils does not remain as an orphan window, and restoring the app makes its windows usable again

### Requirement: Tools window navigation
The Tools window SHALL have a left-hand menu with « Serveur », « Vérifications », « Journal », « Vérifier les mises à jour » and « Redémarrer l'application ». Selecting a view SHALL display it to the right and mark it selected; the last two entries SHALL run their existing actions. Menu items SHALL be keyboard accessible and remain usable at supported window sizes.

#### Scenario: Change tool without replacing the conversation
- **WHEN** the user selects « Journal » and then « Vérifications » in Outils
- **THEN** the selected tool is shown to the right of the menu and the main window retains its conversation and selected sidebar view

#### Scenario: Check for updates
- **WHEN** the user selects « Vérifier les mises à jour » in Outils
- **THEN** the existing manual check runs and Outils shows progress and the outcome without installing automatically

## MODIFIED Requirements

### Requirement: Restart from the side bar
The Outils window's left menu SHALL have « Redémarrer l'application ». It SHALL start a new copy of the app and end this one, without a confirmation. The new copy SHALL start as opening the app does: the guest is the active profile, and the greeting is said.

#### Scenario: Restart to test recognition
- **WHEN** François, whose voice is enrolled, clicks « Redémarrer l'application » and then asks a question aloud
- **THEN** the app starts again with « Invité » active, says the greeting, and François's question makes him the active profile
