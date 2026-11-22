## ADDED Requirements

### Requirement: Control coverage
Every action a user can take in the window SHALL also be available through the control point, as a tool or an option of `set_options`, with the same effect and the same refusals. The only exceptions SHALL be listed with their reason: copying to the clipboard, dragging a divider or resizing the window, and keyboard focus. A new window action SHALL be added to the control point in the same change that adds it to the window.

#### Scenario: New window action without a tool
- **WHEN** a developer adds a button to the window and gives it no control tool, option or listed exception
- **THEN** the automated test suite fails and names that action

#### Scenario: New remembered setting without an option
- **WHEN** a developer adds a setting that is remembered between runs and gives it no `set_options` option or listed exception
- **THEN** the automated test suite fails and names that setting

#### Scenario: Every action covered
- **WHEN** the test suite runs on a build where every window action has a tool, an option or a listed exception
- **THEN** the coverage test passes

### Requirement: Open a saved conversation
An agent SHALL be able to open a saved conversation by its id, with the same effect as clicking it in the list: it becomes the current one, with its entries and turns, and later questions go to it. As in the window, the request SHALL be refused while a recording or an answer is in progress. An unknown id SHALL be refused with a message naming it.

#### Scenario: Open an earlier conversation
- **WHEN** an agent opens a conversation listed by `list_conversations` that is not the current one
- **THEN** the window shows its entries, the state reports its id, and `get_history` returns its entries

#### Scenario: Busy
- **WHEN** an agent opens a conversation while an answer is being generated
- **THEN** the request is refused and the current conversation does not change

#### Scenario: Unknown id
- **WHEN** an agent opens an id that is not a saved conversation
- **THEN** the request is refused with a message naming the id

### Requirement: Delete a saved conversation
An agent SHALL be able to delete a saved conversation by its id, with its entries and audio, only when it confirms explicitly. The window's confirmation dialog SHALL NOT be shown. As in the window, deleting a conversation with a recording, an answer or a replay in progress SHALL be refused. Deleting the current one SHALL make another current, as in the window.

#### Scenario: Confirmed delete
- **WHEN** an agent deletes a conversation that is not the current one, with confirmation
- **THEN** it disappears from the list and from `list_conversations`, and its files are removed from disk

#### Scenario: Without confirmation
- **WHEN** an agent asks to delete a conversation without confirming
- **THEN** the request is refused with a message saying confirmation is required, and nothing is deleted

#### Scenario: In use
- **WHEN** an agent deletes the conversation whose answer is being generated
- **THEN** the request is refused and the conversation stays

### Requirement: Replay saved audio
An agent SHALL be able to replay the saved audio of one entry of the current conversation, given by its number, or of all its entries oldest first, as « Tout lire » does. It SHALL also be able to stop the replay. As in the window, a replay SHALL be refused while an answer is being made or read aloud or a recording is in progress, and refused for an entry with no saved audio.

#### Scenario: Replay one entry
- **WHEN** an agent replays entry 2, which has saved question and answer audio
- **THEN** the question recording then the answer voice play, the entry is highlighted in the window, and `replay_started` then `replay_stopped` events follow

#### Scenario: Replay all
- **WHEN** an agent replays all
- **THEN** every entry with audio plays oldest first, and the state reports a replay of all in progress until it ends

#### Scenario: No audio
- **WHEN** an agent replays an entry with no saved audio
- **THEN** the request is refused with a message saying the entry has no audio

#### Scenario: Stop the replay
- **WHEN** a replay is playing and an agent asks to stop the replay
- **THEN** the playback stops and the state reports no replay

### Requirement: Manage recognised voices
An agent SHALL be able to list the recognised voices, each with its id and first name; to rename one; and to delete one only with explicit confirmation, without the window's dialog. A rename SHALL be refused, as in the window, when the name is empty, invalid or already used. An unknown id SHALL be refused with a message naming it. The window's Voix reconnues list SHALL show each change.

#### Scenario: Rename
- **WHEN** an agent renames the voice « Marie » to « Marie-Ève »
- **THEN** the list in the window and `list_speakers` show « Marie-Ève », and later answers greet « Marie-Ève »

#### Scenario: Name taken
- **WHEN** an agent renames a voice to a first name another voice already has
- **THEN** the request is refused with the same message as in the window, and nothing changes

#### Scenario: Delete without confirmation
- **WHEN** an agent deletes a voice without confirming
- **THEN** the request is refused and the voice stays

### Requirement: Enrol a recognised voice
An agent SHALL be able to add a recognised voice from a first name and three WAV recordings, each read from a file path or given in base64. Each recording SHALL be checked as in the window, needing at least 2 s of speech. A recording that is too short, an unreadable file, a name already used, or speaker recognition being unavailable SHALL be refused with a message, and no voice SHALL be added.

#### Scenario: Enrol
- **WHEN** an agent enrols « Paul » with three recordings of 4 s of speech each
- **THEN** « Paul » appears in the Voix reconnues list and in `list_speakers`, and a later question in that voice is labelled « Question de Paul »

#### Scenario: Too short
- **WHEN** one of the three recordings has 1 s of speech
- **THEN** the request is refused with a message naming that recording, and no voice is added

### Requirement: Push-to-record with the microphone
An agent SHALL be able to start a recording with the real microphone and then stop it, either sending it or discarding it, as Enregistrer, a second press and Escape do. The recording SHALL be handled exactly as one made with the button in the current mode. Starting SHALL be refused while hands-free is on or a recording is already in progress. Stopping SHALL be refused when nothing is recording.

