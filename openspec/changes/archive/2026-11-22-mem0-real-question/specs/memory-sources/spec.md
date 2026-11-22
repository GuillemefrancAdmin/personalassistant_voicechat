# Spec Delta

## ADDED Requirements

### Requirement: Memories found from the question
When an answer request names the user's question in the header `X-Mem0-Query` (base64 of UTF-8), the proxy SHALL search the long-term memories with it and store it as the user's turn, instead of the last user message; a missing or undecodable header SHALL leave the last user message in use. The app SHALL name its question on every answer stream made from the question's text, including the relay continuation.

#### Scenario: Relay continuation
- **WHEN** the app's relay continuation is sent for « Quel temps fera-t-il à Jonquière ce week-end ? »
- **THEN** the memories are searched with that question, not with the instruction to continue, and no memory about continuing an answer is stored

#### Scenario: Other clients
- **WHEN** a client sends no `X-Mem0-Query`
- **THEN** memories are searched and stored from the last user message, as before
