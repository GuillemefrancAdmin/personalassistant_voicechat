# dialog-replay Specification

## Purpose
Lets the user hear a past dialog again, their own question then the assistant's spoken answer, for one exchange or a whole conversation, from the audio saved with it.

## Requirements

### Requirement: Replay an exchange
Each entry that has saved audio SHALL show a play button. Pressing it SHALL play the question recording, then a 0.5 s pause, then the answer audio, skipping whichever is missing. An entry with no saved audio SHALL show no play button.

#### Scenario: Question and answer
- **WHEN** the user presses play on an exchange that holds both recordings
- **THEN** the user's question is heard, then the assistant's answer

#### Scenario: Answer only
- **WHEN** the user presses play on an exchange asked as text and read aloud
- **THEN** only the answer is heard

#### Scenario: Nothing to play
- **WHEN** an exchange has no saved audio
- **THEN** it has no play button

### Requirement: Replay a conversation
The right pane SHALL show a "Tout lire" button above the selected conversation's entries when at least one of them has saved audio. Pressing it SHALL replay every entry with audio in the order they were made, oldest first, with a 1 s pause between entries. The entry being played SHALL be highlighted and scrolled into view.

#### Scenario: Whole conversation
- **WHEN** a conversation has three exchanges with audio and the user presses "Tout lire"
- **THEN** the three exchanges are played from the oldest to the newest, each highlighted while it plays

### Requirement: Stop a replay
While a replay plays, its play button (or "Tout lire") SHALL turn into a stop button that ends it. Pressing play on another entry SHALL end the current replay and start that one. Replay SHALL play through the same output as the assistant's voice.

#### Scenario: Stop with the same button
- **WHEN** an exchange is being replayed and the user presses its stop button
- **THEN** the sound stops and the button shows play again

#### Scenario: Switch entries
- **WHEN** an exchange is being replayed and the user presses play on another one
- **THEN** the first stops and the second starts

### Requirement: Replay never overlaps the assistant
Play buttons and "Tout lire" SHALL be disabled while an answer is being generated or read aloud, or while a push-to-record recording is in progress. Starting a recording, or speech confirmed while hands-free listening, SHALL end a replay. While a replay plays, hands-free voice detection SHALL use the raised threshold it uses while the assistant speaks.

#### Scenario: Recording stops the replay
- **WHEN** a replay is playing and the user presses "Enregistrer"
- **THEN** the replay stops and the recording starts

#### Scenario: Replay during an answer
- **WHEN** the assistant is reading an answer aloud
- **THEN** the play buttons cannot be pressed

#### Scenario: Speaking over a replay
- **WHEN** hands-free listening is on, a replay is playing, and the user starts asking a question
- **THEN** the replay stops once the speech is confirmed and the question is answered as usual

### Requirement: Missing audio file
When an entry's saved audio file cannot be read at replay, the app SHALL skip that part, show the error "Audio introuvable pour cet échange" and log it, and SHALL go on with the next part or entry.

#### Scenario: Deleted file
- **WHEN** the answer audio of an exchange was removed from disk and the user presses play
- **THEN** the question is played, the error is shown, and nothing else fails
