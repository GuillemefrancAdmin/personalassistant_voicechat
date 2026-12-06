## ADDED Requirements

### Requirement: Conversation deletion follows the memory-check rule
`delete_conversation` SHALL be refused, with the reason and time, for a conversation the memory check still needs, and
`delete_all_conversations` SHALL report how many conversations were kept (`kept`).

#### Scenario: Agent deletes a recent conversation
- **WHEN** an agent calls `delete_conversation` with `confirm: true` on a conversation with an exchange from an hour ago
- **THEN** the call is refused with the time it can be deleted, and the conversation stays
