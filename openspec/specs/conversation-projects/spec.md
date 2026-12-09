# conversation-projects Specification

## Purpose

Organize explicitly selected conversations as readable documentation in user-named project folders for later reference.

## Requirements

### Requirement: Configurable projects root
The app SHALL offer a remembered computer-wide projects root in its settings. The root SHALL be unset initially and SHALL accept an existing absolute directory. Changing it SHALL affect new projects only; existing project locations SHALL remain unchanged.

#### Scenario: Root remembered
- **WHEN** the user chooses an existing projects root and restarts the app
- **THEN** the setting shows the same root

#### Scenario: Root not configured
- **WHEN** the user requests a project with no root configured
- **THEN** the assistant explains that the root must be configured and creates nothing

#### Scenario: Root changed
- **WHEN** the root changes after a project is created
- **THEN** the existing project's files remain in their original location and later projects use the new root

### Requirement: Ask for the project name
When a user asks to create a project, the assistant SHALL ask for the folder name and wait for the user's spoken or text reply before creating anything. A cancellation or a different question SHALL end the pending request without creating a folder.

#### Scenario: Spoken name
- **WHEN** the user asks to create a project and replies « Jardin » to the name prompt
- **THEN** the assistant creates a project named « Jardin » beneath the configured root and reports its location

#### Scenario: Cancel naming
- **WHEN** the user cancels the name prompt
- **THEN** no project folder is created

### Requirement: Safe project folder creation
A project name SHALL be a single valid Windows folder name, not a path. Creation SHALL fail without overwriting anything if the name is invalid, the destination already exists, or the root is inaccessible. The assistant SHALL report the reason and allow the user to try another name.

#### Scenario: Existing name
- **WHEN** a folder with the requested name already exists under the root
- **THEN** it remains unchanged and the assistant asks for another name

#### Scenario: Path traversal
- **WHEN** the name contains a path separator or traversal segment
- **THEN** the request is refused and no folder is created

### Requirement: Document the associated conversation
Creating a project SHALL associate the current conversation and save its completed questions, answers and transcriptions in a readable UTF-8 document within the project. Later completed exchanges and updates to those entries SHALL be reflected in that document.

#### Scenario: Existing conversation
- **WHEN** a project is created from a conversation containing two completed exchanges
- **THEN** its document contains both exchanges in chronological order

#### Scenario: Continue the conversation
- **WHEN** another exchange completes in an associated conversation
- **THEN** the project document is updated with that exchange

### Requirement: Add a conversation explicitly
The user SHALL be able to ask the assistant to add the current conversation to a previously created project. Each conversation SHALL belong to at most one project; an already associated conversation SHALL NOT be silently moved. New conversations SHALL NOT be associated automatically.

#### Scenario: Add a new conversation
- **WHEN** the user asks to add the current unassociated conversation to a known project
- **THEN** it is associated and its own document appears in that project

#### Scenario: Existing association
- **WHEN** the current conversation already belongs to a different project
- **THEN** the request is refused with its current project named and neither project is changed

### Requirement: Preserve project documents
Project documentation SHALL be separate from the app's conversation store. Deleting a conversation in the app SHALL NOT delete its project document or any project folder. Generated documents SHALL NOT overwrite user changes or other project files without warning.

#### Scenario: Conversation deleted
- **WHEN** a user deletes a conversation from the app after documenting it in a project
- **THEN** its project document remains on disk and no later update recreates the deleted conversation

#### Scenario: Document edited externally
- **WHEN** an automatically maintained document was changed outside the app before an update
- **THEN** the app preserves the external changes and reports that the document could not be updated

### Requirement: Save failures are visible
The app SHALL report and log project creation and documentation failures without claiming the project or update was saved. A documentation failure SHALL leave the app's conversation library usable and retain the last successfully written project document.

#### Scenario: Project root unavailable
- **WHEN** the configured root cannot be written
- **THEN** the assistant reports the failure and the current conversation remains usable

#### Scenario: Update fails
- **WHEN** an update to a project transcript fails
- **THEN** the existing document is preserved and the failure is visible
