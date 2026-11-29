# Spec Delta

## MODIFIED Requirements

### Requirement: Restart the app
An agent SHALL be able to restart the app with `confirm: true`. Without `greet` it restarts as « Redémarrer » in Serveur does, with no greeting; with `greet: true` it restarts as « Redémarrer l'application » does, and the greeting is said. The control point goes away and comes back with the new copy.

#### Scenario: Restart without confirm
- **WHEN** an agent calls restart without `confirm: true`
- **THEN** it is refused and the app keeps running

#### Scenario: Restart with the greeting
- **WHEN** an agent calls restart with `confirm: true` and `greet: true`
- **THEN** the new copy of the app says the greeting, and its `greeted` event carries the phrase
