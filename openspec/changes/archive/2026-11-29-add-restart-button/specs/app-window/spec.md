# Spec Delta

## ADDED Requirements

### Requirement: Restart from the side bar
The side bar's Outils menu SHALL have « Redémarrer l'application ». It SHALL start a new copy of the app and end this one, without a confirmation. The new copy SHALL start as opening the app does: the guest is the active profile, and the greeting is said.

#### Scenario: Restart to test recognition
- **WHEN** François, whose voice is enrolled, clicks « Redémarrer l'application » and then asks a question aloud
- **THEN** the app starts again with « Invité » active, says the greeting, and François's question makes him the active profile
