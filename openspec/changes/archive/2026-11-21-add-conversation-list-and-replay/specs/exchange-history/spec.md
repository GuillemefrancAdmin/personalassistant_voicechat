# Spec Delta

## MODIFIED Requirements

### Requirement: Session history
Each completed transcription or answer SHALL be added at the top of the selected conversation's entries, under a "Transcriptions (N)" heading counting that conversation's entries. Transcribe entries are labelled "Transcript #n" and answer entries "Échange #n", n counting from the conversation's oldest entry. The entries, with their text, search lines, turn, speaker and stats, SHALL be saved with their conversation and shown again when it is reopened, including after a restart.

#### Scenario: Newest first
- **WHEN** the user makes a transcription and then an answer in the same conversation
- **THEN** the list shows "Échange #2" above "Transcript #1"

#### Scenario: Numbering per conversation
- **WHEN** the user starts a new conversation after three exchanges and asks a question
- **THEN** the new entry is labelled "Échange #1"

#### Scenario: Stats after a restart
- **WHEN** the user reopens yesterday's conversation
- **THEN** each entry shows the same text, search lines and stat chips as when it was made
