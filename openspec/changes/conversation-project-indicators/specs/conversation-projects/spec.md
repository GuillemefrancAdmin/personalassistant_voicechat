# Spec Delta

## ADDED Requirements

### Requirement: Identify project-associated conversations
The existing conversation list SHALL continue to show all conversations and visibly identify each associated conversation with its project's name. The project name SHALL also be included in the row's accessible name.

#### Scenario: Associated conversation is listed
- **WHEN** a conversation is associated with a project
- **THEN** its row in the left pane shows the project name and exposes that name to assistive technology

#### Scenario: Unassociated conversation is listed
- **WHEN** a conversation is not associated with a project
- **THEN** it remains in the left pane without a project indicator

#### Scenario: Conversation becomes associated
- **WHEN** a project is created from a conversation or an existing project is explicitly associated with it
- **THEN** the row updates to identify the project without changing the existing conversation order, grouping, archive placement, or current selection
