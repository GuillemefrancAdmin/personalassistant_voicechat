# spoken-acknowledgement Specification

## Purpose
Fills the silence between the end of the user's turn and the first word of the answer with a short spoken reaction in the assistant's voice, so the exchange sounds like a conversation instead of a request and a wait.

## Requirements

### Requirement: Acknowledgement on submit
When « Accusé de réception » is on, reading aloud is on, and the mode is Répondre, the app SHALL start playing one short acknowledgement within 150 ms of a hands-free question being submitted. It SHALL NOT play for a voice command, a dropped recording, a recording rejected as echo, a push-to-record or typed question, or when the acknowledgement is not ready.

#### Scenario: Hands-free question
- **WHEN** the user asks a question hands-free and stops speaking
- **THEN** a reaction such as « Mm. » starts within 150 ms of the submission, before the answer's first word

#### Scenario: Voice command
- **WHEN** the user says « pause » over an answer
- **THEN** no acknowledgement plays

#### Scenario: Typed question
- **WHEN** an agent asks a question with `ask_text`
- **THEN** no acknowledgement plays

### Requirement: Acknowledgement before the answer
The answer's audio SHALL be scheduled after the acknowledgement, never over it. A newer question, Arrêter or a barge-in SHALL stop the acknowledgement with the answer. The acknowledgement SHALL NOT appear in the answer text, the history or the conversation.

#### Scenario: Answer arrives during the acknowledgement
- **WHEN** the first answer chunk is ready while « D'accord. » is still playing
- **THEN** the chunk plays right after it, and the answer text starts with the answer, not with « Alors… »

### Requirement: Varied acknowledgement phrases
The app SHALL pick the acknowledgement from a fixed list of short French reactions with no content (such as « Mm. », « Oui. », « Bien. », « D'accord. », « Hm. »), each making less than about 0.75 s of sound in the voice, and SHALL NOT play the same one twice in a row.

#### Scenario: Two questions in a row
- **WHEN** two hands-free questions are asked one after the other
- **THEN** the two acknowledgements are different phrases

### Requirement: Acknowledgements prepared per voice
The app SHALL synthesize the acknowledgement phrases in the background with the selected voice when reading aloud starts and when the voice changes, and play them from memory. A phrase that failed to synthesize SHALL be left out; synthesis errors SHALL be ignored.

#### Scenario: Voice changed
- **WHEN** the user picks another voice
- **THEN** the phrases are synthesized again with that voice, and the next acknowledgement uses it

#### Scenario: Synthesis down
- **WHEN** the voice service is unreachable while preparing
- **THEN** no acknowledgement plays and answers are read as before

### Requirement: Accusé de réception setting
The Réglages view SHALL offer an « Accusé de réception » toggle, on by default and remembered between runs. Changing it SHALL apply from the next question.

#### Scenario: Turned off
- **WHEN** the user turns « Accusé de réception » off and asks a hands-free question
- **THEN** nothing plays before the answer's first word, and the setting is still off after a restart
