# Spec Delta

## ADDED Requirements

### Requirement: Check for updates from Tools
The left menu of the « Outils » window SHALL offer « Vérifier les mises à jour ». Activating it SHALL run the same manual check as « Vérifier maintenant » in Réglages, even when automatic checks are off. Outils SHALL show progress while checking and the outcome after the check.

#### Scenario: An update is ready
- **WHEN** the user checks from Outils and a newer release is downloaded and verified
- **THEN** Outils reports the ready version and the existing update banner offers installation without installing it automatically

#### Scenario: Already current
- **WHEN** the user checks from Outils and the running version is current
- **THEN** Outils reports « À jour »

#### Scenario: Missing token or failed check
- **WHEN** the user checks from Outils without an update token or the check fails
- **THEN** Outils shows the reason and does not report success

#### Scenario: Checking in progress
- **WHEN** a check is running
- **THEN** Outils shows that verification is in progress rather than presenting a previous outcome as the new result
