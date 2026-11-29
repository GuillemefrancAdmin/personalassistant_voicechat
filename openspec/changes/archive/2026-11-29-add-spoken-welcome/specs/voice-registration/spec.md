# Spec Delta

## MODIFIED Requirements

### Requirement: When the offer is made
The offer SHALL be made after the answer to an unknown speaker's question has been spoken, and only when all of these hold:
- the voice was compared with the profiles and not recognised;
- the question was heard: its transcript has words;
- speaker recognition is on and its model is available;
- the « Proposer un profil aux nouvelles voix » option is on;
- no offer was made yet in this session;
- no enrolment is in progress.

The first question SHALL always be answered first.

#### Scenario: Visitor asks a question
- **WHEN** a visitor without a profile asks « Quelle heure est-il ? » for the first time since the app started
- **THEN** the assistant answers the question, then says « Je ne reconnais pas ta voix. Veux-tu créer un profil ? »

#### Scenario: Short recording
- **WHEN** an unknown voice says only « Oui » to a search confirmation
- **THEN** no offer is made

#### Scenario: Recognition off
- **WHEN** speaker recognition is off and someone asks a question
- **THEN** no offer is made

#### Scenario: A sound with no words
- **WHEN** a sigh or a noise long enough to be sent has an empty transcript
- **THEN** no offer is made
