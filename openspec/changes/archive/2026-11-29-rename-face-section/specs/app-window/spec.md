# Spec Delta

## MODIFIED Requirements

### Requirement: Assistant view
The side bar menu SHALL have an « Assistant » view with the assistant's details in five sections:
- **Identité:** name, character, tu / vous, name sentence.
- **Phrases:** greeting on/off and phrases, welcome phrases.
- **Voix:** read aloud, voice, acknowledgement, expressions, chunking.
- **Affichage de la voix:** animated face or waveform, and the face model.
- **Façon de répondre:** relay, reactivity.

These details SHALL NOT also appear in Réglages or Serveur.

#### Scenario: Voice moved
- **WHEN** the user opens Réglages
- **THEN** it no longer shows the voice, the face, the relay, the reactivity, the acknowledgement or the greeting option, which are in Assistant

#### Scenario: Voice display section
- **WHEN** the user opens Assistant
- **THEN** the face and its model are under « Affichage de la voix »
