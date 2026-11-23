## ADDED Requirements

### Requirement: Voice commands option and state
An agent SHALL be able to read and change « Commandes vocales » through the `set_options` option `voice_commands`, with the same effect and memory as the checkbox. `get_state` SHALL report the option, whether the command model is available (and why not), whether an answer is paused, and whether the assistant is asleep. A `voice_command` event SHALL give each command that runs (its name, the phrase heard, its confidence, and whether it came from the model or the transcript).

#### Scenario: Turn commands off
- **WHEN** an agent sets `voice_commands` to false
- **THEN** the checkbox is unchecked, a spoken « pause » is sent to Gemma, and it is still off after a restart

#### Scenario: Follow a spoken command
- **WHEN** the user says « stop » during an answer
- **THEN** a `voice_command` event with name `stop` follows, and no `question` event

### Requirement: Run and list commands
The tool `run_command` SHALL run any voice command by its name (as `list_commands` gives them) exactly as if it had been said. It SHALL report what the notice would say when there is nothing to act on, and reject an unknown name with the list of names. The tool `list_commands` SHALL return each command with its phrases and its trained threshold.

#### Scenario: Pause from an agent
- **WHEN** an agent calls `run_command` with `pause` while an answer is read
- **THEN** the voice pauses, `get_state` reports `paused`, and `run_command` with `continue` resumes it

#### Scenario: Unknown command
- **WHEN** an agent calls `run_command` with `dance`
- **THEN** the request is rejected with the list of command names

### Requirement: Train a command
The tool `train_command` SHALL train one command from two WAV recordings (paths or base64), as the window's training does. It SHALL return whether each sample was recognized, what was heard, and the threshold kept.

#### Scenario: Train pause
- **WHEN** an agent sends two recordings of « pause » to `train_command`
- **THEN** it receives both confidences and the new threshold, and `list_commands` shows it
