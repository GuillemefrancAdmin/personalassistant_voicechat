# Spec Delta

## ADDED Requirements

### Requirement: Replies understood with what the assistant said
With each answer stream made from the user's question, the app SHALL send the assistant's last sentence before it (its last answer's final sentence, or a relance) in the header `X-Mem0-Context` (base64 of UTF-8, at most 300 characters). The proxy SHALL give it to the fact extraction as context only, to understand the user's reply, and SHALL NOT store anything the assistant said as a fact.

#### Scenario: Short reply to a question
- **WHEN** the assistant asked « Tu as des enfants ? » and the user answers « Oui, deux filles. »
- **THEN** a memory says the user has two daughters

#### Scenario: Assistant's words not stored
- **WHEN** the assistant asked « Tu aimes le jardinage ? » and the user answers « Pas vraiment. »
- **THEN** no memory says the user likes gardening

### Requirement: Facts that stand alone
The extraction rules SHALL ask for facts that name their subject and make sense without the conversation (« The user's daughter is called Léa », not « She is called Léa »).

#### Scenario: Name given in a reply
- **WHEN** the assistant asked « Comment s'appelle ta fille ? » and the user answers « Léa. »
- **THEN** the stored memory says the user's daughter is called Léa

### Requirement: Profile for questions about the user
The app SHALL recognise a question about the user themselves or about what the assistant remembers, and send the header `X-Mem0-Profile: 1` with it. The proxy SHALL then add the user's stored facts, newest first, at most `MEM0_PROFILE_MAX` (default 30) and 2,500 characters, after the identity facts and before the question's own memories, without repeating one. Notes that only log a question SHALL be left out.

#### Scenario: Hobby asked in other words
- **WHEN** the user told the assistant « J'aime les projets de mécanique, surtout la CNC. » and later asks « Quel genre de projet est-ce que j'aime ? »
- **THEN** the memories given with that question include the note about mechanical and CNC projects

#### Scenario: Recognised questions
- **WHEN** the user asks « Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? » or « Tu te souviens de mon projet ? »
- **THEN** each is sent with `X-Mem0-Profile: 1`

#### Scenario: Ordinary question
- **WHEN** the user asks « Pourquoi le ciel est bleu ? »
- **THEN** no profile is requested

### Requirement: Answering about the user from memory
For a question about the user, the answer prompts SHALL ask the model to answer from the memories given, and, when none holds the answer, to say it does not know it yet and invite the user to tell it, never to invent it.

#### Scenario: Unknown fact
- **WHEN** no memory gives the user's birthday and the user asks « C'est quand mon anniversaire ? »
- **THEN** the assistant says it does not know it yet and asks the user to tell it
