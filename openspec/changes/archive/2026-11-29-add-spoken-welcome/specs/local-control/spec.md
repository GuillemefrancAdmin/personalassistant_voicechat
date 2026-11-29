# Spec Delta

## ADDED Requirements

### Requirement: Welcome reported to an agent
A `welcomed` event SHALL report each spoken welcome, with the person's id, first name and the phrase.

#### Scenario: Agent follows a welcome
- **WHEN** an enrolled voice is recognised on a question asked through `ask_audio`
- **THEN** a `welcomed` event with that name and phrase comes before the question's `completed` event
