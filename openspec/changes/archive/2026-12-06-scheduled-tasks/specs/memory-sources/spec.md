## ADDED Requirements

### Requirement: Memory maintenance requests
The proxy SHALL answer three maintenance requests itself, without calling a model and without storing anything from them,
for an opted-in key, in the store chosen like any memory request (the key's account, narrowed by `X-Mem0-Speaker`):
list that store's notes with their id, text and date; add a fact exactly as given, with no extraction; delete a note by
id. A delete or a list SHALL never touch a note of another store, and an id from another store SHALL be refused.

#### Scenario: Add as given
- **WHEN** the app asks to add « Maxime's dog is called Pistache » for Maxime
- **THEN** that exact note is in Maxime's store and in no other

#### Scenario: Other store refused
- **WHEN** the app asks to delete, for Maxime, the id of a note in François's store
- **THEN** the proxy refuses it and the note stays

#### Scenario: Nothing extracted
- **WHEN** the app sends a maintenance request
- **THEN** no fact is extracted from it and no model is called
