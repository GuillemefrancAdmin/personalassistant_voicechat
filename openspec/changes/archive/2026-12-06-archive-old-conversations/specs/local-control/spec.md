## ADDED Requirements

### Requirement: Conversation archiving through the control point
`set_options` SHALL accept `archive_conversations` (the window's option, same code path), `get_state` SHALL report
`archiveConversations`, and `list_conversations` SHALL give `archived` for each conversation.

#### Scenario: Agent turns archiving off
- **WHEN** an agent calls `set_options` with `archive_conversations: false`
- **THEN** the option is off and remembered, and `list_conversations` reports no conversation as archived
