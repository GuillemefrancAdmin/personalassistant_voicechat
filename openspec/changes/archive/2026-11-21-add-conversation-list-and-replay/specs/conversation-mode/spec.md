# Spec Delta

## MODIFIED Requirements

### Requirement: New conversation
The "Nouvelle conversation" button SHALL start a new conversation with no turns, so the next question starts without context, whether or not the option is on. It SHALL NOT stop the voice or the answer being generated; an answer still in progress SHALL NOT be added to the new conversation. Turning the option off SHALL NOT start a new conversation: its turns are kept, and answers made while the option is off neither use nor add turns.

#### Scenario: Start over
- **WHEN** the conversation has three turns and the user presses "Nouvelle conversation"
- **THEN** the next question is answered without any of those turns

#### Scenario: Option turned off and on again
- **WHEN** the conversation has two turns, the user turns the option off, asks one question, then turns it back on and asks another
- **THEN** the question asked while off is answered on its own, and the last one is answered with the two earlier turns

### Requirement: Conversation turns in the history list
Each history entry added while the option is on SHALL show its turn number in the conversation (for example "Échange #7 · tour 3"). Starting a new conversation SHALL add a new item to the conversation list instead of a separator in the history list.

#### Scenario: Turn number shown
- **WHEN** the option is on and the user asks the third question of a conversation
- **THEN** its entry reads "Échange #3 · tour 3"

#### Scenario: Separator
- **WHEN** the user has had two turns and presses "Nouvelle conversation", then asks a question
- **THEN** no separator is added to the history list: the conversation list shows a new conversation above the earlier one, and the right pane shows only the new question

## ADDED Requirements

### Requirement: Saved conversation context
A conversation's turns SHALL be saved with it and restored when it is reopened, including after a restart, so a follow-up question in a reopened conversation is answered with its earlier turns while the option is on. The bound set by `CONVERSATION_MAX_CHARS` SHALL apply to restored turns as to new ones.

#### Scenario: Restart
- **WHEN** the user closes the app in the middle of a conversation, opens it again and reopens that conversation with the option on
- **THEN** the next question is answered with the conversation's earlier turns

#### Scenario: Start after a restart
- **WHEN** the app starts
- **THEN** the current conversation is a new one with no turns, until the user reopens an earlier one

## REMOVED Requirements

### Requirement: Session only
**Reason**: Conversations are now saved between runs and can be reopened from the conversation list (see `conversation-library`).
**Migration**: None needed; a conversation that should not be kept can be deleted from the list, which removes it from disk.
