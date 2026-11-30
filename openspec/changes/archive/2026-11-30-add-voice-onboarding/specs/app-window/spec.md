# Spec Delta

## MODIFIED Requirements

### Requirement: Assistant view
The side bar menu SHALL have an « Assistant » view with the assistant's details in five sections:
- **Identité:** name, sex (homme / femme), character, tu / vous, name sentence.
- **Phrases:** greeting on/off and phrases, welcome phrases.
- **Voix:** read aloud, voice, acknowledgement, expressions, chunking.
- **Affichage de la voix:** animated face or waveform, and the face model.
- **Façon de répondre:** relay, reactivity.

These details SHALL NOT also appear in Réglages. Serveur SHALL show only the computer's own values for the identity (see the next requirement but one).

#### Scenario: Voice moved
- **WHEN** the user opens Réglages
- **THEN** it no longer shows the voice, the face, the relay, the reactivity, the acknowledgement or the greeting option, which are in Assistant

#### Scenario: Voice display section
- **WHEN** the user opens Assistant
- **THEN** the face and its model are under « Affichage de la voix »

#### Scenario: Assistant's sex shown
- **WHEN** the user opens Assistant › Identité
- **THEN** it shows the assistant's sex for the active person, Homme or Femme

### Requirement: When the Assistant settings apply
In Identité, the name, the sex, the character and « tu » / « vous » SHALL apply at once, to the active person, like the Voix section; for the guest they SHALL change the computer's values. The name sentence and Phrases SHALL be saved with « Enregistrer » and applied after a restart. The other sections SHALL apply at once, to the active person.

#### Scenario: Set the character
- **WHEN** Marie is the active profile and the user writes a new character in Assistant › Identité
- **THEN** Marie's next answer follows that character, without a restart, and François's answers do not

#### Scenario: Guest's character
- **WHEN** nobody is recognised and the user changes the character
- **THEN** the computer's character changes, and people who never chose their own get it

#### Scenario: Identity shown for the active person
- **WHEN** Marie, who named her assistant Léa, becomes the active profile
- **THEN** Identité shows Léa

#### Scenario: Sex changed by hand
- **WHEN** Marie is active and the user sets the assistant's sex to Femme in Identité
- **THEN** Marie's next answer speaks of the assistant in the feminine; her built-in face is not changed by this edit

## ADDED Requirements

### Requirement: The computer's assistant defaults in Serveur
Serveur SHALL list the computer's assistant name, sex, character and « tu » or « vous » (`ASSISTANT_NAME`, `ASSISTANT_SEX`, `ASSISTANT_CHARACTER_PROMPT`, `ASSISTANT_TUTOIEMENT`) under « Assistant (valeurs de l'ordinateur) ». They SHALL be what a person who chose nothing gets when the guest chose nothing either; the guest's own choices in Assistant › Identité come before them.

#### Scenario: Defaults in Serveur
- **WHEN** the user opens Serveur
- **THEN** the group « Assistant (valeurs de l'ordinateur) » lists the four settings, and Assistant › Identité does not list them

#### Scenario: Guest's choice first
- **WHEN** nobody is recognised and the user sets the name « Jules » in Assistant › Identité while `ASSISTANT_NAME` is « Georges »
- **THEN** the guest and every person who chose no name are answered by Jules

