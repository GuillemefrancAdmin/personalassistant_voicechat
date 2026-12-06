## ADDED Requirements

### Requirement: Conversations kept for the memory check
While « Tâches programmées » and the memory check are on, a conversation SHALL NOT be deleted until 24 h after its newest
exchange, so the night's check can reread it. Deleting it earlier SHALL be refused with the time it becomes possible;
« Tout supprimer » SHALL delete the other conversations and say how many were kept. The « Tâches » conversation SHALL not
be held back. With the option or the check off, nothing SHALL be held back.

#### Scenario: Deleting today's conversation
- **WHEN** the user deletes a conversation whose last exchange was an hour ago
- **THEN** it is refused, naming the time it can be deleted, and the conversation stays

#### Scenario: Tout supprimer
- **WHEN** the user deletes all conversations and one has an exchange from this morning
- **THEN** the older conversations are deleted and the app says one recent conversation was kept
