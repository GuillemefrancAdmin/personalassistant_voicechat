# Spec Delta

## MODIFIED Requirements

### Requirement: Read the history
An agent SHALL be able to read the entries of the current conversation, newest first: their number, the question (or transcript), the answer as shown, the search lines, the turn number, the speaker's name, the stats, and whether question and answer audio were saved. The result SHALL also give the conversation's id and title.

#### Scenario: After a question
- **WHEN** an agent reads the history after one answered question
- **THEN** the first entry holds that question, its answer and its stats, with the current conversation's id and title

#### Scenario: After a new conversation
- **WHEN** an agent starts a new conversation and reads the history
- **THEN** it receives no entries and the new conversation's id

## ADDED Requirements

### Requirement: List conversations
An agent SHALL be able to list the saved conversations, most recently used first, each with its id, title, last-used time, number of exchanges, and whether it is the current one. Selecting, deleting or replaying conversations SHALL NOT be offered to an agent.

#### Scenario: Two conversations
- **WHEN** the user has two saved conversations and an agent lists them
- **THEN** it receives both, the most recently used first, with the current one marked

### Requirement: Start a new conversation
An agent SHALL be able to start a new conversation, with the same effect as the "Nouvelle conversation" button: later questions go to a new conversation with no turns, and the earlier one stays saved.

#### Scenario: New conversation by an agent
- **WHEN** an agent starts a new conversation and then asks a question
- **THEN** the conversation list shows a new conversation holding that question, and the earlier one is still listed
