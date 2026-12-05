## ADDED Requirements

### Requirement: Empty conversation
While the selected conversation has no entry, the history pane SHALL show a greeting with the assistant's name and, in
Répondre mode, four sample questions as buttons; in Transcrire mode, one sentence on how to dictate. A sample that
needs an option (web search, notebooks) SHALL be shown only when that option is on. Clicking a sample SHALL ask it as a
typed question: answered, spoken and saved like any question. The empty state SHALL disappear with the first entry.

#### Scenario: Sample question
- **WHEN** a new conversation is empty in Répondre mode and the user clicks « Raconte-moi une histoire courte »
- **THEN** that question is answered and read aloud, it becomes the conversation's first entry, and the samples disappear

#### Scenario: Transcrire mode
- **WHEN** the conversation is empty in Transcrire mode
- **THEN** the pane explains that what the user says will be written here, and shows no sample questions

#### Scenario: Notebook sample hidden
- **WHEN** « Carnets NotebookLM » is off
- **THEN** no sample question mentions notebooks
