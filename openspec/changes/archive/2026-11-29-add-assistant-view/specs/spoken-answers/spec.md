# Spec Delta

## ADDED Requirements

### Requirement: Character and tu or vous
Every answer prompt SHALL include, after the identity sentence, the assistant's character (`ASSISTANT_CHARACTER_PROMPT`, {nom} replaced by the assistant's name; nothing when empty) and an instruction to address the user with « tu » (`ASSISTANT_TUTOIEMENT` true, the default) or with « vous ».

#### Scenario: Vouvoiement
- **WHEN** `ASSISTANT_TUTOIEMENT` is false
- **THEN** the opener's prompt asks for « vous » and never for « tu »

#### Scenario: Own character
- **WHEN** the character is « Tu es {nom}, un pirate jovial. » and a question is answered with the relay
- **THEN** the opener's and the continuation's prompts both contain « Tu es Georges, un pirate jovial. »
