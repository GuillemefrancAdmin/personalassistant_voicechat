# Spec Delta

## MODIFIED Requirements

### Requirement: The assistant knows its name
Every answer prompt (the opener from text or audio, the relay continuation and the speculative continuation) SHALL include the assistant identity prompt (`ASSISTANT_IDENTITY_PROMPT`), with {nom} replaced by the assistant's name: the active person's own name for it when they chose one, otherwise `ASSISTANT_NAME` (« Georges » by default). When the setting is empty, no sentence SHALL be added.

#### Scenario: Asked its name
- **WHEN** the user asks « Quel est ton nom ? »
- **THEN** the assistant answers that it is called Georges

#### Scenario: Renamed
- **WHEN** `ASSISTANT_NAME` is « Albert » and a question is answered with the relay
- **THEN** the opener's and the continuation's prompts both name Albert, and neither names Georges

#### Scenario: Named by the person
- **WHEN** Marie named her assistant Léa during her onboarding and asks a question with the relay
- **THEN** the opener's and the continuation's prompts both name Léa, and neither names Georges

### Requirement: Character and tu or vous
Every answer prompt SHALL include, after the identity sentence, the assistant's character ({nom} replaced by the assistant's name; nothing when empty) and an instruction to address the user with « tu » or with « vous ». Both SHALL be the active person's own choices when they made them, otherwise `ASSISTANT_CHARACTER_PROMPT` and `ASSISTANT_TUTOIEMENT` (true, « tu », by default).

#### Scenario: Vouvoiement
- **WHEN** `ASSISTANT_TUTOIEMENT` is false
- **THEN** the opener's prompt asks for « vous » and never for « tu »

#### Scenario: Own character
- **WHEN** the character is « Tu es {nom}, un pirate jovial. » and a question is answered with the relay
- **THEN** the opener's and the continuation's prompts both contain « Tu es Georges, un pirate jovial. »

#### Scenario: Person's own choices
- **WHEN** Marie chose « vous » and the playful character, `ASSISTANT_TUTOIEMENT` is true, and Marie asks a question
- **THEN** the prompts ask for « vous » and hold the playful character, not the computer's character

## ADDED Requirements

### Requirement: The speaker's card in the prompts
When the active person's profile card is not empty, every answer prompt and the relances written for them SHALL include it as context about the speaker, after the speaker's name, introduced as what the person said about themselves. It SHALL never be read aloud as such.

#### Scenario: Card used
- **WHEN** Marie's card says she is a nurse in Lévis and she asks « Il fait beau chez moi demain ? »
- **THEN** the prompt holds her card, so the answer can be about Lévis

#### Scenario: Guest
- **WHEN** nobody is recognised
- **THEN** no card is in the prompt

### Requirement: The assistant's date of entry into service
The day a person's voice profile was enrolled SHALL be the day the assistant entered their service, set automatically and never asked. When that person is the active profile, every answer prompt and relance SHALL say since which date, and for how long, the assistant has been at their service. No date SHALL be added for the guest.

#### Scenario: Asked how long
- **WHEN** Marie's voice was enrolled on 30 novembre 2026 and on 15 janvier 2027 she asks « Depuis quand on se connaît ? »
- **THEN** the prompt says the assistant has been at Marie's service since 30 novembre 2026, so the answer can say about a month and a half

#### Scenario: Profile enrolled before this change
- **WHEN** François's voice was enrolled before this change
- **THEN** his enrolment date is used, with nothing to fill in

### Requirement: The assistant's grammatical gender
Every answer prompt and relance SHALL tell the models the assistant's sex, so it speaks of itself with the matching French agreement. The active person's choice SHALL be used when they made one, otherwise `ASSISTANT_SEX` (« homme » by default).

#### Scenario: Feminine assistant
- **WHEN** Marie's assistant Léa is a woman and Marie says « Tu es contente ? »
- **THEN** the prompt says the assistant is a woman, so the answer can say « Oui, je suis ravie ! »

#### Scenario: Default
- **WHEN** nobody chose a sex and `ASSISTANT_SEX` is unset
- **THEN** the prompt says the assistant is a man

### Requirement: The speaker's grammatical gender
When the active person's sex is known, every answer prompt and relance SHALL tell the models, so words about the person agree with it. When it is not said, or nobody is recognised, no instruction SHALL be added.

#### Scenario: Woman speaker
- **WHEN** Marie is recorded as a woman and says « Je pars demain en vacances »
- **THEN** the prompt says the speaker is a woman, so the answer can say « Tu dois être impatiente ! »

#### Scenario: Not said
- **WHEN** Paul's sex is not said
- **THEN** the prompt has no instruction about the speaker's sex
