# Spec Delta

## ADDED Requirements

### Requirement: Spoken welcome on recognition
When the speaker of a Répondre question is recognised and has not been welcomed since the app started or since another person was welcomed, the assistant SHALL say a welcome with that person's first name before the answer, in that person's voice. The window SHALL show the same welcome as a notice; when reading aloud is off, only the notice SHALL be shown.

#### Scenario: Recognised after launch
- **WHEN** François, whose voice is enrolled, asks his first question after the app starts
- **THEN** the assistant says a welcome such as « Content de te revoir, François ! » before the answer, and the window shows it

#### Scenario: Same person again
- **WHEN** François asks a second question right after the first
- **THEN** no welcome is said

#### Scenario: Another person
- **WHEN** Marie asks a question after François was welcomed
- **THEN** Marie is welcomed by name, and François is welcomed again the next time he speaks after her

#### Scenario: Own phrase
- **WHEN** the user sets the welcome phrases to « Salut {prenom}, c'est {nom}. » and François is recognised
- **THEN** the assistant says « Salut François, c'est Georges. »

### Requirement: Welcome phrases setting
The welcome SHALL come from the `WELCOME_TEXT` setting: phrases separated by « | », where {prenom} is the person's first name, {bonjour} « Bonjour » or « Bonsoir », and {nom} the assistant's name. When the setting is empty, the built-in phrases SHALL be used. The same phrase SHALL NOT be said twice in a row.

#### Scenario: Built-in phrases
- **WHEN** the setting is empty and François is welcomed twice, with Marie in between
- **THEN** each welcome holds « François », and the two differ

### Requirement: Name said once
When the welcome is said, Gemma's prompts for that answer (its direct answer, the answer from the audio and the relay opener) SHALL NOT receive the speaker's name, and the relay continuation SHALL receive it as context only. No prompt SHALL ask the model to greet the speaker by name.

#### Scenario: No double greeting
- **WHEN** François is welcomed before his answer
- **THEN** the opener's prompt does not hold his name, and the continuation's gives it as context only