#### Scenario: Record and send
- **WHEN** an agent starts a recording, a person speaks a question, and the agent stops it with send
- **THEN** the question is transcribed and answered as after two presses of Enregistrer

#### Scenario: Record and discard
- **WHEN** an agent starts a recording and stops it with discard
- **THEN** nothing is sent and nothing is added to the history

#### Scenario: Hands-free on
- **WHEN** an agent starts a recording while hands-free is on
- **THEN** the request is refused with a message saying to turn hands-free off or to use listening

### Requirement: Turn the head
An agent SHALL be able to turn the 3D head to a given yaw and pitch in degrees, or to reset it to face the viewer, with the same easing and limits as turning it with the mouse. Pitch SHALL be limited to ±35°. The state SHALL report the turn the head is moving toward. A turn made with the mouse SHALL be reported the same way.

#### Scenario: Turn to the side
- **WHEN** an agent turns the head to yaw 45 and pitch 0
- **THEN** the head eases to a three-quarter view, the eyes keep looking at the viewer, and the state reports yaw 45

#### Scenario: Pitch beyond the limit
- **WHEN** an agent turns the head to pitch 60
- **THEN** the head tilts to 35° and the state reports pitch 35

#### Scenario: Reset
- **WHEN** an agent resets the head
- **THEN** the head eases back to face the viewer and the state reports yaw 0 and pitch 0

### Requirement: Reload the voices
An agent SHALL be able to reload the voice list from Voice Studio, with the same effect as at startup. The result SHALL be the new state with the voices offered, or the reason the voices are unavailable.

#### Scenario: Voice Studio back
- **WHEN** Voice Studio was down at startup, is now up, and an agent reloads the voices
- **THEN** the state lists the voices Voice Studio offers and no voice error

## MODIFIED Requirements

### Requirement: Read the state
An agent SHALL be able to read the app's current state: mode, every option it can change, the voices offered, the hands-free state, whether an answer is being generated or spoken, a pending search and its query, conversation turns, the last error, the face model, the side bar view and whether it and the history pane are shown, the head turn, replay and enrolment in progress, and the number of recognised voices.

#### Scenario: While speaking
- **WHEN** the assistant is reading an answer aloud and an agent reads the state
- **THEN** the state says an answer is being spoken

#### Scenario: Layout and face
- **WHEN** the user has chosen the male head and hidden the history pane, and an agent reads the state
- **THEN** the state reports the face model `male` and the history pane as hidden

### Requirement: Change the options
An agent SHALL be able to change every option a user can change in the window: mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free, the face and its model, the side bar view, the side bar, the history pane, and hands-free listening. A change SHALL take effect, be remembered and be shown exactly as the same click in the window. An unknown option or value SHALL be rejected with a message naming it, changing nothing.

#### Scenario: Turn relay off
- **WHEN** an agent turns relay off
- **THEN** the checkbox in the window is unchecked, the next answer is made without relay, and relay is still off after a restart

#### Scenario: Unknown voice
- **WHEN** an agent selects a voice that is not offered
- **THEN** the request is rejected with a message naming the voice, and the selected voice does not change

#### Scenario: Busy
- **WHEN** an agent changes the mode while an answer is being generated
- **THEN** the change is rejected, as the mode selector is locked in the window

#### Scenario: Turn the face off
- **WHEN** an agent turns the animated face off
- **THEN** the window shows the waveform instead of the face, the state reports the face as off, and it is still off after a restart

#### Scenario: Choose the male head
- **WHEN** an agent sets the face model to `male`
- **THEN** the window shows the built-in male head, Réglages shows « Tête intégrée (homme) », and it is still chosen after a restart

#### Scenario: Avatar file that cannot be used
- **WHEN** an agent sets the face model to a path that is not a usable `.vrm` or `.glb` file
- **THEN** the request is refused with the same reason the window shows, and the face model does not change

#### Scenario: Show the settings view
- **WHEN** an agent sets the side bar view to `settings`
- **THEN** the side bar opens on Réglages with its icon marked, and the view is remembered

#### Scenario: Hide the history pane
- **WHEN** an agent hides the history pane
- **THEN** the right pane closes, its icon in the right bar is no longer marked, and it is still hidden after a restart

### Requirement: Live events
The app SHALL keep at least the 1,000 most recent events, numbered in order: question, answer text, searches, speaker identified, answer completed (with stats) or failed, voice started and stopped, hands-free and speech detection changes, replay started and stopped, conversation opened and deleted, recognised voices changed, and errors shown. An agent SHALL be able to read the events after a given number and wait up to a given time for new ones.

#### Scenario: Follow an answer
- **WHEN** an agent reads the events after the last number it saw, with a wait, while an answer streams
- **THEN** it receives the answer text in order as it arrives, then the completion with its stats

#### Scenario: Too old
- **WHEN** an agent asks for events after a number that is no longer kept
- **THEN** it receives the oldest kept events and is told that some were missed

#### Scenario: User opens a conversation
- **WHEN** the user clicks another conversation in the list
- **THEN** a conversation opened event with its id follows

### Requirement: List conversations
An agent SHALL be able to list the saved conversations, most recently used first, each with its id, title, last-used time, number of exchanges, and whether it is the current one. The ids SHALL be the ones accepted for opening and deleting a conversation.

#### Scenario: Two conversations
- **WHEN** the user has two saved conversations and an agent lists them
- **THEN** it receives both, the most recently used first, with the current one marked
