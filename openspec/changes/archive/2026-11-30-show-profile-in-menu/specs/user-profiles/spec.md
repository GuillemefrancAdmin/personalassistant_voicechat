# Spec Delta

## ADDED Requirements

### Requirement: Active profile in the bottom menu
The bottom menu of the side bar SHALL start with the active profile, above « Assistant »: its first name, or « Invité », updated at every switch. Clicking it SHALL unfold « Invité » and the recognised voices just above it, and picking one SHALL make it the active profile, as the top chip's menu does, and fold the menu.

#### Scenario: Shown above Assistant
- **WHEN** François is recognised
- **THEN** the bottom menu shows « François » above « Assistant »

#### Scenario: Pick from the bottom menu
- **WHEN** the user clicks the profile in the bottom menu and picks « Invité »
- **THEN** the guest becomes the active profile, the bottom menu shows « Invité », and the choices fold
