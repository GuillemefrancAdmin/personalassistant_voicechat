# Spec Delta

## ADDED Requirements

### Requirement: Assistant view
The side bar menu SHALL have an « Assistant » view with the assistant's details in five sections:
- **Identité:** name, character, tu / vous, name sentence.
- **Phrases:** greeting on/off and phrases, welcome phrases.
- **Voix:** read aloud, voice, acknowledgement, expressions, chunking.
- **Visage:** face and model.
- **Façon de répondre:** relay, reactivity.

These details SHALL NOT also appear in Réglages or Serveur.

#### Scenario: Voice moved
- **WHEN** the user opens Réglages
- **THEN** it no longer shows the voice, the face, the relay, the reactivity, the acknowledgement or the greeting option, which are in Assistant

### Requirement: When the Assistant settings apply
Identité and Phrases SHALL be saved with « Enregistrer » and applied after a restart. The other sections SHALL apply at once, to the active person.

#### Scenario: Set the character
- **WHEN** the user opens Assistant, writes a new character, clicks « Enregistrer » and restarts
- **THEN** the answers follow that character
