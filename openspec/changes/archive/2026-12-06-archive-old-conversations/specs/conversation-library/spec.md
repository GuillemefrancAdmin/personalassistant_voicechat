## ADDED Requirements

### Requirement: Archive old conversations
With « Archiver les conversations après 24 h » on (the default, remembered between runs), the conversation list SHALL show a
conversation whose newest exchange is more than 24 hours old in a folded « Archives » group at the bottom of the list,
instead of under its date heading. The conversation in use and the « Tâches » conversation SHALL never be archived. An
archived conversation SHALL still open and delete like any other; an exchange added to it SHALL bring it back to the dated
groups. With the option off, every conversation SHALL be listed under its date.

#### Scenario: Conversation older than a day
- **WHEN** the option is on and a conversation's newest exchange is 30 hours old
- **THEN** it is listed in the « Archives » group, folded, at the bottom of the list

#### Scenario: Becoming old while the app runs
- **WHEN** the app runs while a conversation's newest exchange passes 24 hours
- **THEN** within a minute it moves to the « Archives » group

#### Scenario: Option off
- **WHEN** the user turns the option off
- **THEN** every conversation is listed under its date and the « Archives » group disappears
