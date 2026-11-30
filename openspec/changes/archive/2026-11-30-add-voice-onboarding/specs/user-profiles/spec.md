# Spec Delta

## MODIFIED Requirements

### Requirement: Per-person settings
These remembered settings SHALL belong to each person:
- voice, Découpage, Réactivité, expressions;
- relay, web search, page reading, automatic search, memory citations;
- conversation mode, acknowledgement, transcription;
- the voice display style and its colour, the face's avatar file and its built-in head;
- the assistant's name, its sex, its character and « tu » or « vous »;
- the person's own sex, the profile card (« À propos ») and the onboarding's progress.

A person's settings saved before display styles existed SHALL keep their look: face on gives Visage, face off gives Onde. A person who has not chosen the assistant's name, sex, character or « tu »/« vous » SHALL get the computer's values (`ASSISTANT_NAME`, `ASSISTANT_SEX`, `ASSISTANT_CHARACTER_PROMPT`, `ASSISTANT_TUTOIEMENT`), and a later change of those values SHALL reach them.

#### Scenario: Each person's voice
- **WHEN** François has chosen a male voice and Marie a female voice, and Marie asks a question right after François
- **THEN** François's answer is read with the male voice and Marie's with the female voice

#### Scenario: Each person's display
- **WHEN** François has chosen Œil and Marie Orbe, and Marie's voice is recognised
- **THEN** the record card switches to the orb

#### Scenario: Old settings kept
- **WHEN** the app starts with settings saved by an older version where the face was off
- **THEN** the display style is Onde

#### Scenario: Each person's assistant
- **WHEN** Marie named her assistant Léa and François never chose a name, and `ASSISTANT_NAME` is Georges
- **THEN** Marie's answers are made by Léa and François's by Georges

#### Scenario: Computer's value followed
- **WHEN** François never chose a name and `ASSISTANT_NAME` is changed to Albert
- **THEN** François's assistant is called Albert after the restart

### Requirement: Profile settings storage
Each profile's settings SHALL be stored locally, next to the computer's preferences, keyed by the voice profile's id, never by first name, so a rename keeps them. They SHALL NOT be sent to any service, except that the profile card, the person's sex and the assistant's identity SHALL be given to the models as part of that person's prompts, and the onboarding's answers to the long-term memory. An unreadable settings file SHALL fall back to the guest settings without stopping the app.

#### Scenario: Rename keeps the settings
- **WHEN** « François » is renamed « Frank »
- **THEN** Frank keeps François's settings, his card and his onboarding progress

#### Scenario: Remembered between runs
- **WHEN** Marie set the reactivity to « Rapide », the app restarts, and Marie asks a question
- **THEN** her answer is produced with « Rapide »

#### Scenario: Card stays local otherwise
- **WHEN** Marie's card is filled and François is the active profile
- **THEN** no request made for François holds Marie's card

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

#### Scenario: Person's own assistant name
- **WHEN** the welcome phrase holds {nom} and Marie, who named her assistant Léa, is recognised
- **THEN** the welcome says Léa, not Georges
