# Spec Delta

## ADDED Requirements

### Requirement: The assistant knows its name
Every answer prompt (the opener from text or audio, the relay continuation and the speculative continuation) SHALL include the assistant identity prompt (`ASSISTANT_IDENTITY_PROMPT`), with {nom} replaced by the assistant's name (`ASSISTANT_NAME`, « Georges » by default). When the setting is empty, no sentence SHALL be added.

#### Scenario: Asked its name
- **WHEN** the user asks « Quel est ton nom ? »
- **THEN** the assistant answers that it is called Georges

#### Scenario: Renamed
- **WHEN** `ASSISTANT_NAME` is « Albert » and a question is answered with the relay
- **THEN** the opener's and the continuation's prompts both name Albert, and neither names Georges
