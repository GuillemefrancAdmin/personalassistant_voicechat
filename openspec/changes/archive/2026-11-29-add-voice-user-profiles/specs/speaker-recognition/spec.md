# Spec Delta

## MODIFIED Requirements

### Requirement: Profile management
The user SHALL be able to rename a profile and to delete it. Deleting SHALL ask for confirmation and SHALL remove the profile's voice print from storage, together with that person's remembered settings. If the deleted profile was the active profile, the guest SHALL become active.

#### Scenario: Rename
- **WHEN** the user renames « François » to « Frank »
- **THEN** the next recognised answer for that voice uses « Frank », without recording the voice again

#### Scenario: Delete
- **WHEN** the user deletes « Marie » and confirms
- **THEN** her profile is gone from the list and from the profile file, and her voice is no longer recognised

#### Scenario: Delete the active profile
- **WHEN** Marie is the active profile and the user deletes her voice and confirms
- **THEN** her remembered settings are removed and the guest becomes the active profile

## ADDED Requirements

### Requirement: Identification chooses the active profile
A recognised speaker SHALL become the active profile, as described by the user-profiles capability. How the name is said, and when the greeting happens, SHALL NOT change.

#### Scenario: Recognised and greeted
- **WHEN** François asks his first question after the app starts
- **THEN** François becomes the active profile, and the answer greets him by name as before
