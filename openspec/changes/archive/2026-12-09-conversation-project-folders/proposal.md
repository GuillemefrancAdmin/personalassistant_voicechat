# Proposal

## Why

The assistant saves conversations in its own library, but the user cannot ask it to organize a conversation in a named project folder for later reference. A configurable projects root and a spoken naming flow make that material accessible in ordinary files.

## What Changes

- Add a remembered projects-root setting. When the user asks to create a project, the assistant asks for the folder name and creates it beneath that root.
- Save a readable transcript of the current conversation in the project folder and keep it current as exchanges complete. Explicitly added later conversations get their own transcripts.
- Allow the user to request that an existing project include the current conversation. Preserve project files and any user-created documents independently of the app's conversation library.
- Report invalid names, existing folders, unavailable roots and save failures without overwriting existing project contents.
- Make the setting, project operations, state and events reachable through the existing local control point.

Assumptions for review: projects contain transcripts and any documents the user puts there; later conversations are added explicitly, not automatically. An existing folder name is refused rather than reused or overwritten. This change does not itself generate documents or depend on the separate OpenCode proposal.

## Capabilities

### New Capabilities
- `conversation-projects`: User-named project folders and readable, maintained conversation documentation.

### Modified Capabilities
- `local-control`: Configure the projects root and create or associate projects through agent-accessible routes.

## Impact

- Conversation persistence and lifecycle, spoken and text request handling, French settings and feedback, and project-folder file operations.
- Control contracts, adapter, coverage mapping, events, documentation and tests.
- Existing conversations remain in the app library; project transcripts are separate copies and are not deleted by the library's conversation deletion.
